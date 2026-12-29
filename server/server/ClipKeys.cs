using System.Security.Cryptography;
using System.Text;

namespace Lightcone.Web;

/// <param name="App">The app that connected ("Savefile").</param>
/// <param name="Device">The computer it runs on, as the app named it.</param>
public sealed record ClipKey(string Id, string App, string Device, string AccountId, string TokenHash, DateTime Created, DateTime? LastUsed = null);

/// <summary>
/// Keys for apps that send game clips (Savefile). A person makes a one-time code in Settings › Game
/// clips and types it into the app, which trades it for a key tied to that person's account. A key can
/// send clips and manage the ones it sent: it can't browse, play, or change anything else. Only a hash
/// is kept.
/// </summary>
public sealed class ClipKeys
{
    public const string TokenPrefix = "lcc_";
    private static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(15);

    private readonly string _file;
    private readonly object _gate = new();
    private readonly List<(string Code, string AccountId, DateTime Expires)> _codes = [];
    private List<ClipKey> _keys;
    private int _failures;
    private DateTime _lockedUntil;

    public ClipKeys(string file)
    {
        _file = file;
        _keys = Load(file);
    }

    public IReadOnlyList<ClipKey> All
    {
        get
        {
            lock (_gate)
            {
                return _keys.ToList();
            }
        }
    }

    /// <summary>A fresh 6-digit code for this account; it replaces the account's earlier one.</summary>
    public string NewCode(string accountId)
    {
        lock (_gate)
        {
            _codes.RemoveAll(c => c.AccountId == accountId || c.Expires < DateTime.UtcNow);
            string code;
            do
            {
                code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("000000");
            }
            while (_codes.Any(c => c.Code == code));
            _codes.Add((code, accountId, DateTime.UtcNow + CodeLife));
            return code;
        }
    }

    /// <summary>Trades a code for a key (returned once). Five wrong codes lock connecting for a minute.</summary>
    public Pairing.PairResult Connect(string? code, string? app, string? device, out string secret, out ClipKey? key)
    {
        secret = "";
        key = null;
        lock (_gate)
        {
            if (DateTime.UtcNow < _lockedUntil)
            {
                return Pairing.PairResult.Locked;
            }
            var given = new string((code ?? "").Where(char.IsAsciiDigit).ToArray());
            var i = _codes.FindIndex(c => c.Expires > DateTime.UtcNow &&
                CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(c.Code), Encoding.ASCII.GetBytes(given)));
            if (i < 0)
            {
                if (++_failures >= 5)
                {
                    _failures = 0;
                    _lockedUntil = DateTime.UtcNow.AddMinutes(1);
                }
                return Pairing.PairResult.Wrong;
            }
            _failures = 0;
            var account = _codes[i].AccountId;
            _codes.RemoveAt(i);
            secret = TokenPrefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            key = new ClipKey(Guid.NewGuid().ToString("N")[..12], Short(app, "Savefile"), Short(device, "Computer"), account, MonitorTokens.Hash(secret), DateTime.UtcNow);
            _keys.Add(key);
            Save();
            return Pairing.PairResult.Ok;
        }
    }

    public ClipKey? Check(string? secret)
    {
        if (secret is null || !secret.StartsWith(TokenPrefix, StringComparison.Ordinal))
        {
            return null;
        }
        var hash = Encoding.ASCII.GetBytes(MonitorTokens.Hash(secret));
        lock (_gate)
        {
            var i = _keys.FindIndex(k => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(k.TokenHash), hash));
            if (i < 0)
            {
                return null;
            }
            var k = _keys[i];
            if (k.LastUsed is not { } last || DateTime.UtcNow - last > TimeSpan.FromMinutes(5))
            {
                _keys[i] = k = k with { LastUsed = DateTime.UtcNow };
                Save();
            }
            return k;
        }
    }

    public bool Revoke(string id)
    {
        lock (_gate)
        {
            var removed = _keys.RemoveAll(k => k.Id == id) > 0;
            if (removed)
            {
                Save();
            }
            return removed;
        }
    }

    /// <summary>An account was deleted: its keys and codes go with it.</summary>
    public void ForgetAccount(string accountId)
    {
        lock (_gate)
        {
            _codes.RemoveAll(c => c.AccountId == accountId);
            if (_keys.RemoveAll(k => k.AccountId == accountId) > 0)
            {
                Save();
            }
        }
    }

    /// <summary>What a key may call: the clip endpoints for sending, and nothing that lists or plays.</summary>
    public static bool Allows(string method, string path)
    {
        if (path == "/api/clips/connection")
        {
            return method == "GET";
        }
        if (path == "/api/clips/uploads")
        {
            return method == "POST";
        }
        if (path.StartsWith("/api/clips/uploads/", StringComparison.Ordinal))
        {
            return method is "GET" or "PATCH" or "DELETE";
        }
        // /api/clips/{id}: change or remove a clip (the endpoint checks that this key sent it).
        return method is "PATCH" or "DELETE" && path.StartsWith("/api/clips/", StringComparison.Ordinal) && Clips.IsId(path["/api/clips/".Length..]);
    }

    private static string Short(string? s, string fallback) => string.IsNullOrWhiteSpace(s) ? fallback : s.Trim()[..Math.Min(s.Trim().Length, 60)];

    private void Save()
    {
        Json.Save(_file, _keys);
        Json.Private(_file);
    }

    private static List<ClipKey> Load(string file)
    {
        try
        {
            return File.Exists(file) ? System.Text.Json.JsonSerializer.Deserialize<List<ClipKey>>(File.ReadAllText(file), Json.Options) ?? [] : [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }
}
