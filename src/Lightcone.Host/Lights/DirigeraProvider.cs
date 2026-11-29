using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lightcone.Host.Lights;

/// <summary>
/// IKEA Dirigera hub (TRÅDFRI and newer IKEA lights) over its local API on port 8443: found with
/// mDNS (_ihsp._tcp), paired with an OAuth code that the hub hands over once its action button is
/// pressed. The hub's certificate is self-signed, so it's pinned on first contact (trust on first
/// use) and must match afterwards. Lights are grouped by the rooms set up in the IKEA app.
/// </summary>
public sealed class DirigeraProvider : ILightProvider
{
    public const string ProviderId = "dirigera";
    public string Id => ProviderId;
    public string Name => "IKEA Dirigera";
    public string Summary => "IKEA smart lights through the Dirigera hub. Press the hub's action button to pair.";
    public PairKind Pairing => PairKind.Button;
    public string PairHint => "Press the action button on the bottom of the Dirigera hub.";

    private readonly Func<string?, HttpClient> _client;
    private readonly Dictionary<string, (string Verifier, string Code)> _pending = new();

    /// <param name="client">Makes the HTTP client for a hub, given its pinned certificate hash (tests pass a fake).</param>
    public DirigeraProvider(Func<string?, HttpClient>? client = null) =>
        _client = client ?? (pin => _clients.TryGetValue(pin ?? "", out var c) ? c : _clients[pin ?? ""] = Pinned(pin));

    private readonly Dictionary<string, HttpClient> _clients = new();

    /// <summary>Certificate hash seen on the last connection (stored with the link at pairing).</summary>
    private string? _seenCert;

