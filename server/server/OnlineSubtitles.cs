using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <summary>
/// "Find subtitles online" for the server's own library. Jellyfin has no subtitle source of its own, so
/// this installs its official OpenSubtitles plugin and signs it in with the account an admin types in
/// Settings › Server. The sign-in lives only in the plugin's configuration.
/// </summary>
public sealed class OnlineSubtitles(JellyfinAdmin jellyfin)
{
    public const string PluginName = "Open Subtitles";
    public const string PluginId = "4b9ed42f-5185-48b5-9803-6ff2989014c4";

    private readonly object _gate = new();
    private string? _step;
    private string? _error;
    private bool? _ready;

    /// <summary>State is "off", "working" or "ready"; Step says what is happening, Error why the last try failed.</summary>
    public sealed record Status(string State, string? Username, string? Step, string? Error);

    public async Task<Status> StatusAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            if (_step != null)
            {
                return new Status("working", null, _step, null);
            }
        }
        string? user = null;
        var refused = false;
        if (await jellyfin.PluginAsync(PluginId, ct) is { Status: "Active" })
        {
            var cfg = await jellyfin.PluginConfigAsync(PluginId, ct);
            user = Text(cfg, "Username");
            refused = cfg["CredentialsInvalid"] is JsonValue v && v.TryGetValue<bool>(out var bad) && bad;
            if (Text(cfg, "Password") == null)
            {
                user = null;
            }
        }
        _ready = user != null && !refused;
        return new Status(_ready == true ? "ready" : "off", user, null, refused ? "OpenSubtitles stopped accepting this sign-in. Connect again." : _error);
    }

    /// <summary>Whether a search can find anything. Asks Jellyfin until it's set up, then remembers.</summary>
    public async Task<bool> ReadyAsync(CancellationToken ct) => _ready == true || (await StatusAsync(ct)).State == "ready";

    /// <summary>Starts connecting in the background (Jellyfin has to restart once). False when it's already at it.</summary>
    public bool Start(string username, string password)
    {
        lock (_gate)
        {
            if (_step != null)
            {
                return false;
            }
            _step = "Getting ready…";
            _error = null;
        }
        _ = Task.Run(async () =>
        {
            string? error = null;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
                await ConnectAsync(username, password, cts.Token);
                AppLog.Info("server: OpenSubtitles connected");
            }
            catch (SubtitleException e)
            {
                error = e.Message;
            }
            catch (OperationCanceledException)
            {
                error = "Jellyfin took too long. Try again.";
            }
            catch (Exception e)
            {
                AppLog.Warn($"server: OpenSubtitles setup: {e.GetType().Name}: {e.Message}");
                error = "Jellyfin couldn't set up OpenSubtitles. Check that the server is online, then try again.";
            }
            lock (_gate)
            {
                _step = null;
                _error = error;
                _ready = null;
            }
        });
        return true;
    }

    public async Task DisconnectAsync(CancellationToken ct)
    {
        _ready = null;
        _error = null;
        if (await jellyfin.PluginAsync(PluginId, ct) is { Status: "Active" })
        {
            await SignInAsync("", "", ct);
        }
    }

    private async Task ConnectAsync(string username, string password, CancellationToken ct)
    {
        var plugin = await jellyfin.PluginAsync(PluginId, ct);
        if (plugin is not { Status: "Active" })
        {
            if (plugin is not { Status: "Restart" })
            {
                Step("Adding OpenSubtitles to Jellyfin…");
                await jellyfin.InstallPluginAsync(PluginName, PluginId, ct);
                // Jellyfin can answer before the download is unpacked.
                while (await jellyfin.PluginAsync(PluginId, ct) == null)
                {
                    await Task.Delay(1000, ct);
                }
            }
            Step("Restarting Jellyfin…");
            await jellyfin.RestartAsync(ct);
            await WaitActiveAsync(ct);
        }
        Step("Signing in to OpenSubtitles…");
        var (status, body) = await jellyfin.TryPostAsync("/Jellyfin.Plugin.OpenSubtitles/ValidateLoginInfo", new { Username = username, Password = password }, ct);
        if (status != HttpStatusCode.OK)
        {
            throw new SubtitleException(status == HttpStatusCode.Unauthorized ? "OpenSubtitles didn't accept that user name and password." : $"OpenSubtitles can't sign in right now ({(int)status}). {Message(body)}".TrimEnd());
        }
        await SignInAsync(username, password, ct);
    }

    private async Task WaitActiveAsync(CancellationToken ct)
    {
        while (true)
        {
            await Task.Delay(2000, ct);
            try
            {
                var p = await jellyfin.PluginAsync(PluginId, ct);
                if (p is { Status: "Active" })
                {
                    return;
                }
                if (p is { Status: "NotSupported" or "Malfunctioned" or "Disabled" })
                {
                    throw new SubtitleException($"Jellyfin couldn't load its OpenSubtitles plugin ({p.Value.Status}).");
                }
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or IOException)
            {
                // Still restarting.
            }
        }
    }

    private async Task SignInAsync(string username, string password, CancellationToken ct)
    {
        var cfg = await jellyfin.PluginConfigAsync(PluginId, ct);
        cfg["Username"] = username;
        cfg["Password"] = password;
        cfg["CredentialsInvalid"] = false;
        await jellyfin.SetPluginConfigAsync(PluginId, cfg, ct);
    }

    private void Step(string what)
    {
        lock (_gate)
        {
            _step = what;
        }
    }

    private static string? Text(JsonObject o, string name) => o[name] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    /// <summary>The plugin answers a refusal as {"Message": "…"}.</summary>
    internal static string Message(string body)
    {
        try
        {
            return JsonNode.Parse(body) is JsonObject o ? Text(o, "Message") ?? Text(o, "message") ?? "" : "";
        }
        catch (JsonException)
        {
            return "";
        }
    }
}
