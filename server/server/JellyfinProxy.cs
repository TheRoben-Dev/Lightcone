using System.Text.RegularExpressions;
using Lightcone.Host;
using Lightcone.Playback;

namespace Lightcone.Web;

/// <summary>
/// /jellyfin/* → the internal Jellyfin, for the native Lightcone app: it gets a Jellyfin token for
/// its account when it pairs and then uses its normal Jellyfin code through this single port.
/// Only tokens handed out at pairing are let through (plus the few anonymous calls a Jellyfin
/// client makes before signing in), so Jellyfin never has to face the network itself.
/// </summary>
public sealed partial class JellyfinProxy
{
    private static readonly HashSet<string> Anonymous = new(StringComparer.OrdinalIgnoreCase)
    {
        "/System/Info/Public", "/System/Ping", "/Branding/Configuration", "/QuickConnect/Enabled",
    };

    // Never through the proxy, whatever the token: setup and server-wide admin are the companion's job.
    private static readonly string[] Blocked = ["/Startup", "/Auth/Keys", "/Plugins", "/Packages", "/Repositories", "/Users/New", "/Users/AuthenticateByName", "/QuickConnect/Authorize", "/System/Restart", "/System/Shutdown"];

    private static readonly HashSet<string> SkipRequestHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Cookie", "Connection", "Transfer-Encoding", "Keep-Alive", "Upgrade", "Proxy-Connection", "X-Forwarded-For", "X-Forwarded-Proto", "X-Forwarded-Host",
    };

    private static readonly HashSet<string> SkipResponseHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Transfer-Encoding", "Connection", "Keep-Alive", "Server",
    };

    private readonly JellyfinAdmin _jellyfin;
    private readonly Pairing _pairing;
    private readonly AccountStore _accounts;
    private readonly HttpClient _http;

    public JellyfinProxy(JellyfinAdmin jellyfin, Pairing pairing, AccountStore accounts, HttpClient http)
    {
        _jellyfin = jellyfin;
        _pairing = pairing;
        _accounts = accounts;
        _http = http;
    }

    [GeneratedRegex("Token=\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex TokenInHeader();

    [GeneratedRegex("^/Items/[^/]+/(Download|File)$", RegexOptions.IgnoreCase)]
    private static partial Regex WholeFile();

    [GeneratedRegex("^/Videos/([^/]+)/(stream|stream\\.[^/]+|main\\.m3u8|master\\.m3u8|live\\.m3u8|hls1/.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Video();

    /// <summary>What an app asks of Jellyfin, with the person's quality limit on it: a whole file becomes a conversion.</summary>
    internal static string Within(IQueryCollection asked, string id, Quality most)
    {
        var q = asked.ToDictionary(x => x.Key, x => x.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        void Cap(string name, long limit) => q[name] = (q.TryGetValue(name, out var v) && long.TryParse(v, out var n) && n > 0 && n < limit ? n : limit).ToString(System.Globalization.CultureInfo.InvariantCulture);
        q.Remove("static");
        q.TryAdd("MediaSourceId", id);
        q["VideoCodec"] = "h264";
        q.TryAdd("AudioCodec", "aac");
        q.TryAdd("SegmentContainer", "ts");
        Cap("MaxStreamingBitrate", most.Kbps * 1000L);
        Cap("VideoBitrate", (most.Kbps - 192) * 1000L);
        Cap("AudioBitrate", 192000);
        Cap("MaxWidth", most.Width);
        Cap("MaxHeight", most.Height);
        return QueryString.Create(q.Select(x => KeyValuePair.Create(x.Key, (string?)x.Value))).Value ?? "";
    }

    public static string? TokenOf(HttpRequest req)
    {
        foreach (var h in new[] { "X-Emby-Token", "X-MediaBrowser-Token" })
        {
            if (req.Headers[h].ToString() is { Length: > 0 } t)
            {
                return t;
            }
        }
        foreach (var h in new[] { "Authorization", "X-Emby-Authorization" })
        {
            if (TokenInHeader().Match(req.Headers[h].ToString()) is { Success: true } m)
            {
                return m.Groups[1].Value;
            }
        }
        foreach (var q in new[] { "api_key", "ApiKey", "apikey" })
        {
            if (req.Query[q].ToString() is { Length: > 0 } t)
            {
                return t;
            }
        }
        return null;
    }

    public async Task HandleAsync(HttpContext ctx)
    {
        var path = (ctx.Request.Path.Value ?? "")["/jellyfin".Length..];
        if (path.Length == 0)
        {
            path = "/";
        }
        if (!_jellyfin.Ready)
        {
            ctx.Response.StatusCode = 503;
            await ctx.Response.WriteAsync("Lightcone Server is still starting Jellyfin.");
            return;
        }
        if (Blocked.Any(b => path.StartsWith(b, StringComparison.OrdinalIgnoreCase)) || path.Contains("..", StringComparison.Ordinal))
        {
            ctx.Response.StatusCode = 403;
            return;
        }
        var query = ctx.Request.QueryString.Value ?? "";
        if (!Anonymous.Contains(path))
        {
            var device = _pairing.ByJellyfinToken(TokenOf(ctx.Request));
            if (device == null || _accounts.Get(device.AccountId) is not { } account)
            {
                ctx.Response.StatusCode = 401;
                return;
            }
            if (QualityPolicy.Find(account.MaxQuality) is { Original: false } most)
            {
                if (WholeFile().Match(path) is { Success: true })
                {
                    ctx.Response.StatusCode = 403;
                    return;
                }
                if (Video().Match(path) is { Success: true } video)
                {
                    query = Within(ctx.Request.Query, video.Groups[1].Value, most);
                    if (video.Groups[2].Value.StartsWith("stream", StringComparison.OrdinalIgnoreCase) && ctx.Request.Query["static"].ToString().Equals("true", StringComparison.OrdinalIgnoreCase))
                    {
                        ctx.Response.Redirect($"/jellyfin/Videos/{video.Groups[1].Value}/main.m3u8{query}");
                        return;
                    }
                }
            }
        }
        using var req = new HttpRequestMessage(new HttpMethod(ctx.Request.Method), _jellyfin.Url + path + query);
        var hasBody = ctx.Request.ContentLength > 0 || ctx.Request.Headers.TransferEncoding.Count > 0;
        if (hasBody)
        {
            req.Content = new StreamContent(ctx.Request.Body);
        }
        foreach (var (k, v) in ctx.Request.Headers)
        {
            if (SkipRequestHeaders.Contains(k))
            {
                continue;
            }
            if (!req.Headers.TryAddWithoutValidation(k, (IEnumerable<string>)v) && req.Content != null)
            {
                req.Content.Headers.TryAddWithoutValidation(k, (IEnumerable<string>)v);
            }
        }
        try
        {
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted);
            ctx.Response.StatusCode = (int)res.StatusCode;
            foreach (var (k, v) in res.Headers.Concat(res.Content.Headers))
            {
                if (!SkipResponseHeaders.Contains(k))
                {
                    ctx.Response.Headers[k] = v.ToArray();
                }
            }
            await using var body = await res.Content.ReadAsStreamAsync(ctx.RequestAborted);
            await body.CopyToAsync(ctx.Response.Body, 81920, ctx.RequestAborted);
        }
        catch (OperationCanceledException)
        {
        }
        catch (HttpRequestException e)
        {
            AppLog.Warn($"server: jellyfin proxy {path}: {e.Message}");
            if (!ctx.Response.HasStarted)
            {
                ctx.Response.StatusCode = 502;
            }
        }
    }
}