    private HttpClient Pinned(string? pin)
    {
        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, cert, _, errors) =>
            {
                if (cert == null)
                {
                    return false;
                }
                var hash = Convert.ToHexString(SHA256.HashData(cert.RawData));
                _seenCert = hash;
                // The hub's own self-signed certificate: accepted when it's the pinned one (or on the very first contact).
                return errors == SslPolicyErrors.None || pin == null || string.Equals(pin, hash, StringComparison.OrdinalIgnoreCase);
            },
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
    }

    public async Task<IReadOnlyList<FoundDevice>> DiscoverAsync(CancellationToken ct)
    {
        var found = await Mdns.BrowseAsync("_ihsp._tcp.local", TimeSpan.FromSeconds(3), ct);
        return found.Select(s => new FoundDevice(Id, s.Address, "IKEA Dirigera hub")).DistinctBy(d => d.Address).ToList();
    }

    private static string Base(string address) => $"https://{address}:8443/v1";

    internal static (string Verifier, string Challenge) Pkce()
    {
        const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        var verifier = new string(RandomNumberGenerator.GetItems<char>(chars, 128));
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return (verifier, challenge);
    }

    /// <summary>First call: asks the hub for a code (then waits for the button). Later calls: trade the code for a token.</summary>
    public async Task<LightLink> PairAsync(FoundDevice device, CancellationToken ct)
    {
        var http = _client(null);
        try
        {
            if (!_pending.TryGetValue(device.Address, out var p))
            {
                var (verifier, challenge) = Pkce();
                var auth = await http.GetFromJsonAsync<JsonObject>(
                    $"{Base(device.Address)}/oauth/authorize?audience=homesmart.local&response_type=code&code_challenge={challenge}&code_challenge_method=S256", ct);
                var code = auth?["code"]?.GetValue<string>() ?? throw new LightsException("The hub sent no pairing code.");
                _pending[device.Address] = p = (verifier, code);
            }
            var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["code"] = p.Code,
                ["name"] = HueProvider.DeviceName(),
                ["grant_type"] = "authorization_code",
                ["code_verifier"] = p.Verifier,
            });
            using var resp = await http.PostAsync($"{Base(device.Address)}/oauth/token", form, ct);
            if (resp.StatusCode == System.Net.HttpStatusCode.Forbidden)
            {
                throw new PairPendingException("Waiting for the hub's action button");
            }
            resp.EnsureSuccessStatusCode();
            var token = (await resp.Content.ReadFromJsonAsync<JsonObject>(ct))?["access_token"]?.GetValue<string>()
                ?? throw new LightsException("The hub sent no key.");
            _pending.Remove(device.Address);
            var link = new LightLink { Provider = Id, Address = device.Address, Name = device.Name, Token = token };
            if (_seenCert != null)
            {
                link.Extra["cert"] = _seenCert;
            }
            return link;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new LightsException($"Couldn't reach the Dirigera hub at {device.Address}: {e.Message}", e);
        }
    }

    private async Task<JsonArray> DevicesAsync(LightLink link, CancellationToken ct)
    {
        var http = _client(link.Extra.GetValueOrDefault("cert"));
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{Base(link.Address)}/devices");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", link.Token);
        try
        {
            using var resp = await http.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
            return (await resp.Content.ReadFromJsonAsync<JsonArray>(ct)) ?? [];
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new LightsException($"Couldn't reach the Dirigera hub at {link.Address}: {e.Message}", e);
        }
    }

    private static IEnumerable<JsonObject> Lights(JsonArray devices) =>
        devices.OfType<JsonObject>().Where(d => d["deviceType"]?.GetValue<string>() == "light");

    /// <summary>Rooms ("room:&lt;id&gt;") first, then single lights.</summary>
    public async Task<IReadOnlyList<LightTarget>> TargetsAsync(LightLink link, CancellationToken ct)
    {
        var lights = Lights(await DevicesAsync(link, ct)).ToList();
        var rooms = lights.Where(l => l["room"]?["id"] != null)
            .Select(l => new LightTarget("room:" + l["room"]!["id"]!.GetValue<string>(), l["room"]!["name"]?.GetValue<string>() ?? "Room", "Room"))
            .DistinctBy(t => t.Id).OrderBy(t => t.Name);
        var single = lights.Select(l => new LightTarget(l["id"]!.GetValue<string>(), l["attributes"]?["customName"]?.GetValue<string>() ?? "Light", "Light")).OrderBy(t => t.Name);
        return rooms.Concat(single).ToList();
    }

    public ILightSession Open(LightLink link) => new Session(this, link);

    private sealed record Was(string Id, bool On, int Level);

    private async Task PatchAsync(LightLink link, string id, JsonObject attributes, double seconds, CancellationToken ct)
    {
        var http = _client(link.Extra.GetValueOrDefault("cert"));
        var body = new JsonArray(new JsonObject { ["attributes"] = attributes, ["transitionTime"] = (int)(seconds * 1000) });
        using var req = new HttpRequestMessage(HttpMethod.Patch, $"{Base(link.Address)}/devices/{id}") { Content = JsonContent.Create(body) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", link.Token);
        try
        {
            using var resp = await http.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new LightsException($"Couldn't reach the Dirigera hub at {link.Address}: {e.Message}", e);
        }
    }

    private sealed class Session(DirigeraProvider hub, LightLink link) : ILightSession
    {
        private List<Was>? _was;

        public async Task DimAsync(double level, double seconds, CancellationToken ct)
        {
            if (_was == null)
            {
                var lights = Lights(await hub.DevicesAsync(link, ct));
                _was = lights.Where(l => link.Targets.Contains(l["id"]!.GetValue<string>()) || link.Targets.Contains("room:" + l["room"]?["id"]?.GetValue<string>()))
                    .Select(l => new Was(l["id"]!.GetValue<string>(), l["attributes"]?["isOn"]?.GetValue<bool>() == true && l["isReachable"]?.GetValue<bool>() != false,
                        l["attributes"]?["lightLevel"]?.GetValue<int>() ?? 100))
                    .ToList();
            }
            foreach (var w in _was.Where(w => w.On))
            {
                var to = (int)Math.Round(Fade.Target(w.Level / 100.0, level) * 100);
                await hub.PatchAsync(link, w.Id, to < 1 ? new JsonObject { ["isOn"] = false } : new JsonObject { ["lightLevel"] = to }, seconds, ct);
            }
        }

        public async Task RestoreAsync(double seconds, CancellationToken ct)
        {
            foreach (var w in _was?.Where(w => w.On) ?? [])
            {
                await hub.PatchAsync(link, w.Id, new JsonObject { ["isOn"] = true }, 0, ct);
                await hub.PatchAsync(link, w.Id, new JsonObject { ["lightLevel"] = w.Level }, seconds, ct);
            }
            _was = null;
        }
    }
}
