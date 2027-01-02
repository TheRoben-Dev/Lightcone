using Lightcone.Host.Library;
using System.Security.Cryptography;
using System.Text.Json;
using Lightcone.Host;
using Lightcone.Host.Cinema;

namespace Lightcone.Web;

public sealed record Favorite(string ItemId, string Title, int? Year, string? Poster);

/// <summary>What someone made of their page. Everyone has one; until they change something it is this, empty and public.</summary>
public sealed record SocialProfile
{
    public required string AccountId { get; init; }
    public string Bio { get; init; } = "";

    /// <summary>Following takes the person's yes, and only followers see their clips, reviews and tickets. Admins are no exception.</summary>
    public bool Private { get; init; }

    /// <summary>Leave out when and where they sat on the tickets others see.</summary>
    public bool HideDates { get; init; }

    /// <summary>File names in the social folder.</summary>
    public string? Picture { get; init; }
    public string? Banner { get; init; }
    public List<Favorite> Favorites { get; init; } = [];

    /// <summary>What stands on top of their page: "review:…" and "clip:…", the newest pin first.</summary>
    public List<string> Shelf { get; init; } = [];

    /// <summary>Friends see what they have on right now (<see cref="WatchingApi"/>). Off until they turn it on.</summary>
    public bool Watching { get; init; }

    /// <summary>Movies and shows friends never see them watching.</summary>
    public List<Favorite> Unseen { get; init; } = [];

    /// <summary>Put the Savefile card away.</summary>
    public bool NoSavefile { get; init; }
}

/// <param name="Accepted">False: asked, and waiting for an answer.</param>
public sealed record Follow(string From, string To, DateTime At, bool Accepted);

/// <summary>A movie or show review in the Social feed. A movie's is its ticket stub, copied here so it reads the same for everyone.</summary>
public sealed record Review
{
    public required string Id { get; init; }
    public required string AccountId { get; init; }
    public required string ItemId { get; init; }

    /// <summary>"movie" or "show".</summary>
    public required string Kind { get; init; }
    public required string Title { get; init; }
    public int? Year { get; init; }
    public string? PosterUrl { get; init; }

    /// <summary>A review of one season of a show: its number and name. Null for the whole show, and for movies.</summary>
    public int? Season { get; init; }
    public string? SeasonTitle { get; init; }

    /// <summary>"The Show · Season 2".</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Name => Season == null ? Title : $"{Title} · {SeasonTitle ?? $"Season {Season}"}";

    /// <summary>The rating in whole stars, for versions from before half stars. Read <see cref="Score"/>.</summary>
    public int Stars { get; init; }

    /// <summary>The rating out of ten, half a star each. 0 for what was rated before there were halves.</summary>
    public int Points { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public int Score => Rating.Of(Points, Stars);

    public Review Rated(int points) => this with { Points = Rating.Clamp(points), Stars = Rating.Stars(points) };
    public string? Text { get; init; }

    /// <summary>It gives something away: covered until it is tapped, or for whoever has seen the title.</summary>
    public bool Spoiler { get; init; }

    /// <summary>Show reviews that aren't shared stay here for their writer alone; a movie's text then goes on its ticket.</summary>
    public bool Shared { get; init; } = true;
    public DateTime Added { get; init; } = DateTime.UtcNow;
    public DateTime? Edited { get; init; }

    // The ticket (movies).
    public int Number { get; init; }
    public string Seat { get; init; } = "";
    public DateTime? When { get; init; }
    public double? Runtime { get; init; }
    public string? Genre { get; init; }
    public bool Marked { get; init; }

    public List<string> Likes { get; init; } = [];
    public List<ClipComment> Comments { get; init; } = [];
}

public sealed record SocialFile
{
    public List<SocialProfile> Profiles { get; init; } = [];
    public List<Follow> Follows { get; init; } = [];
    public List<Review> Reviews { get; init; } = [];
}

/// <summary>Pages, follows and shared reviews (social.json). Clips have their own store; who sees them is decided here too.</summary>
public sealed class Social
{
    public const int MaxBio = 120;
    public const int MaxText = 2000;
    public const int MaxShelf = 6;
    public const int MaxFavorites = 4;

    private readonly string _file;
    private readonly object _gate = new();
    private SocialFile _data;

    public Social(string dataDir)
    {
        _file = Path.Combine(dataDir, "social.json");
        Folder = Path.Combine(dataDir, "social");
        Directory.CreateDirectory(Folder);
        _data = Load(_file);
    }

    /// <summary>Profile pictures and banners.</summary>
    public string Folder { get; }

