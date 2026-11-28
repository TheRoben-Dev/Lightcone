using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lightcone.Host.Lights;

/// <summary>
/// Nanoleaf panels (Shapes, Canvas, Lines, Elements, Light Panels) over their local OpenAPI on
/// port 16021: found with mDNS (_nanoleafapi._tcp), paired by holding the power button for 5–7
/// seconds, dimmed with the panel's own brightness duration.
/// </summary>
public sealed class NanoleafProvider(HttpClient http) : ILightProvider
{
    public const string ProviderId = "nanoleaf";
    public string Id => ProviderId;
    public string Name => "Nanoleaf";
    public string Summary => "Nanoleaf panels and lines. Hold the power button for 5 seconds to pair.";
    public PairKind Pairing => PairKind.Button;
    public string PairHint => "Hold the power button on the Nanoleaf controller for 5–7 seconds, until the lights flash.";

    public async Task<IReadOnlyList<FoundDevice>> DiscoverAsync(CancellationToken ct)
    {
        var found = await Mdns.BrowseAsync("_nanoleafapi._tcp.local", TimeSpan.FromSeconds(3), ct);
        return found.Select(s => new FoundDevice(Id, $"{s.Address}:{(s.Port > 0 ? s.Port : 16021)}", s.Instance is { Length: > 0 } n ? n : "Nanoleaf")).ToList();
    }

    private static string Base(string address) => address.Contains(':') ? $"http://{address}" : $"http://{address}:16021";

    public async Task<LightLink> PairAsync(FoundDevice device, CancellationToken ct)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await http.PostAsync($"{Base(device.Address)}/api/v1/new", null, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new LightsException($"Couldn't reach the Nanoleaf at {device.Address}: {e.Message}", e);
        }
        using (resp)
        {
            if (resp.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized)
            {
                throw new PairPendingException("Waiting for the power button");
            }
            resp.EnsureSuccessStatusCode();
            var o = await resp.Content.ReadFromJsonAsync<JsonObject>(ct);
            var token = o?["auth_token"]?.GetValue<string>() ?? throw new LightsException("The Nanoleaf sent no key.");
            return new LightLink { Provider = Id, Address = device.Address, Name = device.Name, Token = token, Targets = ["all"] };
        }
    }

    public Task<IReadOnlyList<LightTarget>> TargetsAsync(LightLink link, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<LightTarget>>([new LightTarget("all", link.Name is { Length: > 0 } n ? n : "Nanoleaf", "Panels")]);

    public ILightSession Open(LightLink link) => new Session(this, link);

    internal HttpClient Http => http;

    private async Task PutAsync(LightLink link, JsonObject state, CancellationToken ct)
    {
        try
        {
            using var resp = await http.PutAsJsonAsync($"{Base(link.Address)}/api/v1/{link.Token}/state", state, ct);
            resp.EnsureSuccessStatusCode();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new LightsException($"Couldn't reach the Nanoleaf at {link.Address}: {e.Message}", e);
        }
    }

    private sealed class Session(NanoleafProvider nano, LightLink link) : ILightSession
    {
        private (bool On, int Brightness)? _was;

        public async Task DimAsync(double level, double seconds, CancellationToken ct)
        {
            if (link.Targets.Count == 0)
            {
                return;
            }
            if (_was == null)
            {
                try
                {
                    var s = await nano.Http.GetFromJsonAsync<JsonObject>($"{Base(link.Address)}/api/v1/{link.Token}/state", ct);
                    _was = (s?["on"]?["value"]?.GetValue<bool>() == true, s?["brightness"]?["value"]?.GetValue<int>() ?? 100);
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
                {
                    throw new LightsException($"Couldn't reach the Nanoleaf at {link.Address}: {e.Message}", e);
                }
            }
            if (_was is not { On: true } w)
            {
                return;
            }
            var to = (int)Math.Round(Fade.Target(w.Brightness / 100.0, level) * 100);
            await nano.PutAsync(link, new JsonObject { ["brightness"] = new JsonObject { ["value"] = to, ["duration"] = (int)Math.Ceiling(seconds) } }, ct);
            if (to <= 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds), ct);
                await nano.PutAsync(link, new JsonObject { ["on"] = new JsonObject { ["value"] = false } }, ct);
            }
        }

        public async Task RestoreAsync(double seconds, CancellationToken ct)
        {
            if (_was is { On: true } w)
            {
                await nano.PutAsync(link, new JsonObject { ["on"] = new JsonObject { ["value"] = true } }, ct);
                await nano.PutAsync(link, new JsonObject { ["brightness"] = new JsonObject { ["value"] = w.Brightness, ["duration"] = (int)Math.Ceiling(seconds) } }, ct);
            }
            _was = null;
        }
    }
}
