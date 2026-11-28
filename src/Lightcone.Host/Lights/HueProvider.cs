using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lightcone.Host.Lights;

/// <summary>
/// Philips Hue through the bridge's local API (no Hue account, no cloud): found with mDNS
/// (_hue._tcp) or Hue's discovery endpoint, paired by pressing the bridge's round button, then
/// rooms and zones are dimmed light by light so each one goes back to exactly where it was.
/// </summary>
public sealed class HueProvider(HttpClient http) : ILightProvider
{
    public const string ProviderId = "hue";
    public string Id => ProviderId;
    public string Name => "Philips Hue";
    public string Summary => "Rooms and zones on a Hue Bridge. Press the bridge's button to pair.";
    public PairKind Pairing => PairKind.Button;
    public string PairHint => "Press the round link button on top of your Hue Bridge.";

    /// <summary>Hue's discovery service (lists bridges on the same public IP); tests point it elsewhere.</summary>
    public string DiscoveryUrl { get; init; } = "https://discovery.meethue.com/";

    /// <summary>Bridges allow about ten commands a second; a short gap between lights keeps a big room from being dropped.</summary>
    public TimeSpan Gap { get; init; } = TimeSpan.FromMilliseconds(90);

    public async Task<IReadOnlyList<FoundDevice>> DiscoverAsync(CancellationToken ct)
    {
        var found = new Dictionary<string, FoundDevice>();
        var mdns = Mdns.BrowseAsync("_hue._tcp.local", TimeSpan.FromSeconds(3), ct);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            var list = await http.GetFromJsonAsync<JsonArray>(DiscoveryUrl, cts.Token);
            foreach (var b in list ?? [])
            {
                if (b?["internalipaddress"]?.GetValue<string>() is { } ip)
                {
                    found[ip] = new FoundDevice(Id, ip, "Hue Bridge", b["id"]?.GetValue<string>());
                }
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            AppLog.Info($"hue discovery service: {e.Message}");
        }
        foreach (var s in await mdns)
        {
            found[s.Address] = new FoundDevice(Id, s.Address, s.Instance is { Length: > 0 } n ? n : "Hue Bridge");
        }
        return found.Values.ToList();
    }

    private static string Base(string address) => address.Contains("://", StringComparison.Ordinal) ? address.TrimEnd('/') : $"http://{address}";

    public async Task<LightLink> PairAsync(FoundDevice device, CancellationToken ct)
    {
        var body = new JsonObject { ["devicetype"] = $"lightcone#{DeviceName()}" };
        JsonArray? reply;
        try
        {
            using var resp = await http.PostAsJsonAsync($"{Base(device.Address)}/api", body, ct);
            reply = await resp.Content.ReadFromJsonAsync<JsonArray>(ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new LightsException($"Couldn't reach the Hue Bridge at {device.Address}: {e.Message}", e);
        }
        var first = reply?.FirstOrDefault();
        if (first?["success"]?["username"]?.GetValue<string>() is { } user)
        {
            return new LightLink { Provider = Id, Address = device.Address, Name = device.Name, Token = user };
        }
        if (first?["error"]?["type"]?.GetValue<int>() == 101)
        {
            throw new PairPendingException("Waiting for the bridge's button");
        }
        throw new LightsException("The Hue Bridge said: " + (first?["error"]?["description"]?.GetValue<string>() ?? "no answer"));
    }

    internal static string DeviceName()
    {
        var n = new string(Environment.MachineName.Where(char.IsLetterOrDigit).Take(19).ToArray());
        return n.Length > 0 ? n : "device";
    }

    private async Task<JsonObject> GetAsync(LightLink link, string path, CancellationToken ct)
    {
        try
        {
            var o = await http.GetFromJsonAsync<JsonNode>($"{Base(link.Address)}/api/{link.Token}/{path}", ct);
            if (o is JsonArray arr && arr.FirstOrDefault()?["error"] is { } err)
            {
                throw new LightsException(err["type"]?.GetValue<int>() == 1
                    ? "The Hue Bridge no longer knows Lightcone. Pair it again in Settings > Cinema."
                    : "The Hue Bridge said: " + err["description"]);
            }
            return o as JsonObject ?? [];
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new LightsException($"Couldn't reach the Hue Bridge at {link.Address}: {e.Message}", e);
        }
    }

    public async Task<IReadOnlyList<LightTarget>> TargetsAsync(LightLink link, CancellationToken ct)
    {
        var groups = await GetAsync(link, "groups", ct);
        return groups
            .Where(g => g.Value?["type"]?.GetValue<string>() is "Room" or "Zone")
            .Select(g => new LightTarget(g.Key, g.Value!["name"]?.GetValue<string>() ?? g.Key, g.Value["type"]!.GetValue<string>()))
            .OrderBy(t => t.Kind).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public ILightSession Open(LightLink link) => new Session(this, link);

    private sealed record Was(string Id, bool On, int Bri);

    private sealed class Session(HueProvider hue, LightLink link) : ILightSession
    {
        private List<Was>? _was;

        public async Task DimAsync(double level, double seconds, CancellationToken ct)
        {
            var groups = await hue.GetAsync(link, "groups", ct);
            var lights = await hue.GetAsync(link, "lights", ct);
            var ids = link.Targets.SelectMany(t => groups[t]?["lights"]?.AsArray().Select(x => x?.GetValue<string>()) ?? []).OfType<string>().Distinct().ToList();
            // Remember once: a second Dim (credits → next film) must not save the dimmed state as "before".
            _was ??= ids.Select(id => lights[id]?["state"] is { } s
                    ? new Was(id, s["on"]?.GetValue<bool>() == true && s["reachable"]?.GetValue<bool>() != false, s["bri"]?.GetValue<int>() ?? 254)
                    : null).OfType<Was>().ToList();
            foreach (var w in _was.Where(w => w.On))
            {
                var bri = (int)Math.Round(Fade.Target(w.Bri / 254.0, level) * 254);
                var state = bri < 1 ? new JsonObject { ["on"] = false } : new JsonObject { ["bri"] = Math.Max(1, bri) };
                state["transitiontime"] = (int)Math.Round(seconds * 10);
                await hue.PutAsync(link, w.Id, state, ct);
            }
            AppLog.Info($"hue: dimmed {_was.Count(w => w.On)} of {_was.Count} lights to {level:0.##} over {seconds:0.#} s");
        }

        public async Task RestoreAsync(double seconds, CancellationToken ct)
        {
            if (_was == null)
            {
                return;
            }
            foreach (var w in _was.Where(w => w.On))
            {
                await hue.PutAsync(link, w.Id, new JsonObject { ["on"] = true, ["bri"] = w.Bri, ["transitiontime"] = (int)Math.Round(seconds * 10) }, ct);
            }
            AppLog.Info($"hue: restored {_was.Count(w => w.On)} lights over {seconds:0.#} s");
            _was = null;
        }
    }

    private async Task PutAsync(LightLink link, string light, JsonObject state, CancellationToken ct)
    {
        try
        {
            using var resp = await http.PutAsJsonAsync($"{Base(link.Address)}/api/{link.Token}/lights/{light}/state", state, ct);
            resp.EnsureSuccessStatusCode();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new LightsException($"Couldn't reach the Hue Bridge at {link.Address}: {e.Message}", e);
        }
        await Task.Delay(Gap, ct);
    }

    internal static string Num(double v) => v.ToString(CultureInfo.InvariantCulture);
}
