using System.Security.Cryptography;
using System.Text;

namespace Lightcone.Web;

public sealed record PairedDevice(string Id, string Name, string TokenHash, DateTime Paired, DateTime LastSeen);

/// <summary>
/// Which devices may use this server. A device pairs once with a short code (shown in the server's
/// log, by `lightcone-web pair`, or on an already paired device) and then holds a long random token
/// in an HttpOnly cookie. Only a hash of the token is kept on the server.
/// </summary>
public sealed class Pairing
{
    public const string Cookie = "lc_device";
    private static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(15);

    private readonly string _file;
    private readonly object _gate = new();
    private List<PairedDevice> _devices;
    private (string Code, DateTime Expires)? _code;
    private int _failures;
    private DateTime _lockedUntil;

    public Pairing(string file)
    {
        _file = file;
        _devices = Load(file);
    }

    public IReadOnlyList<PairedDevice> Devices
    {
        get
        {
            lock (_gate)
            {
                return _devices.ToList();
            }
        }
    }

    public bool AnyPaired => Devices.Count > 0;

    /// <summary>
    /// A fresh 6-digit code. With no paired device yet the code doesn't expire, so the first device
    /// can be set up whenever the person gets to it.
    /// </summary>
    public string NewCode()
    {
        lock (_gate)
        {
            var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("000000");
            _code = (code, _devices.Count == 0 ? DateTime.MaxValue : DateTime.UtcNow + CodeLife);
            return code;
        }
    }

    public string? CurrentCode
    {
        get
        {
            lock (_gate)
            {
                return _code is { } c && c.Expires > DateTime.UtcNow ? c.Code : null;
            }
        }
    }

    public enum PairResult { Ok, Wrong, Locked }

    /// <summary>Trades a valid code for a device token (returned once; only its hash is stored).</summary>
    public PairResult TryPair(string code, string deviceName, out string token, out PairedDevice? device)
    {
        token = "";
        device = null;
        lock (_gate)
        {
            if (DateTime.UtcNow < _lockedUntil)
            {
                return PairResult.Locked;
            }
            if (_code is not { } c || c.Expires < DateTime.UtcNow ||
                !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(c.Code), Encoding.ASCII.GetBytes(code.Trim())))
            {
                // Five wrong codes lock pairing for a minute: a 6-digit code can't be guessed.
                if (++_failures >= 5)
                {
                    _failures = 0;
                    _lockedUntil = DateTime.UtcNow.AddMinutes(1);
                }
                return PairResult.Wrong;
            }
            _failures = 0;
            _code = null;
            token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var name = string.IsNullOrWhiteSpace(deviceName) ? "Device" : deviceName.Trim()[..Math.Min(deviceName.Trim().Length, 60)];
            device = new PairedDevice(Guid.NewGuid().ToString("N")[..12], name, Hash(token), DateTime.UtcNow, DateTime.UtcNow);
            _devices.Add(device);
            Save();
            return PairResult.Ok;
        }
    }

    /// <summary>The device a token belongs to, or null.</summary>
    public PairedDevice? Check(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }
        var hash = Hash(token);
        lock (_gate)
        {
            var i = _devices.FindIndex(d => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(d.TokenHash), Encoding.ASCII.GetBytes(hash)));
            if (i < 0)
            {
                return null;
            }
            var d = _devices[i];
            if (DateTime.UtcNow - d.LastSeen > TimeSpan.FromHours(1))
            {
                d = d with { LastSeen = DateTime.UtcNow };
                _devices[i] = d;
                Save();
            }
            return d;
        }
    }

    public bool Rename(string id, string name)
    {
        lock (_gate)
        {
            var i = _devices.FindIndex(d => d.Id == id);
            if (i < 0 || string.IsNullOrWhiteSpace(name))
            {
                return false;
            }
            _devices[i] = _devices[i] with { Name = name.Trim()[..Math.Min(name.Trim().Length, 60)] };
            Save();
            return true;
        }
    }

    public bool Revoke(string id)
    {
        lock (_gate)
        {
            var removed = _devices.RemoveAll(d => d.Id == id) > 0;
            if (removed)
            {
                Save();
            }
            return removed;
        }
    }

    /// <summary>
    /// The admin key: a random secret in a file only the server's user can read. The
    /// `lightcone-web pair` command sends it to get a code without a paired device. (Loopback alone
    /// isn't proof: `tailscale serve` and reverse proxies also connect from 127.0.0.1.)
    /// </summary>
    public static string AdminKey(string file)
    {
        if (File.Exists(file) && File.ReadAllText(file).Trim() is { Length: >= 32 } k)
        {
            return k;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        File.WriteAllText(file, key);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        return key;
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private void Save() => Json.Save(_file, _devices);

    private static List<PairedDevice> Load(string file)
    {
        try
        {
            return File.Exists(file) ? System.Text.Json.JsonSerializer.Deserialize<List<PairedDevice>>(File.ReadAllText(file), Json.Options) ?? [] : [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }
}
