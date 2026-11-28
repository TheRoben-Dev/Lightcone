using System.Globalization;
using Lightcone.Host.Library;

namespace Lightcone.Host.Cinema;

/// <summary>Usher's pick: one film tonight that ends before the time the evening should be over.</summary>
public sealed record UsherPick(MediaItem Film, DateTime EndsAt, int MinutesFree, bool LateShow);

/// <summary>What the credits markers say about the end of a film.</summary>
public sealed record CreditsInfo(Marker Credits, bool SceneAfter, double? SceneAt);

/// <summary>Pure decisions behind the cinema features, kept out of Godot so they can be unit tested.</summary>
public static class CinemaLogic
{
    /// <summary>A buffer for the pre-show, the intro and getting settled.</summary>
    public const int SettleMinutes = 10;

    /// <summary>"23:00" → 23:00; anything unreadable → 23:00.</summary>
    public static TimeOnly ParseEndBy(string? text) =>
        TimeOnly.TryParseExact(text ?? "", ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : new TimeOnly(23, 0);

    /// <summary>
    /// Minutes until <paramref name="endBy"/> (tonight, or after midnight when it's an early-hours time).
    /// Past it: negative (the late show).
    /// </summary>
    public static int MinutesUntil(DateTime now, TimeOnly endBy)
    {
        var end = now.Date + endBy.ToTimeSpan();
        if (endBy.Hour < 6 && now.Hour >= 12)
        {
            end = end.AddDays(1);  // "01:00" means after midnight
        }
        if (endBy.Hour >= 6 && now.Hour < 6)
        {
            end = end.AddDays(-1);  // 00:30 and the evening ended at 23:00 yesterday
        }
        return (int)Math.Floor((end - now).TotalMinutes);
    }

    /// <summary>
    /// A film that fits: the library's Surprise weighting (watchlist and half-watched films
    /// first) limited to the time left, else a short one for the late show.
    /// </summary>
    public static UsherPick? Usher(MediaLibrary library, DateTime now, TimeOnly endBy, Random rng, ICollection<string>? skip = null)
    {
        var free = MinutesUntil(now, endBy);
        var late = free < 75;
        var max = late ? 100 : free - SettleMinutes;
        var film = library.Surprise(rng, movies: true, shows: false, maxMinutes: max, skip: skip);
        if (film == null && skip is { Count: > 0 })
        {
            film = library.Surprise(rng, movies: true, shows: false, maxMinutes: max);  // went round them all: start over
        }
        if (film == null)
        {
            return null;
        }
        var left = (library.PositionOf(film) is { } p ? (film.Duration ?? 0) - p : film.Duration ?? 0) / 60;
        return new UsherPick(film, now.AddMinutes(SettleMinutes / 2.0 + left), free, late);
    }

    /// <summary>
    /// The final credits of a film and whether a scene follows them: Plex marks the last credits
    /// marker "final"; a scene after the credits shows as more film after the final marker, or as
    /// two credits markers with film between them (a mid-credits scene).
    /// </summary>
    public static CreditsInfo? Credits(IReadOnlyList<Marker> markers, double? duration)
    {
        var credits = markers.Where(m => m.Kind == Marker.Credits).OrderBy(m => m.Start).ToList();
        if (credits.Count == 0)
        {
            return null;
        }
        var first = credits[0];
        double? sceneAt = null;
        for (var i = 0; i + 1 < credits.Count; i++)
        {
            if (credits[i + 1].Start - credits[i].End >= 10)
            {
                sceneAt = credits[i].End;
                break;
            }
        }
        var last = credits[^1];
        if (sceneAt == null && duration is { } d && d - last.End >= 20)
        {
            sceneAt = last.End;
        }
        return new CreditsInfo(first, sceneAt != null, sceneAt);
    }

    /// <summary>
    /// Pre-show candidates: unwatched, playable films other than the feature, those sharing a
    /// genre with it first, shuffled. The app fetches their extras and keeps the first that have trailers.
    /// </summary>
    public static IReadOnlyList<MediaItem> PreShowCandidates(MediaLibrary library, MediaItem feature, Random rng, int take = 8)
    {
        var genres = feature.Genres.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return library.All.Where(i => i.Kind == MediaKind.Movie && i.Id != feature.Id && i.Playable && !library.IsWatched(i))
            .DistinctBy(i => i.Id)
            .OrderBy(i => i.Genres.Any(genres.Contains) ? 0 : 1).ThenBy(_ => rng.Next())
            .Take(take).ToList();
    }

    /// <summary>Whether a start counts as "from the beginning" for the pre-show (nothing to resume, or a restart).</summary>
    public static bool FromTheTop(MediaLibrary library, MediaItem item, bool fromStart) => fromStart || library.PositionOf(item) is not > 30;
}
