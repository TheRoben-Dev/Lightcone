using System.Security.Cryptography;
using System.Text;

namespace Lightcone.Web;

/// <param name="Prefix">The first characters of the token, shown so people can tell their keys apart.</param>
public sealed record MonitorToken(string Id, string Name, string TokenHash, string Prefix, DateTime Created, string CreatedBy, DateTime? LastUsed = null, string? LastAddress = null);

/// <summary>
/// Read-only API keys for dashboards and homelab tools (Nightgrid, Homepage, scripts). A key only
/// opens the GET /api/stats endpoints: it can't pair, sign in, play, change settings or reach
/// Jellyfin. The owner or an admin makes and revokes them in Settings › Server. Only a hash is kept.
/// </summary>
public sealed class MonitorTokens
{
    public const string TokenPrefix = "lcm_";

    private readonly string _file;
    private readonly object _gate = new();
    private List<MonitorToken> _tokens;

    public MonitorTokens(string file)
    {
        _file = file;
        _tokens = Load(file);
    }

    public IReadOnlyList<MonitorToken> All
    {
        get
        {
            lock (_gate)
            {
                return _tokens.ToList();
            }
        }
    }

    /// <summary>Makes a key; the token is returned once and never stored.</summary>
    public string Create(string name, string createdBy, out MonitorToken token)
    {
        var secret = TokenPrefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var clean = string.IsNullOrWhiteSpace(name) ? "Monitor" : name.Trim()[..Math.Min(name.Trim().Length, 60)];
        token = new MonitorToken(Guid.NewGuid().ToString("N")[..12], clean, Hash(secret), secret[..(TokenPrefix.Length + 6)], DateTime.UtcNow, createdBy);
        lock (_gate)
        {
            _tokens.Add(token);
            Save();
        }
        return secret;
    }

    /// <summary>The key a token belongs to, or null. Notes when and from where it was last used.</summary>
    public MonitorToken? Check(string? secret, string? address = null)
    {
        if (secret is null || !secret.StartsWith(TokenPrefix, StringComparison.Ordinal))
        {
            return null;
        }
        var hash = Encoding.ASCII.GetBytes(Hash(secret));
        lock (_gate)
        {
            var i = _tokens.FindIndex(t => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(t.TokenHash), hash));
            if (i < 0)
            {
                return null;
            }
            var t = _tokens[i];
            // Dashboards poll every few seconds: write the file at most every five minutes.
            if (t.LastUsed is not { } last || DateTime.UtcNow - last > TimeSpan.FromMinutes(5) || t.LastAddress != address)
            {
                t = t with { LastUsed = DateTime.UtcNow, LastAddress = address };
                _tokens[i] = t;
                Save();
            }
            return t;
        }
    }

    public bool Revoke(string id)
    {
        lock (_gate)
        {
            var removed = _tokens.RemoveAll(t => t.Id == id) > 0;
            if (removed)
            {
                Save();
            }
            return removed;
        }
    }

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private void Save()
    {
        Json.Save(_file, _tokens);
        Json.Private(_file);
    }

    private static List<MonitorToken> Load(string file)
    {
        try
        {
            return File.Exists(file) ? System.Text.Json.JsonSerializer.Deserialize<List<MonitorToken>>(File.ReadAllText(file), Json.Options) ?? [] : [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }
}
