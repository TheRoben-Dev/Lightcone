using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lightcone.Host.Jellyfin;

namespace Lightcone.Host.Server;

/// <summary>An account on a Lightcone Server.</summary>
public sealed record ServerProfile(string Id, string Username, string Name, string Role, int Color, bool HasPin, bool HasPassword);

/// <summary>What a Lightcone Server says before sign-in.</summary>
public sealed record ServerHello(string Url, string Name, string? Version, bool Setup, string? JellyfinState);

/// <summary>This device's link to a Lightcone Server: its address, the device key from pairing, and the account signed in.</summary>
public sealed record ServerLinkState(string Url, string DeviceKey, string? ServerId, string? AccountId, string? AccountName);

/// <summary>The Jellyfin side of a signed-in account: reached through the server's /jellyfin proxy.</summary>
public sealed record ServerConnection(ServerProfile Account, JellyfinServerInfo Server, JellyfinLogin Login);

/// <summary>An answer from a Lightcone Server that the person should read (wrong password, locked, not set up).</summary>
public sealed class LightconeServerException(string message) : InvalidOperationException(message);

/// <summary>
/// Lightcone Server in the native app. The server is a household Jellyfin plus accounts: the app
/// signs in once (user name and password, or a code from Settings › Devices, which signs in its maker)
/// and then talks to the server's Jellyfin through its /jellyfin proxy like any Jellyfin source,
/// so playback, progress, skipping and the rest all work as they do there. UI-free.
/// </summary>
public sealed class LightconeServerLink
{
    public const int DefaultPort = 8650;
    public const string DisplayName = "Lightcone Server";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private readonly string _file;
    private readonly HttpClient _http;
    private readonly JellyfinService _jellyfin;

    public LightconeServerLink(string configDir, JellyfinService jellyfin, HttpClient? http = null)
    {
        _file = Path.Combine(configDir, "lightcone-server.json");
        _jellyfin = jellyfin;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        State = AppHost.LoadJson<ServerLinkState>(_file);
    }

    /// <summary>Null until this device is paired with a server.</summary>
    public ServerLinkState? State { get; private set; }

    /// <summary>The Jellyfin source this link feeds, if it is signed in.</summary>
    public JellyfinSource? Source => State?.ServerId is { } id ? _jellyfin.Sources.FirstOrDefault(s => s.Entry.ServerId == id) : null;

