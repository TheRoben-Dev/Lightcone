using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace Lightcone.Host.Lights;

/// <summary>
/// LIFX bulbs over their LAN protocol (UDP 56700): found with a broadcast, no pairing or
/// account. Colour and brightness are read first, then faded with the bulb's own transition.
/// </summary>
public sealed class LifxProvider : ILightProvider
{
    public const string ProviderId = "lifx";
    public const int Port = 56700;
    public string Id => ProviderId;
    public string Name => "LIFX";
    public string Summary => "LIFX bulbs and strips on your network. Found automatically, no pairing.";
    public PairKind Pairing => PairKind.None;
    public string PairHint => "Make sure the bulbs are on and on the same network.";

    /// <summary>Where discovery broadcasts go (tests use a local fake).</summary>
    public IPEndPoint Broadcast { get; init; } = new(IPAddress.Broadcast, Port);

    private static readonly uint Source = (uint)Random.Shared.Next(2, int.MaxValue);

    internal const ushort GetService = 2, StateService = 3, Get = 101, SetColor = 102, LightState = 107, SetLightPower = 117;

    /// <summary>A LIFX message: 36-byte header plus payload; <paramref name="target"/> null = every bulb (tagged).</summary>
    internal static byte[] Packet(ushort type, byte[]? target, ReadOnlySpan<byte> payload, bool resRequired = false)
    {
        var p = new byte[36 + payload.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(p, (ushort)p.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(2), (ushort)(1024 | (1 << 12) | (target == null ? 1 << 13 : 0)));
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4), Source);
        target?.AsSpan(0, Math.Min(8, target.Length)).CopyTo(p.AsSpan(8));
        p[22] = (byte)(resRequired ? 1 : 0);
        p[23] = (byte)Random.Shared.Next(256);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(32), type);
        payload.CopyTo(p.AsSpan(36));
        return p;
    }

    internal static ushort TypeOf(byte[] p) => p.Length >= 36 ? BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(32)) : (ushort)0;

    internal static string MacOf(byte[] p) => Convert.ToHexString(p, 8, 6).ToLowerInvariant();

    internal sealed record Bulb(string Mac, string Ip, string Label, ushort Hue, ushort Sat, ushort Bri, ushort Kelvin, bool On);

    internal static Bulb? ParseState(byte[] p, string ip)
    {
        if (TypeOf(p) != LightState || p.Length < 36 + 52)
        {
            return null;
        }
        var d = p.AsSpan(36);
        var label = Encoding.UTF8.GetString(d.Slice(12, 32)).TrimEnd('\0');
        return new Bulb(MacOf(p), ip, label, BinaryPrimitives.ReadUInt16LittleEndian(d), BinaryPrimitives.ReadUInt16LittleEndian(d[2..]),
            BinaryPrimitives.ReadUInt16LittleEndian(d[4..]), BinaryPrimitives.ReadUInt16LittleEndian(d[6..]), BinaryPrimitives.ReadUInt16LittleEndian(d[10..]) > 0);
    }

    /// <summary>Every bulb that answers a broadcast, with its state.</summary>
    internal async Task<List<Bulb>> ScanAsync(CancellationToken ct)
    {
        var replies = await Udp.AskAsync(Packet(Get, null, [], resRequired: true), Broadcast, TimeSpan.FromSeconds(1.5), ct);
        return replies.Select(r => ParseState(r.Buffer, r.RemoteEndPoint.Address.ToString())).OfType<Bulb>().DistinctBy(b => b.Mac).ToList();
    }

    public async Task<IReadOnlyList<FoundDevice>> DiscoverAsync(CancellationToken ct)
    {
        var bulbs = await ScanAsync(ct);
        return bulbs.Count == 0 ? [] : [new FoundDevice(Id, "lan", bulbs.Count == 1 ? "1 LIFX light" : $"{bulbs.Count} LIFX lights")];
    }

    public Task<LightLink> PairAsync(FoundDevice device, CancellationToken ct) =>
        Task.FromResult(new LightLink { Provider = Id, Address = "lan", Name = "LIFX" });

    public async Task<IReadOnlyList<LightTarget>> TargetsAsync(LightLink link, CancellationToken ct) =>
        (await ScanAsync(ct)).Select(b => new LightTarget(b.Mac, b.Label is { Length: > 0 } l ? l : b.Mac, "Light")).OrderBy(t => t.Name).ToList();

    public ILightSession Open(LightLink link) => new Session(this, link);

    internal static byte[] ColorPayload(ushort hue, ushort sat, ushort bri, ushort kelvin, uint ms)
    {
        var d = new byte[13];
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(1), hue);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(3), sat);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(5), bri);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(7), kelvin);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(9), ms);
        return d;
    }

    internal static byte[] PowerPayload(bool on, uint ms)
    {
        var d = new byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(d, (ushort)(on ? 65535 : 0));
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(2), ms);
        return d;
    }

    private static byte[] Target(string mac) => [.. Convert.FromHexString(mac), 0, 0];

    private sealed class Session(LifxProvider lifx, LightLink link) : ILightSession
    {
        private List<Bulb>? _was;

        public async Task DimAsync(double level, double seconds, CancellationToken ct)
        {
            _was ??= (await lifx.ScanAsync(ct)).Where(b => link.Targets.Contains(b.Mac)).ToList();
            var ms = (uint)(seconds * 1000);
            foreach (var b in _was.Where(b => b.On))
            {
                var to = Fade.Target(b.Bri / 65535.0, level);
                var ep = new IPEndPoint(IPAddress.Parse(b.Ip), Port);
                await Udp.SendAsync(to <= 0.001
                    ? Packet(SetLightPower, Target(b.Mac), PowerPayload(false, ms))
                    : Packet(SetColor, Target(b.Mac), ColorPayload(b.Hue, b.Sat, (ushort)Math.Round(to * 65535), b.Kelvin, ms)), ep);
            }
            AppLog.Info($"lifx: dimmed {_was.Count(b => b.On)} lights");
        }

        public async Task RestoreAsync(double seconds, CancellationToken ct)
        {
            var ms = (uint)(seconds * 1000);
            foreach (var b in _was?.Where(b => b.On) ?? [])
            {
                var ep = new IPEndPoint(IPAddress.Parse(b.Ip), Port);
                await Udp.SendAsync(Packet(SetLightPower, Target(b.Mac), PowerPayload(true, ms)), ep);
                await Udp.SendAsync(Packet(SetColor, Target(b.Mac), ColorPayload(b.Hue, b.Sat, b.Bri, b.Kelvin, ms)), ep);
            }
            _was = null;
        }
    }
}
