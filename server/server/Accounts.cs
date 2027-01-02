using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace Lightcone.Web;

/// <summary>What an account may do. Owner and Admin manage the server; Kids only see titles up to an age rating.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Role
{
    Owner,
    Admin,
    Member,
    Kids,
}

/// <summary>
/// A person in the household. Each account is backed by its own Jellyfin user (random password the
/// person never sees) and has its own Lightcone data: watchlist, ticket stubs, reviews, settings.
/// </summary>
public sealed record Account
{
    public required string Id { get; init; }
    public required string Username { get; init; }
    public string DisplayName { get; init; } = "";
    public Role Role { get; init; } = Role.Member;

    /// <summary>PBKDF2-SHA256: "iterations:salt:hash" (base64). Empty = made before passwords were required; the person sets one the next time they sign in.</summary>
    public string PasswordHash { get; init; } = "";

    /// <summary>A 4-digit PIN from before passwords were required. It signs in an account that has no password yet, and goes when one is set.</summary>
    public string PinHash { get; init; } = "";

    /// <summary>The password was handed out by an admin: it signs in, and then the person has to choose their own.</summary>
    public bool MustChange { get; init; }

    /// <summary>Made on the sign-up page, not by an admin.</summary>
    public bool SignedUp { get; init; }

    /// <summary>Highest age rating Kids accounts may see (Jellyfin's parental rating value, e.g. 7, 11, 15).</summary>
    public int? MaxRating { get; init; }

    /// <summary>Accent colour index for the avatar (0-7).</summary>
    public int Color { get; init; }

    public bool MayUpload { get; init; } = true;

    /// <summary>The best streaming quality this person gets (a QualityPolicy id); null for no limit.</summary>
    public string? MaxQuality { get; init; }

    /// <summary>The libraries this person sees, by Jellyfin's ids; null for all of them, also new ones.</summary>
    public IReadOnlyList<string>? Libraries { get; init; }

    public DateTime Created { get; init; } = DateTime.UtcNow;

    // Jellyfin user behind the account.
    public string JellyfinUserId { get; init; } = "";
    public string JellyfinPassword { get; init; } = "";

    [JsonIgnore]
    public bool IsAdmin => Role is Role.Owner or Role.Admin;

    [JsonIgnore]
    public string Name => DisplayName.Length > 0 ? DisplayName : Username;

    /// <summary>Nothing opens until the person has set a password of their own.</summary>
    [JsonIgnore]
    public bool NeedsPassword => PasswordHash.Length == 0 || MustChange;

    /// <summary>The PIN is all this account has to sign in with.</summary>
    [JsonIgnore]
    public bool PinOnly => PasswordHash.Length == 0 && PinHash.Length > 0;

    public Account WithPassword(string password, bool mustChange = false) =>
        this with { PasswordHash = AccountStore.HashSecret(password), MustChange = mustChange, PinHash = "" };
}

/// <summary>Accounts on this server (accounts.json in the data folder; only password hashes are kept).</summary>
public sealed class AccountStore
{
    private const int Iterations = 120_000;
    private readonly string _file;
    private readonly object _gate = new();
    private List<Account> _accounts;
    private readonly Dictionary<string, (int Count, DateTime Until)> _failures = new();

    public AccountStore(string file)
    {
        _file = file;
        _accounts = Load(file);
        // Passwords took over from PINs: only accounts without a password still need theirs, once.
        if (_accounts.Any(a => a.PasswordHash.Length > 0 && a.PinHash.Length > 0))
        {
            _accounts = _accounts.Select(a => a.PasswordHash.Length > 0 ? a with { PinHash = "" } : a).ToList();
            Save();
        }
    }

    public IReadOnlyList<Account> All
    {
        get
        {
            lock (_gate)
            {
                return _accounts.ToList();
            }
        }
    }

    public bool Any => All.Count > 0;

    public Account? Get(string? id)
    {
        if (id == null)
        {
            return null;
        }
        lock (_gate)
        {
            return _accounts.FirstOrDefault(a => a.Id == id);
        }
    }

    public Account? ByName(string username)
    {
        var n = Normalize(username);
        lock (_gate)
        {
            return _accounts.FirstOrDefault(a => a.Username == n);
        }
    }

    public static string Normalize(string username) => username.Trim().ToLowerInvariant();

