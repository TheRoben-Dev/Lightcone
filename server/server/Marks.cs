using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <summary>One reaction or comment someone left at a moment of a film.</summary>
/// <param name="At">Where in the film, in seconds.</param>
/// <param name="Kind">One of <see cref="Parties.Kinds"/>, or "say" for a comment.</param>
/// <param name="Length">How long the film was where it was left: another cut has other moments.</param>
public sealed record Mark(string Id, string AccountId, double At, string Kind, string? Text, double? Length, DateTime Left);

/// <summary>What was left in one movie or episode, whichever server someone has it from.</summary>
public sealed record FilmMarks
{
    public required string ItemId { get; init; }

    /// <summary>A movie's title, or the show's.</summary>
    public required string Title { get; init; }
    public int? Year { get; init; }
    public string? TmdbId { get; init; }

    /// <summary>Null for a movie.</summary>
    public int? Season { get; init; }
    public int? Number { get; init; }
    public List<Mark> Marks { get; init; } = [];

    /// <param name="show">The episode's show; null for a movie.</param>
    public bool Is(MediaItem item, MediaItem? show)
    {
        if (ItemId == item.Id)
        {
            return true;
        }
        var of = show ?? item;
        return (show == null ? Season == null && Number == null : Season == (item.Season ?? 1) && Number == item.Index && Number != null)
            && (TmdbId != null && of.TmdbId != null ? TmdbId == of.TmdbId : Year != null && Year == of.Year && string.Equals(Title, of.Title, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Reactions and comments that stay in the film (film-marks.json), for friends who get to that moment later.</summary>
public sealed class Marks(string file) : Shelf<FilmMarks>(file)
{
    public const string Say = "say";
    public const int MaxText = 200;

    /// <summary>One person, one title.</summary>
    public const int Most = 100;

    /// <summary>Nobody buries a scene: this many from one person within <see cref="Near"/> seconds of each other.</summary>
    public const int MostAtOnce = 5;
    public const double Near = 5;

    /// <summary>The same film from another source may be a few seconds longer. More than this, and it is another cut.</summary>
    public const double SameCut = 15;

    /// <summary>What was left before <paramref name="until"/> by people <paramref name="from"/> says yes to, in the film's order.</summary>
    public List<Mark> Of(MediaItem item, MediaItem? show, double until, Func<string, bool> from) =>
        All.Where(f => f.Is(item, show)).SelectMany(f => f.Marks)
            .Where(m => m.At < until && (m.Length is not > 0 || item.Duration is not > 0 || Math.Abs(m.Length.Value - item.Duration.Value) <= SameCut) && from(m.AccountId))
            .OrderBy(m => m.At).ToList();

    public Mark Leave(MediaItem item, MediaItem? show, string accountId, double at, string? kind, string? text)
    {
        if (kind != Say && !Parties.Kinds.Contains(kind))
        {
            throw new ClipException("That can't be left in a film.");
        }
        if (!double.IsFinite(at) || at < 0 || item.Duration is > 0 && at > item.Duration + SameCut)
        {
            throw new ClipException("That moment isn't in the film.");
        }
        var clean = kind == Say ? Clips.Clean(text?.ReplaceLineEndings(" "), MaxText) ?? throw new ClipException("Write something first.") : null;
        lock (Gate)
        {
            var film = Rows.FirstOrDefault(f => f.Is(item, show)) ?? new FilmMarks
            {
                ItemId = item.Id, Title = (show ?? item).Title, Year = (show ?? item).Year, TmdbId = (show ?? item).TmdbId, Season = show == null ? null : item.Season ?? 1, Number = show == null ? null : item.Index,
            };
            var mine = film.Marks.Where(m => m.AccountId == accountId).ToList();
            if (mine.Count >= Most)
            {
                throw new ClipException($"You've left {Most} things in this one. Remove some first.");
            }
            if (mine.Count(m => Math.Abs(m.At - at) < Near) >= MostAtOnce)
            {
                throw new ClipException("That's enough for this moment.", 429);
            }
            var mark = new Mark(Social.NewId(), accountId, at, kind!, clean, item.Duration, DateTime.UtcNow);
            Put([.. Rows.Where(f => f != film), film with { Marks = [.. film.Marks, mark] }]);
            return mark;
        }
    }

    public Mark? Get(string id) => All.SelectMany(f => f.Marks).FirstOrDefault(m => m.Id == id);

    public void Remove(string id) => Drop(m => m.Id == id);

    public void ForgetAccount(string accountId) => Drop(m => m.AccountId == accountId);

    private void Drop(Func<Mark, bool> which)
    {
        lock (Gate)
        {
            if (Rows.Any(f => f.Marks.Any(which)))
            {
                Put(Rows.Select(f => f with { Marks = f.Marks.Where(m => !which(m)).ToList() }).Where(f => f.Marks.Count > 0).ToList());
            }
        }
    }
}

public sealed record MarkBody(string? Id, double At, string? Kind, string? Text);

public static class MarksApi
{
    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    /// <summary>A movie or an episode (with its show) in the library of the person asking.</summary>
    private static (MediaItem Item, MediaItem? Show)? Film(string id) => Cur.Host.Library.Find(id) switch
    {
        { Kind: MediaKind.Movie } m => (m, null),
        { Kind: MediaKind.Episode, ParentId: { } p } e when Cur.Host.Library.Find(p) is { } show => (e, show),
        _ => null,
    };

    /// <summary>Your own, and those of people you follow: a private page's only once they said yes.</summary>
    internal static bool MaySee(Social social, string me, string who) => who == me || social.Follows(me, who) == true;

    public static void Map(WebApplication app, ServerContext s)
    {
        object Dto(HttpContext ctx, Mark m) => new { m.Id, m.At, m.Kind, m.Text, by = SocialApi.By(s, m.AccountId), mine = m.AccountId == Me(ctx).Id, canDelete = m.AccountId == Me(ctx).Id || Me(ctx).IsAdmin };

        // Only up to a moment: what lies far ahead could give the film away, so the player asks as it goes.
        app.MapGet("/api/marks", (HttpContext ctx, string id, double until) =>
            Film(id) is not { } f ? Results.Ok(Array.Empty<object>())
            : Results.Ok(s.Marks.Of(f.Item, f.Show, until, who => MaySee(s.Social, Me(ctx).Id, who)).Select(m => Dto(ctx, m))));

        app.MapPost("/api/marks", (HttpContext ctx, MarkBody b) =>
        {
            if (Film(b.Id ?? "") is not { } f)
            {
                return Error("That title isn't here any more.", 404);
            }
            try
            {
                return Results.Ok(Dto(ctx, s.Marks.Leave(f.Item, f.Show, Me(ctx).Id, b.At, b.Kind, b.Text)));
            }
            catch (ClipException e)
            {
                return Error(e.Message, e.Status);
            }
        });

        app.MapDelete("/api/marks/{id}", (HttpContext ctx, string id) =>
        {
            if (s.Marks.Get(id) is { } m && MaySee(s.Social, Me(ctx).Id, m.AccountId))
            {
                if (m.AccountId != Me(ctx).Id && !Me(ctx).IsAdmin)
                {
                    return Error("You can only remove your own.", 403);
                }
                s.Marks.Remove(id);
            }
            return Results.Ok();
        });
    }
}
