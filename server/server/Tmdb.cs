using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>TMDB couldn't answer: no key, a wrong key, or it's unreachable. The message is shown to people.</summary>
public sealed class TmdbException(string message, bool badKey = false) : Exception(message)
{
    public bool BadKey { get; } = badKey;
}

/// <summary>
/// The Movie Database: search, browse lists and title details. One key for the whole server
/// (tmdb.json, the owner pastes it in Settings › Server); browsers never see it or talk to TMDB.
/// Answers are cached on disk and thrown away after a month (TMDB's terms allow six).
/// </summary>
public sealed partial class Tmdb
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    private sealed record KeyFile(string Key);

    private readonly HttpClient _http;
    private readonly string _keyFile;
    private readonly string _dir;
    private readonly string _imageDir;
    private readonly string _api;
    private readonly string _imageHost;
    private readonly string _language;
    private readonly string _region;
    private readonly SemaphoreSlim _slots = new(12);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();
    private volatile string? _key;

    /// <param name="apiBase">Another address for tests; normally api.themoviedb.org.</param>
    public Tmdb(HttpClient http, string dataDir, string cacheDir, string language, string country, string? apiBase = null, string? imageBase = null)
    {
        _http = http;
        _keyFile = Path.Combine(dataDir, "tmdb.json");
        _dir = Path.Combine(cacheDir, "tmdb");
        _imageDir = Path.Combine(cacheDir, "tmdb-img");
        _api = (apiBase ?? "https://api.themoviedb.org").TrimEnd('/');
        _imageHost = (imageBase ?? "https://image.tmdb.org").TrimEnd('/');
        _region = country.ToUpperInvariant();
        _language = language.Contains('-') ? language : $"{language.ToLowerInvariant()}-{_region}";
        Directory.CreateDirectory(_dir);
        Directory.CreateDirectory(_imageDir);
        try
        {
            _key = File.Exists(_keyFile) ? JsonSerializer.Deserialize<KeyFile>(File.ReadAllText(_keyFile), Json.Options)?.Key : null;
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            AppLog.Warn($"tmdb: key file unreadable: {e.Message}");
        }
    }

    public bool Ready => !string.IsNullOrEmpty(_key);

    public string Region => _region;

    /// <summary>Checks a key with TMDB and keeps it. Both kinds work: the short API key and the long read access token.</summary>
    public async Task SetKeyAsync(string key, CancellationToken ct)
    {
        key = key.Trim();
        if (!KeyShape().IsMatch(key))
        {
            throw new TmdbException("That doesn’t look like a TMDB key. Copy the API Key or the API Read Access Token from your TMDB settings.", true);
        }
        using var _ = await SendAsync("/3/configuration", key, ct);
        _key = key;
        Json.Save(_keyFile, new KeyFile(key));
        Json.Private(_keyFile);
    }

    public void ClearKey()
    {
        _key = null;
        File.Delete(_keyFile);
    }

    /// <summary>
    /// A TMDB answer, from the cache while it's younger than <paramref name="fresh"/>. When TMDB can't
    /// be reached an older copy is used instead.
    /// </summary>
    public async Task<JsonElement> GetAsync(string path, TimeSpan fresh, CancellationToken ct, params (string Name, string? Value)[] query)
    {
        var q = new StringBuilder(path).Append(path.Contains('?') ? '&' : '?').Append("language=").Append(Uri.EscapeDataString(_language));
        foreach (var (name, value) in query)
        {
            if (value is { Length: > 0 })
            {
                q.Append('&').Append(name).Append('=').Append(Uri.EscapeDataString(value));
            }
        }
        var url = q.ToString();
        var file = Path.Combine(_dir, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32] + ".json");
        if (Read(file, fresh) is { } hit)
        {
            return hit;
        }
        if (_key is not { Length: > 0 } key)
        {
            throw new TmdbException("The movie database isn’t connected yet.");
        }
        // The same question from two people at once is asked once.
        var gate = _locks.GetOrAdd(file, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (Read(file, fresh) is { } other)
            {
                return other;
            }
            using var doc = await SendAsync(url, key, ct);
            var root = doc.RootElement.Clone();
            try
            {
                var tmp = file + "." + Guid.NewGuid().ToString("N")[..6];
                await File.WriteAllTextAsync(tmp, root.GetRawText(), ct);
                File.Move(tmp, file, overwrite: true);
            }
            catch (IOException e)
            {
                AppLog.Warn($"tmdb: cache not saved: {e.Message}");
            }
            return root;
        }
        catch (TmdbException e) when (!e.BadKey && Read(file, MaxAge) is not null)
        {
            return Read(file, MaxAge)!.Value;
        }
        finally
        {
            gate.Release();
            _locks.TryRemove(file, out _);
        }
    }

    private async Task<JsonDocument> SendAsync(string url, string key, CancellationToken ct)
    {
        await _slots.WaitAsync(ct);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                // The long token goes in a header; the short key only works in the address (never log it).
                var token = key.StartsWith("eyJ", StringComparison.Ordinal);
                using var req = new HttpRequestMessage(HttpMethod.Get, _api + url + (token ? "" : (url.Contains('?') ? "&" : "?") + "api_key=" + key));
                if (token)
                {
                    req.Headers.Authorization = new("Bearer", key);
                }
                req.Headers.Accept.ParseAdd("application/json");
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(12));
                try
                {
                    using var res = await _http.SendAsync(req, cts.Token);
                    if (res.StatusCode == HttpStatusCode.TooManyRequests && attempt < 2)
                    {
                        var wait = res.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1 + attempt);
                        await Task.Delay(wait < TimeSpan.FromSeconds(5) ? wait : TimeSpan.FromSeconds(5), ct);
                        continue;
                    }
                    if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                    {
                        throw new TmdbException("TMDB didn’t accept the key. The owner can paste a new one in Settings › Server.", true);
                    }
                    if (res.StatusCode == HttpStatusCode.NotFound)
                    {
                        throw new TmdbException("TMDB doesn’t have that title.");
                    }
                    if (!res.IsSuccessStatusCode)
                    {
                        throw new TmdbException($"TMDB answered {(int)res.StatusCode}. Try again in a moment.");
                    }
                    return JsonDocument.Parse(await res.Content.ReadAsStringAsync(cts.Token));
                }
                catch (Exception e) when (e is HttpRequestException or JsonException || e is OperationCanceledException && !ct.IsCancellationRequested)
                {
                    AppLog.Warn($"tmdb: {url.Split('?')[0]}: {e.GetType().Name}");
                    throw new TmdbException("TMDB can’t be reached right now.");
                }
            }
        }
        finally
        {
            _slots.Release();
        }
    }

    private static JsonElement? Read(string file, TimeSpan maxAge)
    {
        try
        {
            if (!File.Exists(file) || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > maxAge)
            {
                return null;
            }
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            return doc.RootElement.Clone();
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return null;
        }
    }

    // ---- artwork ----

    /// <summary>The app's link for a TMDB image path ("/abc.jpg"), or null.</summary>
    public static string? Image(string? path, string size) =>
        path is { Length: > 1 } && ImageName().IsMatch(path[1..]) ? $"/api/discover/img/{size}/{path[1..]}" : null;

    /// <summary>A cached TMDB image (fetched on first use), or null.</summary>
    public async Task<string?> ImageFileAsync(string size, string name, CancellationToken ct)
    {
        if (size is not ("w185" or "w342" or "w780" or "w1280") || !ImageName().IsMatch(name))
        {
            return null;
        }
        var file = Path.Combine(_imageDir, $"{size}-{name}");
        if (File.Exists(file))
        {
            return file;
        }
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(20));
            using var res = await _http.GetAsync($"{_imageHost}/t/p/{size}/{name}", HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (!res.IsSuccessStatusCode || res.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.Ordinal) != true)
            {
                return null;
            }
            var tmp = file + "." + Guid.NewGuid().ToString("N")[..6];
            await using (var fs = File.Create(tmp))
            {
                await res.Content.CopyToAsync(fs, cts.Token);
            }
            File.Move(tmp, file, overwrite: true);
            return file;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            return null;
        }
    }

    /// <summary>Removes cached answers and artwork older than a month.</summary>
    public void Prune()
    {
        foreach (var dir in new[] { _dir, _imageDir })
        {
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                try
                {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > MaxAge)
                    {
                        File.Delete(f);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    // ---- reading answers ----

    internal static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    internal static double? Num(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    internal static int? Int(JsonElement e, string name) => Num(e, name) is { } n ? (int)n : null;

    internal static IEnumerable<JsonElement> List(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    internal static int? Year(string? date) =>
        date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var y) ? y : null;

    [GeneratedRegex(@"^([0-9a-fA-F]{32}|eyJ[\w-]+\.[\w-]+\.[\w-]+)$")]
    private static partial Regex KeyShape();

    [GeneratedRegex(@"^[A-Za-z0-9]{8,64}\.(jpg|png)$")]
    private static partial Regex ImageName();
}
