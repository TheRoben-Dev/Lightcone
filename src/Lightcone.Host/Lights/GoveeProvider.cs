using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Lightcone.Host.Lights;

/// <summary>
/// Govee lights over the Govee LAN API: a multicast scan (239.255.255.250:4001, answers on 4002),
/// devStatus to read brightness, turn / brightness to change it (port 4003). Each light needs
/// "LAN Control" switched on in the Govee app. No transition time, so fades are stepped.
/// </summary>
public sealed class GoveeProvider : ILightProvider
{
    public const string ProviderId = "govee";
    public const int ScanPort = 4001, ReplyPort = 4002, ControlPort = 4003;
    public string Id => ProviderId;
    public string Name => "Govee";
    public string Summary => "Govee lights with LAN Control switched on in the Govee app. Found automatically.";
    public PairKind Pairing => PairKind.None;
    public string PairHint => "In the Govee app, open each light's settings and turn on LAN Control.";

    public IPEndPoint ScanGroup { get; init; } = new(IPAddress.Parse("239.255.255.250"), ScanPort);

    internal sealed record Light(string Mac, string Ip, string Sku);

    internal static byte[] Msg(string cmd, JsonObject data) =>
        Encoding.UTF8.GetBytes(new JsonObject { ["msg"] = new JsonObject { ["cmd"] = cmd, ["data"] = data } }.ToJsonString());

    internal static JsonNode? Data(byte[] reply, string cmd)
    {
        try
        {
            var msg = JsonNode.Parse(reply)?["msg"];
            return msg?["cmd"]?.GetValue<string>() == cmd ? msg["data"] : null;
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    internal async Task<List<Light>> ScanAsync(CancellationToken ct)
    {
        try
        {
            var replies = await Udp.AskAsync(Msg("scan", new JsonObject { ["account_topic"] = "reserve" }), ScanGroup, TimeSpan.FromSeconds(2), ct, localPort: ReplyPort);
            return replies.Select(r => Data(r.Buffer, "scan")).OfType<JsonNode>()
                .Select(d => new Light(d["device"]?.GetValue<string>() ?? "", d["ip"]?.GetValue<string>() ?? "", d["sku"]?.GetValue<string>() ?? "Govee"))
                .Where(l => l.Mac.Length > 0 && l.Ip.Length > 0).DistinctBy(l => l.Mac).ToList();
        }
        catch (System.Net.Sockets.SocketException e)
        {
            AppLog.Info($"govee scan: {e.Message}");  // port 4002 taken by another Govee app
            return [];
        }
    }

    public async Task<IReadOnlyList<FoundDevice>> DiscoverAsync(CancellationToken ct)
    {
        var lights = await ScanAsync(ct);
        return lights.Count == 0 ? [] : [new FoundDevice(Id, "lan", lights.Count == 1 ? "1 Govee light" : $"{lights.Count} Govee lights")];
    }

    public Task<LightLink> PairAsync(FoundDevice device, CancellationToken ct) =>
        Task.FromResult(new LightLink { Provider = Id, Address = "lan", Name = "Govee" });

    public async Task<IReadOnlyList<LightTarget>> TargetsAsync(LightLink link, CancellationToken ct) =>
        (await ScanAsync(ct)).Select(l => new LightTarget(l.Mac, $"{l.Sku} ({l.Ip})", "Light")).ToList();

    public ILightSession Open(LightLink link) => new Session(this, link);

    private sealed record Was(Light Light, bool On, int Brightness);

    private static Task Send(Light l, string cmd, JsonObject data) => Udp.SendAsync(Msg(cmd, data), new IPEndPoint(IPAddress.Parse(l.Ip), ControlPort));

    private sealed class Session(GoveeProvider govee, LightLink link) : ILightSession
    {
        private List<Was>? _was;
        private double _level;

        public async Task DimAsync(double level, double seconds, CancellationToken ct)
        {
            _level = level;
            if (_was == null)
            {
                _was = [];
                foreach (var l in (await govee.ScanAsync(ct)).Where(l => link.Targets.Contains(l.Mac)))
                {
                    var r = await Udp.AskAsync(Msg("devStatus", []), new IPEndPoint(IPAddress.Parse(l.Ip), ControlPort), TimeSpan.FromSeconds(1), ct, localPort: ReplyPort, expect: 1);
                    var d = r.Select(x => Data(x.Buffer, "devStatus")).FirstOrDefault(x => x != null);
                    _was.Add(new Was(l, d?["onOff"]?.GetValue<int>() == 1, d?["brightness"]?.GetValue<int>() ?? 100));
                }
            }
            var on = _was.Where(w => w.On).ToList();
            await Fade.StepAsync(1, 0, seconds, async k =>
            {
                foreach (var w in on)
                {
                    var target = Fade.Target(w.Brightness / 100.0, level);
                    if (k == 0 && target < 0.01)
                    {
                        await Send(w.Light, "turn", new JsonObject { ["value"] = 0 });
                        continue;
                    }
                    var now = target + (w.Brightness / 100.0 - target) * k;
                    await Send(w.Light, "brightness", new JsonObject { ["value"] = Math.Clamp((int)Math.Round(now * 100), 1, 100) });
                }
            }, ct);
        }

        public async Task RestoreAsync(double seconds, CancellationToken ct)
        {
            var on = _was?.Where(w => w.On).ToList() ?? [];
            foreach (var w in on)
            {
                await Send(w.Light, "turn", new JsonObject { ["value"] = 1 });
            }
            await Fade.StepAsync(0, 1, seconds, async k =>
            {
                foreach (var w in on)
                {
                    var from = Math.Max(0.01, Fade.Target(w.Brightness / 100.0, _level));
                    await Send(w.Light, "brightness", new JsonObject { ["value"] = Math.Clamp((int)Math.Round((from + (w.Brightness / 100.0 - from) * k) * 100), 1, 100) });
                }
            }, ct);
            _was = null;
        }
    }
}