    private static SocialFile Load(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<SocialFile>(File.ReadAllText(file), Json.Options) ?? new() : new();
        }
        catch (JsonException e)
        {
            // Never start empty over it: an empty file would also make every private page public.
            File.Copy(file, file + ".broken", overwrite: true);
            throw new InvalidOperationException($"{file} can't be read ({e.Message}). Restore it, or remove it to start over; a copy is in {file}.broken.");
        }
    }

    /// <summary>Titles have other ids now (see <see cref="Renamed"/>).</summary>
    public void Rename(IReadOnlyDictionary<string, string> ids)
    {
        lock (_gate)
        {
            if (Renamed.In(_data, ids, Json.Options) is { } next)
            {
                Save(next);
            }
        }
    }

    private void Save(SocialFile next)
    {
        Json.Save(_file, next);
        Json.Private(_file);
        _data = next;
    }

    // ------------------------------------------------------------------ pages

    public SocialProfile Of(string accountId)
    {
        lock (_gate)
        {
            return _data.Profiles.FirstOrDefault(p => p.AccountId == accountId) ?? new SocialProfile { AccountId = accountId };
        }
    }

    public SocialProfile Change(string accountId, Func<SocialProfile, SocialProfile> change)
    {
        lock (_gate)
        {
            var before = Of(accountId);
            var after = change(before);
            var follows = _data.Follows;
            if (before.Private && !after.Private)
            {
                // Nothing to ask for any more: who was waiting follows now.
                follows = follows.Select(f => f.To == accountId ? f with { Accepted = true } : f).ToList();
            }
            Save(_data with { Profiles = [.. _data.Profiles.Where(p => p.AccountId != accountId), after], Follows = follows });
            foreach (var old in new[] { (before.Picture, after.Picture), (before.Banner, after.Banner) })
            {
                if (old.Item1 != null && old.Item1 != old.Item2)
                {
                    TryDelete(Path.Combine(Folder, old.Item1));
                }
            }
            return after;
        }
    }

    /// <summary>Whether someone sees what another person shares.</summary>
    public bool MaySee(string viewer, string owner) => viewer == owner || !Of(owner).Private || Follows(viewer, owner) == true;

    // ------------------------------------------------------------------ follows

    /// <summary>True: follows. False: asked to. Null: neither.</summary>
    public bool? Follows(string from, string to)
    {
        lock (_gate)
        {
            return _data.Follows.FirstOrDefault(f => f.From == from && f.To == to)?.Accepted;
        }
    }

    /// <summary>Follows someone, or asks to when their page is private. The same answers as <see cref="Follows(string, string)"/>.</summary>
    public bool? Follow(string from, string to, bool on)
    {
        lock (_gate)
        {
            var have = Follows(from, to);
            if (from == to || on == (have != null))
            {
                return have;
            }
            var rest = _data.Follows.Where(f => f.From != from || f.To != to);
            Save(_data with { Follows = on ? [.. rest, new Follow(from, to, DateTime.UtcNow, !Of(to).Private)] : rest.ToList() });
            return Follows(from, to);
        }
    }

    /// <summary>The answer to a request. False when it was taken back meanwhile.</summary>
    public bool Answer(string owner, string from, bool accept)
    {
        lock (_gate)
        {
            if (Follows(from, owner) != false)
            {
                return false;
            }
            Save(_data with
            {
                Follows = accept
                    ? _data.Follows.Select(f => f.From == from && f.To == owner ? f with { Accepted = true, At = DateTime.UtcNow } : f).ToList()
                    : _data.Follows.Where(f => f.From != from || f.To != owner).ToList(),
            });
            return true;
        }
    }

    public IReadOnlyList<string> Following(string accountId) => People(f => f.From == accountId && f.Accepted, f => f.To);
    public IReadOnlyList<string> Followers(string accountId) => People(f => f.To == accountId && f.Accepted, f => f.From);
    /// <summary>People waiting for this person's answer, longest first.</summary>
    public IReadOnlyList<string> Requests(string accountId) => People(f => f.To == accountId && !f.Accepted, f => f.From);
    /// <summary>People this person asked and hasn't heard from.</summary>
    public IReadOnlyList<string> Asked(string accountId) => People(f => f.From == accountId && !f.Accepted, f => f.To);

    private List<string> People(Func<Follow, bool> which, Func<Follow, string> who)
    {
        lock (_gate)
        {
            return _data.Follows.Where(which).OrderBy(f => f.At).Select(who).ToList();
        }
    }

