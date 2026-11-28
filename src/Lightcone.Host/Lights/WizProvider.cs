using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Lightcone.Host.Lights;

/// <summary>
/// WiZ bulbs (Philips WiZ and the many brands built on it) over their local UDP JSON API on port
/// 38899: a broadcast getPilot finds them, setPilot dims. WiZ has no transition time, so fades
/// are stepped in software.
/// </summary>
public sealed class WizProvider : ILightProvider
{
    public const string ProviderId = "wiz";
    public const int Port = 38899;
    public string Id => ProviderId;
    public string Name => "WiZ";
    public string Summary => "WiZ bulbs (Philips WiZ and other WiZ Connected brands). Found automatically, no pairing.";
    public PairKind Pairing => PairKind.None;
    public string PairHint => "Make sure the bulbs are on and \"Allow local communication\" is on in the WiZ app.";

    public IPEndPoint Broadcast { get; init; } = new(IPAddress.Broadcast, Port);

    internal sealed record Bulb(string Mac, string Ip, bool On, int Dimming);

    internal static byte[] Msg(string method, JsonObject? p = null) =>
        Encoding.UTF8.GetBytes(new JsonObject { ["method"] = method, ["params"] = p ?? new JsonObject() }.ToJsonString());

    internal static Bulb? Parse(byte[] data, string ip)
    {
        try
        {
            var r = JsonNode.Parse(data)?["result"];
            if (r?["mac"]?.GetValue<string>() is not { } mac)
            {
                return null;
            }
            return new Bulb(mac, ip, r["state"]?.GetValue<bool>() == true, r["dimming"]?.GetValue<int>() ?? 100);
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    internal async Task<List<Bulb>> ScanAsync(CancellationToken ct)
    {
        var replies = await Udp.AskAsync(Msg("getPilot"), Broadcast, TimeSpan.FromSeconds(1.5), ct);
        return replies.Select(r => Parse(r.Buffer, r.RemoteEndPoint.Address.ToString())).OfType<Bulb>().DistinctBy(b => b.Mac).ToList();
    }

    public async Task<IReadOnlyList<FoundDevice>> DiscoverAsync(CancellationToken ct)
    {
        var bulbs = await ScanAsync(ct);
        return bulbs.Count == 0 ? [] : [new FoundDevice(Id, "lan", bulbs.Count == 1 ? "1 WiZ light" : $"{bulbs.Count} WiZ lights")];
    }

    public Task<LightLink> PairAsync(FoundDevice device, CancellationToken ct) =>
        Task.FromResult(new LightLink { Provider = Id, Address = "lan", Name = "WiZ" });

    /// <summary>WiZ bulbs don't say their room or name over the LAN: they're listed by their last address digits.</summary>
    public async Task<IReadOnlyList<LightTarget>> TargetsAsync(LightLink link, CancellationToken ct) =>
        (await ScanAsync(ct)).Select(b => new LightTarget(b.Mac, $"WiZ light {b.Mac[^4..].ToUpperInvariant()} ({b.Ip})", "Light")).ToList();

    public ILightSession Open(LightLink link) => new Session(this, link);

    private static Task Set(Bulb b, bool on, int dimming) =>
        Udp.SendAsync(Msg("setPilot", on ? new JsonObject { ["state"] = true, ["dimming"] = Math.Clamp(dimming, 10, 100) } : new JsonObject { ["state"] = false }),
            new IPEndPoint(IPAddress.Parse(b.Ip), Port));

    private sealed class Session(WizProvider wiz, LightLink link) : ILightSession
    {
        private List<Bulb>? _was;
        private double _level = 0.1;

        public async Task DimAsync(double level, double seconds, CancellationToken ct)
        {
            _level = level;
            _was ??= (await wiz.ScanAsync(ct)).Where(b => link.Targets.Contains(b.Mac)).ToList();
            var on = _was.Where(b => b.On).ToList();
            var to = level;
            await Fade.StepAsync(1, 0, seconds, async k =>
            {
                foreach (var b in on)
                {
                    var target = Fade.Target(b.Dimming / 100.0, to);
                    var now = target + (b.Dimming / 100.0 - target) * k;
                    // WiZ's lowest is 10 %: below that the last step switches it off.
                    await Set(b, !(k == 0 && target < 0.1), (int)Math.Round(now * 100));
                }
            }, ct);
        }

        public async Task RestoreAsync(double seconds, CancellationToken ct)
        {
            var on = _was?.Where(b => b.On).ToList() ?? [];
            await Fade.StepAsync(0, 1, seconds, async k =>
            {
                foreach (var b in on)
                {
                    var from = Math.Max(0.1, Fade.Target(b.Dimming / 100.0, _level)) * 100;
                    await Set(b, true, (int)Math.Round(from + (b.Dimming - from) * k));
                }
            }, ct);
            _was = null;
        }
    }
}
