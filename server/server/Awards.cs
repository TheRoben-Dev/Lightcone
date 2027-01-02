namespace Lightcone.Web;

/// <param name="About">What it was given to: "clip:…", "review:…", "scene:…", or a comment: "clip:…:comment", "review:…:comment", "scene:…:comment", "episode:…:comment".</param>
public sealed record Award(string Id, string Kind, string From, string To, string About, DateTime At);

/// <summary>
/// Awards (awards.json): a few each week, given to something someone shared or said. They can't be taken back, and
/// one that is spent stays spent when the thing it was given to is deleted.
/// </summary>
public sealed class Awards(string file, Func<DateTime>? now = null) : Shelf<Award>(file)
{
    /// <summary>How many each person can give from one Monday to the next.</summary>
    public const int PerWeek = 5;

    /// <summary>Their names and pictures are the site's (lib/awards.ts).</summary>
    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>
    {
        "ovation", "popcorn", "reel", "twist", "scene", "onetake",
        "drop", "ninja", "crown", "pull", "tamed", "planet", "bonfire", "cake",
    };

    private ILookup<string, Award>? _about;
    private DateTime Now => now?.Invoke() ?? DateTime.Now;

    /// <summary>The start of this week, by the server's clock.</summary>
    private DateTime Monday => Now.Date.AddDays(-(((int)Now.DayOfWeek + 6) % 7));

    /// <summary>When everyone gets their new ones.</summary>
    public DateTime Next => Monday.AddDays(7);

    public IReadOnlyList<Award> Of(string about)
    {
        lock (Gate)
        {
            return (_about ??= Rows.ToLookup(a => a.About))[about].ToList();
        }
    }

    public int Left(string accountId)
    {
        lock (Gate)
        {
            var since = Monday.ToUniversalTime();
            return Math.Max(0, PerWeek - Rows.Count(a => a.From == accountId && a.At >= since));
        }
    }

    public void Give(string kind, string from, string to, string about)
    {
        lock (Gate)
        {
            if (!Kinds.Contains(kind))
            {
                throw new ClipException("There is no such award.");
            }
            if (from == to)
            {
                throw new ClipException("You can’t give yourself an award.");
            }
            if (Left(from) == 0)
            {
                throw new ClipException("You have given all your awards this week. You get new ones on Monday.", 429);
            }
            if (Of(about).Any(a => a.From == from && a.Kind == kind))
            {
                throw new ClipException("You have given it this award already.", 409);
            }
            Put([.. Rows, new Award(Social.NewId(), kind, from, to, about, Now.ToUniversalTime())]);
            _about = null;
        }
    }

    public void ForgetAccount(string accountId)
    {
        lock (Gate)
        {
            Put(Rows.Where(a => a.From != accountId && a.To != accountId).ToList());
            _about = null;
        }
    }
}
