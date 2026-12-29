using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>One browser or Home Screen app that asked for notifications.</summary>
public sealed record PushDevice(string DeviceId, string AccountId, string Endpoint, string P256dh, string Auth, DateTime Added);

/// <summary>What a notification shows, and where tapping it goes.</summary>
public sealed record PushMessage(string Title, string Body, string Url, string Tag);

/// <summary>
/// Notifications to phones, tablets and computers while Lightcone is closed, over standard Web Push
/// (RFC 8030, 8291 and 8292): straight from this server to Apple's, Google's, Mozilla's or Microsoft's
/// push service, end-to-end encrypted, with no account or extra app.
/// </summary>
public sealed class WebPush
{
    private sealed record Keys(string Public, string Private);

    private readonly HttpClient _http;
    private readonly string _file;
    private readonly object _gate = new();
    private readonly byte[] _public;
    private readonly ECParameters _signing;
    private List<PushDevice> _devices;

    public WebPush(HttpClient http, string dataDir)
    {
        _http = http;
        _file = Path.Combine(dataDir, "push-devices.json");
        _devices = Load<List<PushDevice>>(_file) ?? [];
        var keyFile = Path.Combine(dataDir, "push-keys.json");
        var keys = Load<Keys>(keyFile);
        if (keys == null)
        {
            using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var p = ec.ExportParameters(true);
            keys = new Keys(Url64(Point(p.Q)), Url64(p.D!));
            Json.Save(keyFile, keys);
            Json.Private(keyFile);
        }
        _public = From64(keys.Public);
        _signing = Parameters(_public, From64(keys.Private));
    }

    /// <summary>The server's public key, which browsers ask for when subscribing.</summary>
    public string PublicKey => Url64(_public);

    public bool Has(string deviceId, string accountId)
    {
        lock (_gate)
        {
            return _devices.Any(d => d.DeviceId == deviceId && d.AccountId == accountId);
        }
    }

