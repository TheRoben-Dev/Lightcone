using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Lightcone.Host.Lights;

/// <summary>A service found with mDNS: its instance name, IPv4 address and port.</summary>
public sealed record MdnsService(string Instance, string Address, int Port)
{
    private static readonly IReadOnlyDictionary<string, string> NoText = new Dictionary<string, string>();

    /// <summary>The service's TXT record (key=value pairs), empty when it sent none.</summary>
    public IReadOnlyDictionary<string, string> Text { get; init; } = NoText;
}

/// <summary>
/// Just enough multicast DNS to find smart-home bridges on the local network (Hue _hue._tcp,
/// Nanoleaf _nanoleafapi._tcp, Dirigera _ihsp._tcp, Home Assistant _home-assistant._tcp): one PTR
/// question, then the SRV and A records in the answers. No dependency, no system daemon needed,
/// so it works the same on SteamOS, Windows and macOS.
/// </summary>
public static class Mdns
{
    private static readonly IPEndPoint Group = new(IPAddress.Parse("224.0.0.251"), 5353);

    public static async Task<IReadOnlyList<MdnsService>> BrowseAsync(string service, TimeSpan wait, CancellationToken ct)
    {
        var found = new Dictionary<string, MdnsService>();
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
            var query = Query(service);
            await udp.SendAsync(query, query.Length, Group);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(wait);
            var resent = false;
            while (!cts.IsCancellationRequested)
            {
                UdpReceiveResult r;
                try
                {
                    r = await udp.ReceiveAsync(cts.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                foreach (var s in Parse(r.Buffer, service, r.RemoteEndPoint.Address))
                {
                    found[s.Instance] = s;
                }
                if (!resent)
                {
                    resent = true;
                    await udp.SendAsync(query, query.Length, Group);  // slow responders
                }
            }
        }
        catch (SocketException e)
        {
            AppLog.Info($"mdns {service}: {e.Message}");
        }
        return found.Values.ToList();
    }

    /// <summary>One PTR question for <paramref name="service"/> (e.g. "_hue._tcp.local"), asking for a unicast reply.</summary>
    internal static byte[] Query(string service)
    {
        var b = new List<byte>(64) { 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0 };  // id 0, flags 0, 1 question
        WriteName(b, service);
        b.AddRange([0, 12, 0x80, 1]);  // type PTR, class IN with the unicast-response bit
        return b.ToArray();
    }

    private static void WriteName(List<byte> b, string name)
    {
        foreach (var label in name.TrimEnd('.').Split('.'))
        {
            var bytes = Encoding.UTF8.GetBytes(label);
            b.Add((byte)bytes.Length);
            b.AddRange(bytes);
        }
        b.Add(0);
    }

    /// <summary>Instances of <paramref name="service"/> in one mDNS packet (address from its A record, else the sender's).</summary>
    public static IEnumerable<MdnsService> Parse(byte[] p, string service, IPAddress from)
    {
        var instances = new List<string>();
        var srv = new Dictionary<string, (string Host, int Port)>(StringComparer.OrdinalIgnoreCase);
        var a = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var txt = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (p.Length < 12)
            {
                yield break;
            }
            var qd = BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(4));
            var rr = BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(6)) + BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(8)) + BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(10));
            var o = 12;
            for (var i = 0; i < qd; i++)
            {
                ReadName(p, ref o);
                o += 4;
            }
            for (var i = 0; i < rr && o + 10 <= p.Length; i++)
            {
                var name = ReadName(p, ref o);
                var type = BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(o));
                var len = BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(o + 8));
                var data = o + 10;
                o = data + len;
                if (o > p.Length)
                {
                    break;
                }
                switch (type)
                {
                    case 12 when name.Equals(service.TrimEnd('.'), StringComparison.OrdinalIgnoreCase):
                        var d = data;
                        instances.Add(ReadName(p, ref d));
                        break;
                    case 33:
                        var s = data + 6;
                        srv[name] = (ReadName(p, ref s), BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(data + 4)));
                        break;
                    case 16:
                        var pairs = txt[name] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        for (var t = data; t < o && t + 1 + p[t] <= o; t += 1 + p[t])
                        {
                            var kv = Encoding.UTF8.GetString(p, t + 1, p[t]).Split('=', 2);
                            if (kv[0].Length > 0)
                            {
                                pairs[kv[0]] = kv.Length > 1 ? kv[1] : "";
                            }
                        }
                        break;
                    case 1 when len == 4:
                        a[name] = new IPAddress(p.AsSpan(data, 4)).ToString();
                        break;
                }
            }
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            // A truncated or odd packet: use what was read.
        }
        // Some devices send only SRV + A (no PTR) when asked again; count those too.
        foreach (var name in srv.Keys.Where(k => k.EndsWith("." + service.TrimEnd('.'), StringComparison.OrdinalIgnoreCase)))
        {
            if (!instances.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                instances.Add(name);
            }
        }
        foreach (var inst in instances)
        {
            var port = srv.TryGetValue(inst, out var sv) ? sv.Port : 0;
            var addr = sv.Host != null && a.TryGetValue(sv.Host, out var ip) ? ip : from.ToString();
            var label = inst.EndsWith("." + service.TrimEnd('.'), StringComparison.OrdinalIgnoreCase) ? inst[..^(service.TrimEnd('.').Length + 1)] : inst;
            var service1 = new MdnsService(label, addr, port);
            yield return txt.TryGetValue(inst, out var text) ? service1 with { Text = text } : service1;
        }
    }

    private static string ReadName(byte[] p, ref int o)
    {
        var parts = new List<string>();
        var jumped = false;
        var end = o;
        var hops = 0;
        while (true)
        {
            var len = p[o];
            if (len == 0)
            {
                o++;
                break;
            }
            if ((len & 0xC0) == 0xC0)
            {
                var ptr = ((len & 0x3F) << 8) | p[o + 1];
                if (!jumped)
                {
                    end = o + 2;
                }
                jumped = true;
                o = ptr;
                if (++hops > 20)
                {
                    break;
                }
                continue;
            }
            parts.Add(Encoding.UTF8.GetString(p, o + 1, len));
            o += len + 1;
        }
        if (jumped)
        {
            o = end;
        }
        return string.Join('.', parts);
    }
}

/// <summary>UDP helpers for the LAN protocols (LIFX, WiZ, Govee): broadcast or send, then collect replies for a while.</summary>
public static class Udp
{
    /// <summary>Sends <paramref name="payload"/> to <paramref name="to"/> and returns every reply that arrives within <paramref name="wait"/>.</summary>
    public static async Task<List<UdpReceiveResult>> AskAsync(byte[] payload, IPEndPoint to, TimeSpan wait, CancellationToken ct, int localPort = 0, int expect = int.MaxValue)
    {
        var replies = new List<UdpReceiveResult>();
        using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, localPort));
        await udp.SendAsync(payload, payload.Length, to);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(wait);
        while (replies.Count < expect)
        {
            try
            {
                replies.Add(await udp.ReceiveAsync(cts.Token));
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
        return replies;
    }

    /// <summary>Fire and forget.</summary>
    public static async Task SendAsync(byte[] payload, IPEndPoint to)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        await udp.SendAsync(payload, payload.Length, to);
    }
}
