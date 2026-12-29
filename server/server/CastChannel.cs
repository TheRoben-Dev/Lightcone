using System.Buffers.Binary;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>One message on a Google Cast connection: who it's from and for, its namespace, and the JSON in it.</summary>
internal sealed record CastMessage(string Source, string Destination, string Namespace, string Payload);

/// <summary>
/// The Google Cast wire protocol (CASTV2): TLS on port 8009, and length-prefixed protobuf messages with
/// JSON inside. The one protobuf type is small and fixed, so it's written by hand here.
/// </summary>
internal sealed class CastChannel : IDisposable
{
    public const string Connection = "urn:x-cast:com.google.cast.tp.connection";
    public const string Heartbeat = "urn:x-cast:com.google.cast.tp.heartbeat";
    public const string Receiver = "urn:x-cast:com.google.cast.receiver";
    public const string Media = "urn:x-cast:com.google.cast.media";
    private const string Me = "sender-lightcone";
    private const int MaxMessage = 1 << 20;

    private readonly TcpClient _tcp;
    private readonly SslStream _tls;
    private readonly SemaphoreSlim _write = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<int, TaskCompletionSource<JsonObject>> _waiting = [];
    private int _request;
    private DateTime _heard = DateTime.UtcNow;

    /// <summary>Every JSON message that isn't a ping, from the reading loop.</summary>
    public Action<string, string, JsonObject>? Received { get; set; }
    /// <summary>The connection ended without Dispose.</summary>
    public Action? Lost { get; set; }

    private CastChannel(TcpClient tcp, SslStream tls)
    {
        _tcp = tcp;
        _tls = tls;
    }