    /// <summary>Only real push services: the server must not be talked into calling other addresses.</summary>
    public static bool IsPushService(string? endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && u.UserInfo.Length == 0 &&
        (u.Host == "fcm.googleapis.com" || u.Host.EndsWith(".push.apple.com", StringComparison.Ordinal) ||
         u.Host.EndsWith(".push.services.mozilla.com", StringComparison.Ordinal) || u.Host.EndsWith(".notify.windows.com", StringComparison.Ordinal));

    public bool Add(string deviceId, string accountId, string? endpoint, string? p256dh, string? auth)
    {
        try
        {
            if (!IsPushService(endpoint) || From64(p256dh ?? "") is not { Length: 65 } key || key[0] != 4 || From64(auth ?? "").Length != 16)
            {
                return false;
            }
            using var check = ECDiffieHellman.Create(Parameters(key, null));  // throws when it isn't a point on the curve
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            return false;
        }
        lock (_gate)
        {
            _devices = _devices.Where(d => d.DeviceId != deviceId && d.Endpoint != endpoint)
                .Append(new PushDevice(deviceId, accountId, endpoint!, p256dh!, auth!, DateTime.UtcNow)).ToList();
            Save();
        }
        return true;
    }

    public void Remove(string deviceId) => RemoveWhere(d => d.DeviceId == deviceId);

    private void RemoveWhere(Predicate<PushDevice> match)
    {
        lock (_gate)
        {
            if (_devices.RemoveAll(match) > 0)
            {
                Save();
            }
        }
    }

    /// <summary>
    /// Sends to every device of these accounts; returns how many push services took it. Devices that
    /// were unpaired or signed out, and subscriptions the browser dropped, are forgotten.
    /// </summary>
    public async Task<int> SendAsync(IReadOnlyCollection<string> accountIds, PushMessage message, Func<string, bool> stillSignedIn, string? onlyDevice = null)
    {
        RemoveWhere(d => !stillSignedIn(d.DeviceId));
        List<PushDevice> to;
        lock (_gate)
        {
            to = _devices.Where(d => accountIds.Contains(d.AccountId) && (onlyDevice == null || d.DeviceId == onlyDevice)).ToList();
        }
        var body = JsonSerializer.SerializeToUtf8Bytes(message, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var sent = await Task.WhenAll(to.Select(d => SendOneAsync(d, body)));
        return sent.Count(ok => ok);
    }

    private async Task<bool> SendOneAsync(PushDevice d, byte[] body)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, d.Endpoint) { Content = new ByteArrayContent(Encrypt(body, From64(d.P256dh), From64(d.Auth))) };
            req.Content.Headers.ContentType = new("application/octet-stream");
            req.Content.Headers.ContentEncoding.Add("aes128gcm");
            req.Headers.TryAddWithoutValidation("TTL", "259200");
            req.Headers.TryAddWithoutValidation("Urgency", "high");
            req.Headers.TryAddWithoutValidation("Authorization", $"vapid t={Token(new Uri(d.Endpoint), DateTimeOffset.UtcNow)}, k={PublicKey}");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var res = await _http.SendAsync(req, cts.Token);
            if (res.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                RemoveWhere(x => x.Endpoint == d.Endpoint);
                return false;
            }
            if (!res.IsSuccessStatusCode)
            {
                AppLog.Warn($"push: {new Uri(d.Endpoint).Host} answered {(int)res.StatusCode}");
            }
            return res.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or CryptographicException or FormatException)
        {
            AppLog.Warn($"push: not sent: {e.GetType().Name}");
            return false;
        }
    }

    /// <summary>The signed token that proves to the push service which server is sending (RFC 8292).</summary>
    internal string Token(Uri endpoint, DateTimeOffset now)
    {
        var head = Url64("""{"typ":"JWT","alg":"ES256"}"""u8);
        var claims = Url64(JsonSerializer.SerializeToUtf8Bytes(new
        {
            aud = endpoint.GetLeftPart(UriPartial.Authority),
            exp = now.AddHours(12).ToUnixTimeSeconds(),
            sub = "https://github.com/TheRoben-Dev/Lightcone",
        }));
        using var ec = ECDsa.Create(_signing);
        return $"{head}.{claims}.{Url64(ec.SignData(Encoding.ASCII.GetBytes($"{head}.{claims}"), HashAlgorithmName.SHA256))}";
    }

    internal static byte[] Encrypt(byte[] plain, byte[] theirPublic, byte[] auth)
    {
        using var mine = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return Encrypt(plain, theirPublic, auth, mine, RandomNumberGenerator.GetBytes(16));
    }

    /// <summary>One aes128gcm record, encrypted for the browser's key (RFC 8291).</summary>
    internal static byte[] Encrypt(byte[] plain, byte[] theirPublic, byte[] auth, ECDiffieHellman mine, byte[] salt)
    {
        var myPublic = Point(mine.ExportParameters(false).Q);
        using var theirs = ECDiffieHellman.Create(Parameters(theirPublic, null));
        var shared = mine.DeriveRawSecretAgreement(theirs.PublicKey);
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, auth, [.. "WebPush: info\0"u8, .. theirPublic, .. myPublic]);
        var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, salt, "Content-Encoding: nonce\0"u8.ToArray());

        const int recordSize = 4096;
        var data = new byte[plain.Length + 1];
        plain.CopyTo(data, 0);
        data[^1] = 2;  // the last (only) record
        if (data.Length + 16 > recordSize)
        {
            throw new CryptographicException("The notification is too long.");
        }
        var result = new byte[16 + 4 + 1 + 65 + data.Length + 16];
        salt.CopyTo(result, 0);
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(16), recordSize);
        result[20] = 65;
        myPublic.CopyTo(result, 21);
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, data, result.AsSpan(86, data.Length), result.AsSpan(86 + data.Length, 16));
        return result;
    }

    internal static byte[] Point(ECPoint q) => [4, .. q.X!, .. q.Y!];

    internal static ECParameters Parameters(byte[] point, byte[]? d) => new()
    {
        Curve = ECCurve.NamedCurves.nistP256,
        Q = new ECPoint { X = point[1..33], Y = point[33..65] },
        D = d,
    };

    internal static string Url64(ReadOnlySpan<byte> b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static byte[] From64(string s)
    {
        s = s.TrimEnd('=').Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight((s.Length + 3) / 4 * 4, '='));
    }

    private void Save()
    {
        Json.Save(_file, _devices);
        Json.Private(_file);
    }

    private static T? Load<T>(string file) where T : class
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file), Json.Options) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
