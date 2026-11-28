using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lightcone.Host.Lights;

/// <summary>
/// Home Assistant's REST API with a long-lived access token: the catch-all for lights Lightcone
/// doesn't talk to itself (HomeKit-only, Zigbee, Z-Wave, Matter, Tuya, SmartThings...). Light
/// entities are dimmed with light.turn_on's transition and put back to their saved brightness.
/// </summary>
public sealed class HomeAssistantProvider(HttpClient http) : ILightProvider
{
    public const string ProviderId = "homeassistant";
    public string Id => ProviderId;
    public string Name => "Home Assistant";
    public string Summary => "Any light Home Assistant controls, including HomeKit, Zigbee, Z-Wave and Matter devices.";
    public PairKind Pairing => PairKind.Token;
    public string PairHint => "In Home Assistant: your profile > Security > Long-lived access tokens > Create token.";

    public async Task<IReadOnlyList<FoundDevice>> DiscoverAsync(CancellationToken ct)
    {
        var found = await Mdns.BrowseAsync("_home-assistant._tcp.local", TimeSpan.FromSeconds(3), ct);
        return found.Select(s => new FoundDevice(Id, $"http://{s.Address}:{(s.Port > 0 ? s.Port : 8123)}", s.Instance is { Length: > 0 } n ? n : "Home Assistant")).ToList();
    }

    /// <summary>Checks the token (GET /api/ answers "API running.").</summary>
    public async Task<LightLink> PairAsync(FoundDevice device, CancellationToken ct)
    {
        if (device.Id is not { Length: > 0 } token)
        {
            throw new LightsException("Enter a long-lived access token first.");
        }
        var link = new LightLink { Provider = Id, Address = Normalize(device.Address), Name = device.Name, Token = token };
        using var resp = await SendAsync(link, HttpMethod.Get, "/api/", null, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            throw new LightsException("Home Assistant didn't accept that token.");
        }
        resp.EnsureSuccessStatusCode();
        return link;
    }

    /// <summary>"homeassistant.local" → "http://homeassistant.local:8123".</summary>
    public static string Normalize(string address)
    {
        var a = address.Trim().TrimEnd('/');
        if (!a.Contains("://", StringComparison.Ordinal))
        {
            a = "http://" + a;
        }
        var uri = new Uri(a);
        return uri.IsDefaultPort && !address.Contains(":" + uri.Port, StringComparison.Ordinal) ? $"{uri.Scheme}://{uri.Host}:8123" : a;
    }

    private async Task<HttpResponseMessage> SendAsync(LightLink link, HttpMethod method, string path, JsonObject? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, link.Address.TrimEnd('/') + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", link.Token);
        if (body != null)
        {
            req.Content = JsonContent.Create(body);
        }
        try
        {
            return await http.SendAsync(req, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new LightsException($"Couldn't reach Home Assistant at {link.Address}: {e.Message}", e);
        }
    }

    private async Task<JsonNode?> GetAsync(LightLink link, string path, CancellationToken ct)
    {
        using var resp = await SendAsync(link, HttpMethod.Get, path, null, ct);
        resp.EnsureSuccessStatusCode();
        try
        {
            return await resp.Content.ReadFromJsonAsync<JsonNode>(ct);
        }
        catch (JsonException e)
        {
            throw new LightsException("Home Assistant sent something unexpected.", e);
        }
    }

    public async Task<IReadOnlyList<LightTarget>> TargetsAsync(LightLink link, CancellationToken ct)
    {
        var states = await GetAsync(link, "/api/states", ct) as JsonArray ?? [];
        return states.OfType<JsonObject>()
            .Where(s => s["entity_id"]?.GetValue<string>()?.StartsWith("light.", StringComparison.Ordinal) == true)
            .Select(s => new LightTarget(s["entity_id"]!.GetValue<string>(), s["attributes"]?["friendly_name"]?.GetValue<string>() ?? s["entity_id"]!.GetValue<string>(), "Light"))
            .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public ILightSession Open(LightLink link) => new Session(this, link);

    private sealed record Was(string Entity, bool On, int Brightness);

    private sealed class Session(HomeAssistantProvider ha, LightLink link) : ILightSession
    {
        private List<Was>? _was;

        public async Task DimAsync(double level, double seconds, CancellationToken ct)
        {
            if (_was == null)
            {
                _was = [];
                foreach (var e in link.Targets)
                {
                    var s = await ha.GetAsync(link, $"/api/states/{e}", ct);
                    var on = s?["state"]?.GetValue<string>() == "on";
                    var bri = s?["attributes"]?["brightness"] is JsonValue v && v.TryGetValue<double>(out var b) ? (int)b : 255;
                    _was.Add(new Was(e, on, bri));
                }
            }
            foreach (var w in _was.Where(w => w.On))
            {
                var bri = (int)Math.Round(Fade.Target(w.Brightness / 255.0, level) * 255);
                await ha.CallAsync(link, bri < 1 ? "turn_off" : "turn_on", w.Entity, bri < 1 ? null : bri, seconds, ct);
            }
            AppLog.Info($"home assistant: dimmed {_was.Count(w => w.On)} lights to {level:0.##}");
        }

        public async Task RestoreAsync(double seconds, CancellationToken ct)
        {
            foreach (var w in _was?.Where(w => w.On) ?? [])
            {
                await ha.CallAsync(link, "turn_on", w.Entity, w.Brightness, seconds, ct);
            }
            _was = null;
        }
    }

    private async Task CallAsync(LightLink link, string service, string entity, int? brightness, double seconds, CancellationToken ct)
    {
        var body = new JsonObject { ["entity_id"] = entity, ["transition"] = Math.Round(seconds, 1) };
        if (brightness is { } b)
        {
            body["brightness"] = b;
        }
        using var resp = await SendAsync(link, HttpMethod.Post, $"/api/services/light/{service}", body, ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new LightsException($"Home Assistant refused {service} for {entity} ({(int)resp.StatusCode}).");
        }
    }
}
