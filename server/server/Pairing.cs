using System.Security.Cryptography;
using System.Text;

namespace Lightcone.Web;

/// <param name="AccountId">The account signed in on the device (null: paired, nobody picked yet).</param>
/// <param name="Kind">"web" (browser or Home Screen app) or "app" (the native Lightcone app).</param>
/// <param name="JellyfinTokenHash">For the native app: hash of the Jellyfin token it was given (the /jellyfin proxy accepts only those).</param>
/// <param name="Known">Everyone who has signed in on this device. Only they are offered when switching: nobody is shown other people's accounts.</param>
/// <param name="Ready">For the native app, paired with someone's code: that account opens without its password, once.</param>
public sealed record PairedDevice(string Id, string Name, string TokenHash, DateTime Paired, DateTime LastSeen, string? AccountId = null, string Kind = "web", string? JellyfinTokenHash = null,
    List<string>? Known = null, string? Ready = null)
{
    public IReadOnlyList<string> People => Known ?? (AccountId == null ? [] : [AccountId]);
    internal PairedDevice Knows(string? account) => account == null || People.Contains(account) ? this with { Known = People.ToList() } : this with { Known = [.. People, account] };
}

/// <summary>
/// Which devices may use this server. A device pairs once with a short code (shown in the server's
/// log, by `lightcone-server pair`, or on an already paired device) and then holds a long random token
/// in an HttpOnly cookie. Only a hash of the token is kept on the server.
/// </summary>
public sealed class Pairing
{
    public const string Cookie = "lc_device";
    private static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(15);

    private readonly string _file;
    private readonly object _gate = new();
    private List<PairedDevice> _devices;
    private List<(string Code, DateTime Expires, string? AccountId)> _codes = [];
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
    /// can be set up whenever the person gets to it. A code someone made signs the new device in as them.
    /// </summary>
    public string NewCode(string? accountId = null)
    {
        lock (_gate)
        {
            var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("000000");
            _codes = _codes.Where(c => c.AccountId != accountId && c.Expires > DateTime.UtcNow && c.Code != code).ToList();
            _codes.Add((code, _devices.Count == 0 ? DateTime.MaxValue : DateTime.UtcNow + CodeLife, accountId));
            return code;
        }
    }

    /// <summary>The setup code, while it is good.</summary>
    public string? CurrentCode
    {
        get
        {
            lock (_gate)
            {
                return _codes.FirstOrDefault(c => c.AccountId == null && c.Expires > DateTime.UtcNow).Code;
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
            var given = Encoding.ASCII.GetBytes(code.Trim());
            if (_codes.FirstOrDefault(x => x.Expires > DateTime.UtcNow && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(x.Code), given)) is not { Code: not null } c)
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
            _codes.Remove(c);
            token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var name = string.IsNullOrWhiteSpace(deviceName) ? "Device" : deviceName.Trim()[..Math.Min(deviceName.Trim().Length, 60)];
            device = new PairedDevice(Guid.NewGuid().ToString("N")[..12], name, Hash(token), DateTime.UtcNow, DateTime.UtcNow, c.AccountId, Known: c.AccountId == null ? [] : [c.AccountId]);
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

    /// <summary>A device token for someone who signed in with user name and password (no code needed).</summary>
    public string Issue(string deviceName, string accountId, string kind, out PairedDevice device)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var name = string.IsNullOrWhiteSpace(deviceName) ? "Device" : deviceName.Trim()[..Math.Min(deviceName.Trim().Length, 60)];
        device = new PairedDevice(Guid.NewGuid().ToString("N")[..12], name, Hash(token), DateTime.UtcNow, DateTime.UtcNow, accountId, kind, Known: [accountId]);
        lock (_gate)
        {
            _devices.Add(device);
            Save();
        }
        return token;
    }

    /// <summary>Who uses a device now (Who's watching?), and for the native app the Jellyfin token it holds.</summary>
    public PairedDevice? SetAccount(string id, string? accountId, string? jellyfinToken = null, string? kind = null, string? ready = null)
    {
        lock (_gate)
        {
            var i = _devices.FindIndex(d => d.Id == id);
            if (i < 0)
            {
                return null;
            }
            _devices[i] = _devices[i].Knows(accountId) with
            {
                AccountId = accountId,
                Ready = ready,
                Kind = kind ?? _devices[i].Kind,
                JellyfinTokenHash = jellyfinToken == null ? _devices[i].JellyfinTokenHash : Hash(jellyfinToken),
            };
            Save();
            return _devices[i];
        }
    }

    /// <summary>The native-app device that holds this Jellyfin token, or null.</summary>
    public PairedDevice? ByJellyfinToken(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }
        var hash = Hash(token);
        lock (_gate)
        {
            return _devices.FirstOrDefault(d => d.JellyfinTokenHash != null &&
                CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(d.JellyfinTokenHash), Encoding.ASCII.GetBytes(hash)));
        }
    }

    /// <summary>Takes someone off the list of a device they signed out of.</summary>
    public void Forget(string id, string accountId)
    {
        lock (_gate)
        {
            var i = _devices.FindIndex(d => d.Id == id);
            if (i >= 0 && _devices[i].AccountId != accountId)
            {
                _devices[i] = _devices[i] with { Known = _devices[i].People.Where(a => a != accountId).ToList() };
                Save();
            }
        }
    }

    /// <summary>Signs an account out everywhere (deleted, or its password was reset).</summary>
    public void ForgetAccount(string accountId)
    {
        lock (_gate)
        {
            for (var i = 0; i < _devices.Count; i++)
            {
                if (_devices[i].People.Contains(accountId) && _devices[i].AccountId != accountId)
                {
                    _devices[i] = _devices[i] with { Known = _devices[i].People.Where(a => a != accountId).ToList() };
                }
                if (_devices[i].AccountId == accountId)
                {
                    _devices[i] = _devices[i] with { AccountId = null, JellyfinTokenHash = null, Ready = null, Known = _devices[i].People.Where(a => a != accountId).ToList() };
                }
            }
            _codes.RemoveAll(c => c.AccountId == accountId);
            Save();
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
    /// `lightcone-server pair` command sends it to get a code without a paired device. (Loopback alone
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

    private void Save()
    {
        Json.Save(_file, _devices);
        Json.Private(_file);
    }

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
