using System.Text.Json;
using Lightcone.Host.Remote;

namespace Lightcone.Web;

/// <summary>A desktop Lightcone this server can steer (its phone remote is on, Settings shows the PIN).</summary>
public sealed record RemoteLink(string Id, string Name, string Address, string Pin);

/// <summary>
/// The phone remote for desktop Lightcone, through this server: a phone on https can't reach a plain
/// http address on the LAN itself, and the PIN stays here (remotes.json) instead of on the phones.
/// </summary>
public sealed class Remotes(string file, HttpClient http)
{
    private readonly object _gate = new();
    private List<RemoteLink> _links = Load(file);

    public IReadOnlyList<RemoteLink> All
    {
        get
        {
            lock (_gate)
            {
                return _links.ToList();
            }
        }
    }

    public RemoteLink? Find(string id) => All.FirstOrDefault(l => l.Id == id);

    /// <summary>"192.168.0.20", "desk.local:8643" or a full URL, as the base URL of the remote server.</summary>
    public static string? Normalize(string address)
    {
        var a = address.Trim().TrimEnd('/');
        if (a.Length == 0)
        {
            return null;
        }
        if (!a.Contains("://", StringComparison.Ordinal))
        {
            a = "http://" + a;
        }
        if (!Uri.TryCreate(a, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
        {
            return null;
        }
        var port = u.IsDefaultPort && !address.Contains(':', StringComparison.Ordinal) ? RemoteServer.DefaultPort : u.Port;
        return $"{u.Scheme}://{u.Host}:{port}";
    }

    /// <summary>Checks the address and PIN against the desktop, then keeps the link.</summary>
    public async Task<(RemoteLink? Link, string? Error)> AddAsync(string address, string pin, string? name, CancellationToken ct)
    {
        if (Normalize(address) is not { } baseUrl)
        {
            return (null, "That address doesn't look right.");
        }
        var probe = new RemoteLink("", name ?? "", baseUrl, pin.Trim());
        var (state, error) = await StateAsync(probe, ct);
        if (state == null)
        {
            return (null, error);
        }
        var host = new Uri(baseUrl).Host;
        var link = probe with { Id = Guid.NewGuid().ToString("N")[..12], Name = string.IsNullOrWhiteSpace(name) ? $"Lightcone on {host}" : name.Trim() };
        lock (_gate)
        {
            _links.RemoveAll(l => l.Address == baseUrl);
            _links.Add(link);
            Json.Save(file, _links);
        }
        return (link, null);
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            _links.RemoveAll(l => l.Id == id);
            Json.Save(file, _links);
        }
    }

    public async Task<(JsonElement? State, string? Error)> StateAsync(RemoteLink link, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{link.Address}/api/state");
            req.Headers.Add("X-Lightcone-Pin", link.Pin);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(4));
            using var res = await http.SendAsync(req, cts.Token);
            if (res.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                return (null, "The PIN isn't right (desktop: Settings > Phone remote).");
            }
            if (res.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            {
                return (null, "Too many wrong PINs: wait a minute.");
            }
            res.EnsureSuccessStatusCode();
            return (await res.Content.ReadFromJsonAsync<JsonElement>(cts.Token), null);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException)
        {
            return (null, "Can't reach that Lightcone. Is it running with the phone remote on, on this network?");
        }
    }

    public async Task<bool> SendAsync(RemoteLink link, string? command, string? text, CancellationToken ct)
    {
        var query = command != null ? $"c={Uri.EscapeDataString(command)}" : $"t={Uri.EscapeDataString(text ?? "")}";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{link.Address}/api/{(command != null ? "cmd" : "text")}?{query}");
            req.Headers.Add("X-Lightcone-Pin", link.Pin);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(4));
            using var res = await http.SendAsync(req, cts.Token);
            return res.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }

    private static List<RemoteLink> Load(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<List<RemoteLink>>(File.ReadAllText(file), Json.Options) ?? [] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