    // ------------------------------------------------------------------ reviews

    public IReadOnlyList<Review> Reviews
    {
        get
        {
            lock (_gate)
            {
                return _data.Reviews.ToList();
            }
        }
    }

    public Review? Review(string id) => Reviews.FirstOrDefault(r => r.Id == id);

    /// <summary>Someone's review of a title. Seen twice, a movie has a ticket and a review for each time.</summary>
    public Review? ReviewOf(string accountId, string itemId, int number, int? season = null) =>
        Reviews.FirstOrDefault(r => r.AccountId == accountId && r.ItemId == itemId && r.Number == number && r.Season == season);

    /// <summary>A new review, or a new version of the one for the same ticket or show: that keeps its place, likes and comments.</summary>
    public Review Put(Review r)
    {
        lock (_gate)
        {
            var old = ReviewOf(r.AccountId, r.ItemId, r.Number, r.Season);
            if (old != null)
            {
                // Shared for the first time, it is news; changed later, it isn't.
                var fresh = r.Shared && !old.Shared;
                r = r with { Id = old.Id, Added = fresh ? r.Added : old.Added, Edited = fresh || !r.Shared ? null : DateTime.UtcNow, Likes = old.Likes, Comments = old.Comments };
            }
            Save(_data with { Reviews = [.. _data.Reviews.Where(x => x.Id != r.Id), r] });
            return r;
        }
    }

    public Review? Update(string id, Func<Review, Review> change)
    {
        lock (_gate)
        {
            if (Review(id) is not { } r)
            {
                return null;
            }
            var next = change(r);
            Save(_data with { Reviews = _data.Reviews.Select(x => x.Id == id ? next : x).ToList() });
            return next;
        }
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            Save(_data with { Reviews = _data.Reviews.Where(r => r.Id != id).ToList() });
        }
    }

    /// <summary>A ticket got other stars or another day in the Scrapbook: its shared review shows the same.</summary>
    public void Follow(string accountId, Ticket t)
    {
        if (ReviewOf(accountId, t.ItemId, t.Number) is { } r && (r.Score != t.Score || r.When != t.When))
        {
            Update(r.Id, x => x.Rated(t.Score) with { When = t.When });
        }
    }

    public Review? Like(string id, string accountId, bool on) =>
        Update(id, r => r.Likes.Contains(accountId) == on ? r : r with { Likes = on ? [.. r.Likes, accountId] : r.Likes.Where(x => x != accountId).ToList() });

    public Review? Comment(string id, Account who, string? text, string? to = null) =>
        Update(id, r => r with { Comments = ClipComment.Add(r.Comments, who, text, to, "This review") });

    public Review? Uncomment(string id, string commentId) => Update(id, r => r with { Comments = r.Comments.Where(x => x.Id != commentId).ToList() });

    /// <summary>An account was removed. Its comments stay, with the name, as they do under clips.</summary>
    public void ForgetAccount(string accountId)
    {
        lock (_gate)
        {
            var p = Of(accountId);
            Save(new SocialFile
            {
                Profiles = _data.Profiles.Where(x => x.AccountId != accountId).ToList(),
                Follows = _data.Follows.Where(f => f.From != accountId && f.To != accountId).ToList(),
                Reviews = _data.Reviews.Where(r => r.AccountId != accountId).Select(r => r with { Likes = r.Likes.Where(x => x != accountId).ToList() }).ToList(),
            });
            foreach (var f in new[] { p.Picture, p.Banner }.OfType<string>())
            {
                TryDelete(Path.Combine(Folder, f));
            }
        }
    }

    // ------------------------------------------------------------------ pictures

    /// <summary>Saves a picture under a new name, or says no to anything that isn't one.</summary>
    public string SavePicture(byte[] data)
    {
        var ext = Extension(data) ?? throw new ClipException("That isn't a picture Lightcone can use. Try a JPEG, PNG or WebP.");
        var name = NewId() + NewId() + ext;
        File.WriteAllBytes(Path.Combine(Folder, name), data);
        return name;
    }

    private static string? Extension(ReadOnlySpan<byte> d) =>
        d.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? ".jpg"
        : d.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? ".png"
        : d.Length > 12 && d.StartsWith("RIFF"u8) && d[8..12].SequenceEqual("WEBP"u8) ? ".webp" : null;

    public static bool IsPictureName(string name) => System.Text.RegularExpressions.Regex.IsMatch(name, @"^[0-9a-f]{24}\.(jpg|png|webp)\z");

    public static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"social: {e.Message}");
        }
    }
}
