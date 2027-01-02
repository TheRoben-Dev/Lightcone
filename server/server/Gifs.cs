using System.Text.Json;
using System.Text.RegularExpressions;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>A GIF someone picked. It stays with the service; the page loads it from there.</summary>
public sealed record Gif(string Url, int W, int H, string? Title);

/// <summary>
/// GIFs from KLIPY. Its rules want searches and pictures to come straight from each person's browser, with nothing
/// stored in between, so the server only keeps the key (gifs.json) and hands it to people who are signed in.
/// </summary>
public sealed partial class Gifs
{
    private sealed record KeyFile(string Key);

    private readonly string _file;

    public Gifs(string dataDir)
    {
        _file = Path.Combine(dataDir, "gifs.json");
        try
        {
            Key = File.Exists(_file) ? JsonSerializer.Deserialize<KeyFile>(File.ReadAllText(_file), Json.Options)?.Key : null;
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            AppLog.Warn($"gifs: key file unreadable: {e.Message}");
        }
    }

    public string? Key { get; private set; }

    /// <summary>Keeps a key the page has already tried. False when it can't be one.</summary>
    public bool SetKey(string key)
    {
        key = key.Trim();
        if (!KeyShape().IsMatch(key))
        {
            return false;
        }
        Json.Save(_file, new KeyFile(key));
        Json.Private(_file);
        Key = key;
        return true;
    }

    public void ClearKey()
    {
        Key = null;
        File.Delete(_file);
    }

    /// <summary>The GIF as it may be shown to others. Null unless it is a picture at KLIPY: nobody can make others load something else.</summary>
    public static Gif? Check(Gif? g) =>
        g != null && g.Url is { Length: <= 600 } && Uri.TryCreate(g.Url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && u.UserInfo == ""
        && (u.Host == "klipy.com" || u.Host.EndsWith(".klipy.com", StringComparison.Ordinal)) && g.W is > 0 and <= 4000 && g.H is > 0 and <= 4000
            ? new(u.AbsoluteUri, g.W, g.H, Clips.Clean(g.Title, 120)) : null;

    public void Map(WebApplication app)
    {
        app.MapGet("/api/gifs", () => Results.Ok(new { key = Key }));
        app.MapPost("/api/admin/gifs", (KeyBody b) => SetKey(b.Key ?? "") ? Results.Ok(new { key = Key }) : Results.Json(new { error = "That doesn’t look like a KLIPY key." }, statusCode: 400));
        app.MapDelete("/api/admin/gifs", () =>
        {
            ClearKey();
            return Results.Ok(new { key = Key });
        });
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{16,200}$")]
    private static partial Regex KeyShape();
}
