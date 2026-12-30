using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Lightcone.Web;

/// <summary>
/// Artwork through the server: the app gets "/api/img/&lt;key&gt;" links, never the media server's
/// URL (which carries its token). Keys map to source URLs (or local files) in memory and in
/// images.json; fetched images are cached on disk.
/// </summary>
public sealed partial class Images
{
    private readonly ConcurrentDictionary<string, string> _urls = new();
    private readonly string _dir;
    private readonly string _index;
    private readonly HttpClient _http;
    private int _dirty;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();

    public Images(string cacheDir, HttpClient http)
    {
        _dir = Path.Combine(cacheDir, "img");
        _index = Path.Combine(cacheDir, "images.json");
        _http = http;
        Directory.CreateDirectory(_dir);
        try
        {
            if (File.Exists(_index) && System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_index)) is { } saved)
            {
                foreach (var (k, v) in saved)
                {
                    _urls[k] = v;
                }
            }
        }
        catch (System.Text.Json.JsonException)
        {
        }
        _ = Task.Run(SaveLoop);
    }

    /// <summary>The app-facing link for an image URL or local path, or null.</summary>
    public string? Link(string? url)
    {
        if (string.IsNullOrEmpty(url))
        {
            return null;
        }
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(Identity(url))))[..20].ToLowerInvariant();
        if (!_urls.TryGetValue(key, out var known) || known != url)
        {
            _urls[key] = url; // the newest way to reach it
            Interlocked.Exchange(ref _dirty, 1);
        }
        return "/api/img/" + key;
    }

    /// <summary>
    /// What makes a picture the same picture. A Plex server is reached at several addresses, with
    /// tokens that change; its artwork path carries the item and the time the artwork last changed, so
    /// that alone names it, and devices keep their copy when only the way there differs.
    /// </summary>
    internal static string Identity(string url)
    {
        var at = url.IndexOf("/photo/:/transcode?", StringComparison.Ordinal);
        if (at < 0)
        {
            return url;
        }
        var token = url.IndexOf("&X-Plex-Token=", at, StringComparison.Ordinal);
        // Without a time in it the path could stand for something else later, or on another server.
        return token > 0 && PlexArt().IsMatch(url[at..token]) ? "plex:" + url[at..token] : url;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"&url=%2Flibrary%2F.+%2F\d{9,}$")]
    private static partial System.Text.RegularExpressions.Regex PlexArt();

    /// <summary>The image file for a key (fetched on first use), or null.</summary>
    public async Task<(string Path, string Type)?> GetAsync(string key, CancellationToken ct)
    {
        if (!_urls.TryGetValue(key, out var url))
        {
            return null;
        }
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            return File.Exists(url) ? (url, TypeOf(url)) : null;
        }
        var file = Path.Combine(_dir, key);
        if (File.Exists(file))
        {
            return (file, Sniff(file));
        }
        var gate = _locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (!File.Exists(file))
            {
                using var res = await _http.GetAsync(url, ct);
                if (!res.IsSuccessStatusCode)
                {
                    return null;
                }
                var tmp = file + ".tmp";
                await using (var fs = File.Create(tmp))
                {
                    await res.Content.CopyToAsync(fs, ct);
                }
                File.Move(tmp, file, overwrite: true);
            }
            return (file, Sniff(file));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    private static string TypeOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        _ => "image/jpeg",
    };

    private static string Sniff(string file)
    {
        Span<byte> head = stackalloc byte[12];
        using var fs = File.OpenRead(file);
        var n = fs.Read(head);
        if (n >= 4 && head[0] == 0x89 && head[1] == 0x50)
        {
            return "image/png";
        }
        if (n >= 12 && head[8] == 'W' && head[9] == 'E' && head[10] == 'B' && head[11] == 'P')
        {
            return "image/webp";
        }
        return "image/jpeg";
    }

    private async Task SaveLoop()
    {
        while (true)
        {
            await Task.Delay(TimeSpan.FromSeconds(20));
            if (Interlocked.Exchange(ref _dirty, 0) == 1)
            {
                try
                {
                    var tmp = _index + ".tmp";
                    await File.WriteAllTextAsync(tmp, System.Text.Json.JsonSerializer.Serialize(_urls));
                    File.Move(tmp, _index, overwrite: true);
                }
                catch (IOException)
                {
                }
            }
        }
    }
}