    public static async Task<CastChannel> OpenAsync(string address, int port, CancellationToken ct)
    {
        var tcp = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        try
        {
            await tcp.ConnectAsync(address, port, ct);
            // Cast devices sign their own certificates; the protocol has nothing for a sender to check them against.
            var tls = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = address }, ct);
            var c = new CastChannel(tcp, tls);
            await c.SendAsync(Connection, "receiver-0", new JsonObject { ["type"] = "CONNECT" });
            return c;
        }
        catch
        {
            tcp.Dispose();
            throw;
        }
    }

    /// <summary>Starts reading; set <see cref="Received"/> and <see cref="Lost"/> first.</summary>
    public void Start()
    {
        _ = Task.Run(ReadAsync);
        _ = Task.Run(PingAsync);
    }

    /// <summary>The server's address on the network the device is on (right only outside a container).</summary>
    public string? LocalAddress => (_tcp.Client.LocalEndPoint as System.Net.IPEndPoint)?.Address.MapToIPv4().ToString();

    public async Task SendAsync(string ns, string to, JsonObject body)
    {
        var frame = Encode(new CastMessage(Me, to, ns, body.ToJsonString()));
        await _write.WaitAsync(_stop.Token);
        try
        {
            await _tls.WriteAsync(frame, _stop.Token);
            await _tls.FlushAsync(_stop.Token);
        }
        finally
        {
            _write.Release();
        }
    }

    /// <summary>Sends a request and waits for the reply with the same request id.</summary>
    public async Task<JsonObject> AskAsync(string ns, string to, JsonObject body, TimeSpan wait, CancellationToken ct)
    {
        var id = Interlocked.Increment(ref _request);
        var reply = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_waiting)
        {
            _waiting[id] = reply;
        }
        try
        {
            body["requestId"] = id;
            await SendAsync(ns, to, body);
            return await reply.Task.WaitAsync(wait, ct);
        }
        finally
        {
            lock (_waiting)
            {
                _waiting.Remove(id);
            }
        }
    }

    private async Task ReadAsync()
    {
        var head = new byte[4];
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                await _tls.ReadExactlyAsync(head, _stop.Token);
                var n = BinaryPrimitives.ReadUInt32BigEndian(head);
                if (n > MaxMessage)
                {
                    throw new IOException("oversized message");
                }
                var body = new byte[n];
                await _tls.ReadExactlyAsync(body, _stop.Token);
                _heard = DateTime.UtcNow;
                if (Decode(body) is not { } m || Parse(m.Payload) is not { } json)
                {
                    continue;
                }
                if (m.Namespace == Heartbeat)
                {
                    if ((string?)json["type"] == "PING")
                    {
                        await SendAsync(Heartbeat, m.Source, new JsonObject { ["type"] = "PONG" });
                    }
                    continue;
                }
                TaskCompletionSource<JsonObject>? waiting = null;
                if (json["requestId"] is JsonValue r && r.TryGetValue<int>(out var id) && id != 0)
                {
                    lock (_waiting)
                    {
                        _waiting.TryGetValue(id, out waiting);
                    }
                }
                Received?.Invoke(m.Source, m.Namespace, json);
                waiting?.TrySetResult(json);
            }
        }
        catch (Exception e)
        {
            if (!_stop.IsCancellationRequested)
            {
                AppLog.Info($"cast: connection ended: {e.Message}");
                Dispose();
                Lost?.Invoke();
            }
        }
    }

    private async Task PingAsync()
    {
        try
        {
            while (true)
            {
                await Task.Delay(5000, _stop.Token);
                if (DateTime.UtcNow - _heard > TimeSpan.FromSeconds(20))
                {
                    _tcp.Close();  // gone quiet (unplugged, off the network): the reading loop reports it
                    return;
                }
                await SendAsync(Heartbeat, "receiver-0", new JsonObject { ["type"] = "PING" });
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    private static JsonObject? Parse(string s)
    {
        try
        {
            return JsonNode.Parse(s) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ---------------- protobuf: CastMessage ----------------
    // 1 protocol_version (0), 2 source_id, 3 destination_id, 4 namespace, 5 payload_type (0 = string), 6 payload_utf8

    internal static byte[] Encode(CastMessage m)
    {
        var b = new List<byte>(m.Payload.Length + 160) { 0, 0, 0, 0, 0x08, 0 };
        void Text(int field, string s)
        {
            var bytes = Encoding.UTF8.GetBytes(s);
            b.Add((byte)(field << 3 | 2));
            var n = (uint)bytes.Length;
            for (; n >= 0x80; n >>= 7)
            {
                b.Add((byte)(n | 0x80));
            }
            b.Add((byte)n);
            b.AddRange(bytes);
        }
        Text(2, m.Source);
        Text(3, m.Destination);
        Text(4, m.Namespace);
        b.AddRange([0x28, 0]);
        Text(6, m.Payload);
        var frame = b.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(frame, (uint)frame.Length - 4);
        return frame;
    }

    /// <summary>A message without its length prefix; null for binary payloads and broken data.</summary>
    internal static CastMessage? Decode(ReadOnlySpan<byte> p)
    {
        string source = "", dest = "", ns = "";
        string? payload = null;
        var o = 0;
        while (o < p.Length)
        {
            if (!Varint(p, ref o, out var tag))
            {
                return null;
            }
            switch (tag & 7)
            {
                case 0:
                    if (!Varint(p, ref o, out _))
                    {
                        return null;
                    }
                    break;
                case 2:
                    if (!Varint(p, ref o, out var len) || len > (ulong)(p.Length - o))
                    {
                        return null;
                    }
                    var bytes = p.Slice(o, (int)len);
                    o += (int)len;
                    switch (tag >> 3)
                    {
                        case 2: source = Encoding.UTF8.GetString(bytes); break;
                        case 3: dest = Encoding.UTF8.GetString(bytes); break;
                        case 4: ns = Encoding.UTF8.GetString(bytes); break;
                        case 6: payload = Encoding.UTF8.GetString(bytes); break;
                    }
                    break;
                default:
                    return null;
            }
        }
        return payload == null ? null : new CastMessage(source, dest, ns, payload);
    }

    private static bool Varint(ReadOnlySpan<byte> p, ref int o, out ulong v)
    {
        v = 0;
        for (var shift = 0; shift < 64 && o < p.Length; shift += 7)
        {
            var b = p[o++];
            v |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                return true;
            }
        }
        return false;
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }
        _stop.Cancel();
        _tls.Dispose();
        _tcp.Dispose();
        lock (_waiting)
        {
            foreach (var w in _waiting.Values)
            {
                w.TrySetException(new IOException("The connection closed."));
            }
        }
    }
}