    /// <summary>Letters, digits, dot, dash and underscore; 2-32 characters.</summary>
    public static string? CheckUsername(string username)
    {
        var n = Normalize(username);
        if (n.Length is < 2 or > 32)
        {
            return "User names are 2 to 32 characters.";
        }
        if (!n.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_'))
        {
            return "Use letters, digits, dots, dashes or underscores.";
        }
        return null;
    }

    private static readonly HashSet<string> TooEasy = ["password", "passw0rd", "password1", "12345678", "123456789", "1234567890", "qwerty123", "qwertyui", "iloveyou", "lightcone"];

    public static string? CheckPassword(string? password, string username = "")
    {
        if (password is not { Length: >= 8 })
        {
            return "Passwords need at least 8 characters.";
        }
        if (password.Length > 200)
        {
            return "That password is too long.";
        }
        var p = password.ToLowerInvariant();
        return TooEasy.Contains(p) || p.Distinct().Count() < 3 || p == Normalize(username) ? "That password is too easy to guess. Pick another one." : null;
    }

    /// <summary>A password an admin can read out loud: no letters or digits that look alike.</summary>
    public static string NewPassword() => RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 10);

    public Account Add(Account a)
    {
        lock (_gate)
        {
            _accounts.Add(a);
            Save();
            return a;
        }
    }

    public Account? Update(string id, Func<Account, Account> change)
    {
        lock (_gate)
        {
            var i = _accounts.FindIndex(a => a.Id == id);
            if (i < 0)
            {
                return null;
            }
            _accounts[i] = change(_accounts[i]);
            Save();
            return _accounts[i];
        }
    }

    public bool Remove(string id)
    {
        lock (_gate)
        {
            var removed = _accounts.RemoveAll(a => a.Id == id) > 0;
            if (removed)
            {
                Save();
            }
            return removed;
        }
    }

    /// <summary>
    /// Signing in: the password, or for an account that only has a PIN from before, that PIN. People with a PIN
    /// used to pick their name from a list, so theirs is accepted as well as the user name.
    /// </summary>
    public Account? SignIn(string username, string secret, out bool locked)
    {
        if (ByName(username) == null && All.Where(a => a.PinOnly && string.Equals(a.Name.Trim(), username.Trim(), StringComparison.OrdinalIgnoreCase)).ToList() is [var named])
        {
            username = named.Username;
        }
        return Verify(username, secret, out locked, pin: true);
    }

    /// <summary>Checks a user name and password; null when wrong. Slows down repeated failures per user name.</summary>
    public Account? Verify(string username, string password, out bool locked, bool pin = false)
    {
        var n = Normalize(username);
        lock (_gate)
        {
            if (_failures.TryGetValue(n, out var f) && f.Count >= 5 && f.Until > DateTime.UtcNow)
            {
                locked = true;
                return null;
            }
        }
        locked = false;
        var a = ByName(n);
        // Hash even for unknown users so timing doesn't tell which names exist.
        var ok = VerifySecret(password, a?.PasswordHash is { Length: > 0 } h ? h : pin && a is { PinOnly: true } ? a.PinHash : DummyHash);
        lock (_gate)
        {
            if (ok && a is not null && (a.PasswordHash.Length > 0 || pin && a.PinOnly))
            {
                _failures.Remove(n);
                return a;
            }
            var prev = _failures.TryGetValue(n, out var p) ? p.Count : 0;
            _failures[n] = (prev + 1, DateTime.UtcNow.AddMinutes(1));
        }
        return null;
    }

    private static readonly string DummyHash = HashSecret(NewSecret());

    public static string HashSecret(string secret)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(secret), salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"{Iterations}:{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}";
    }

    public static bool VerifySecret(string secret, string stored)
    {
        var parts = stored.Split(':');
        if (parts.Length != 3 || !int.TryParse(parts[0], out var it))
        {
            return false;
        }
        try
        {
            var salt = Convert.FromBase64String(parts[1]);
            var want = Convert.FromBase64String(parts[2]);
            var got = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(secret), salt, it, HashAlgorithmName.SHA256, want.Length);
            return CryptographicOperations.FixedTimeEquals(got, want);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();

    /// <summary>A long random password for the Jellyfin user behind an account.</summary>
    public static string NewSecret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', 'x').Replace('/', 'y').TrimEnd('=');

    private void Save()
    {
        Json.Save(_file, _accounts);
        Json.Private(_file);
    }

    private static List<Account> Load(string file)
    {
        try
        {
            return File.Exists(file) ? System.Text.Json.JsonSerializer.Deserialize<List<Account>>(File.ReadAllText(file), Json.Options) ?? [] : [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }
}