    /// <summary>"192.168.1.20" → "http://192.168.1.20:8650". A scheme or port that is typed is kept.</summary>
    public static string NormalizeUrl(string address)
    {
        var a = address.Trim().TrimEnd('/');
        if (a.Length == 0)
        {
            throw new ArgumentException("Type the server's address.");
        }
        var hasScheme = a.Contains("://", StringComparison.Ordinal);
        if (!Uri.TryCreate(hasScheme ? a : "http://" + a, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new ArgumentException($"“{address}” isn't an address. Try something like 192.168.1.20 or lightcone.local.");
        }
        var b = new UriBuilder(uri) { Path = uri.AbsolutePath.TrimEnd('/'), Query = "", Fragment = "" };
        var portTyped = a.AsSpan(hasScheme ? a.IndexOf("://", StringComparison.Ordinal) + 3 : 0).ToString().Split('/')[0].Contains(':');
        if (!portTyped && !hasScheme)
        {
            b.Port = DefaultPort;
        }
        return b.Uri.ToString().TrimEnd('/');
    }

    /// <summary>Checks that the address is a Lightcone Server and whether it is set up yet.</summary>
    public async Task<ServerHello> HelloAsync(string address, CancellationToken ct = default)
    {
        var url = NormalizeUrl(address);
        HelloDto? dto;
        try
        {
            dto = await _http.GetFromJsonAsync<HelloDto>(url + "/api/hello", Json, ct);
        }
        catch (JsonException)
        {
            throw new LightconeServerException($"Something answered at {url}, but it isn't a Lightcone Server.");
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            throw new LightconeServerException($"Something answered at {url}, but it isn't a Lightcone Server.");
        }
        catch (HttpRequestException e)
        {
            throw new LightconeServerException($"Couldn't reach {url}: {e.Message} Check the address, and that this device is on the same network (or Tailscale).");
        }
        if (dto?.Name != DisplayName)
        {
            throw new LightconeServerException($"Something answered at {url}, but it isn't a Lightcone Server.");
        }
        return new ServerHello(url, dto.Name, dto.Version, dto.Setup, dto.Jellyfin);
    }

    /// <summary>Pairs and signs in as one account in one go. Returns the connection to add.</summary>
    public async Task<ServerConnection> LoginAsync(string url, string username, string password, string deviceName, CancellationToken ct = default)
    {
        var r = await PostAsync<LoginDto>(url + "/api/native/login", null, new { username, password, deviceName }, ct);
        var connection = ToConnection(url, r.Account!, r.Jellyfin!);
        Save(new ServerLinkState(url, r.DeviceKey!, connection.Server.Id, connection.Account.Id, connection.Account.Name));
        return connection;
    }

    /// <summary>Signs in as the person who made a code under the server's Settings › Devices. Returns the connection to add.</summary>
    public async Task<ServerConnection> PairAsync(string url, string code, string deviceName, CancellationToken ct = default)
    {
        var digits = new string(code.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        var paired = await PostAsync<PairDto>(url + "/api/native/pair", null, new { code = digits, name = deviceName }, ct);
        var maker = paired.Profiles?.FirstOrDefault() ?? throw new LightconeServerException("That code doesn't belong to an account. Make one on the server's site under Settings › Devices, or sign in with your user name and password.");
        var r = await PostAsync<ProfileDto>(url + "/api/native/profile", paired.DeviceKey, new { id = maker.Id }, ct);
        var connection = ToConnection(url, r.Account!, r.Jellyfin!);
        Save(new ServerLinkState(url, paired.DeviceKey!, connection.Server.Id, connection.Account.Id, connection.Account.Name));
        return connection;
    }

    /// <summary>Adds the server's library as a Jellyfin source (replacing the last account's).</summary>
    public Task<JellyfinSource> ConnectAsync(ServerConnection c, CancellationToken ct = default) => _jellyfin.AddServerAsync(c.Server, c.Login, ct);

    /// <summary>Forgets the server on this device (the device stays listed on the server until removed there).</summary>
    public void Forget()
    {
        if (State?.ServerId is { } id)
        {
            _jellyfin.RemoveServer(id);
        }
        State = null;
        try
        {
            File.Delete(_file);
        }
        catch (IOException)
        {
        }
    }

    private static ServerConnection ToConnection(string url, ServerProfile account, JellyfinDto j) =>
        new(account, new JellyfinServerInfo(url + (j.Path ?? "/jellyfin"), j.ServerId!, DisplayName, null), new JellyfinLogin(j.UserId!, account.Name, j.Token!));

    private void Save(ServerLinkState state)
    {
        State = state;
        AppHost.SaveJson(_file, state);
    }

    private async Task<T> PostAsync<T>(string url, string? deviceKey, object body, CancellationToken ct) where T : class
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body, options: Json) };
        if (deviceKey != null)
        {
            req.Headers.Authorization = new("Bearer", deviceKey);
        }
        return await SendAsync<T>(req, ct) ?? throw new LightconeServerException("The server sent an empty answer.");
    }

    private async Task<T?> SendAsync<T>(HttpRequestMessage req, CancellationToken ct) where T : class
    {
        using var res = await _http.SendAsync(req, ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new LightconeServerException("This device was removed on the server. Pair it again.");
        }
        if (!res.IsSuccessStatusCode)
        {
            string? msg = null;
            try
            {
                msg = (await res.Content.ReadFromJsonAsync<ErrorDto>(Json, ct))?.Error;
            }
            catch (JsonException)
            {
            }
            throw new LightconeServerException(msg ?? $"The server answered {(int)res.StatusCode} {res.ReasonPhrase}.");
        }
        return await res.Content.ReadFromJsonAsync<T>(Json, ct);
    }

    private sealed record HelloDto(string? Name, string? Version, bool Setup, string? Jellyfin);
    private sealed record ErrorDto(string? Error);
    private sealed record JellyfinDto(string? Path, string? ServerId, string? UserId, string? UserName, string? Token, string? DeviceId);
    private sealed record LoginDto(string? DeviceKey, ServerProfile? Account, List<ServerProfile>? Profiles, JellyfinDto? Jellyfin);
    private sealed record PairDto(string? DeviceKey, List<ServerProfile>? Profiles);
    private sealed record ProfileDto(ServerProfile? Account, JellyfinDto? Jellyfin);
}
