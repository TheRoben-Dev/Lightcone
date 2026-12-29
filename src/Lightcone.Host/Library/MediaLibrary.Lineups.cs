using System.Text.RegularExpressions;

namespace Lightcone.Host.Library;

/// <summary>Films to watch one after another, in this order, and why they belong together.</summary>
/// <param name="Key">What ties them together ("director:ada-lindqvist"), so another one can be asked for.</param>
public sealed record Lineup(string Key, string Title, string Why, IReadOnlyList<MediaItem> Films);

/// <summary>
/// Line-ups for a long stretch of free time: a series from where you are in it, a collection in its
/// own order, a director's films, or films that share their genres and era. Never loose picks, never
/// a sequel whose earlier films are unwatched, and only films not started yet.
/// </summary>
public sealed partial class MediaLibrary
{
    public const string LineupPrefix = "lineup:";
    public const int LineupMax = 6;

    [GeneratedRegex(@"\b(collection|saga|trilogy|series|universe|franchise|anthology)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SeriesName();

    /// <summary>A play list id for the films, for "what plays next".</summary>
    public static string LineupId(IEnumerable<MediaItem> films) => LineupPrefix + string.Join('|', films.Select(f => f.Id));

    public IReadOnlyList<MediaItem> LineupItems(string id) =>
        id.StartsWith(LineupPrefix, StringComparison.Ordinal) ? id[LineupPrefix.Length..].Split('|').Take(LineupMax).Select(Find).OfType<MediaItem>().ToList() : [];

    /// <summary>
    /// A line-up lasting at most <paramref name="maxSeconds"/> with <paramref name="breakSeconds"/>
    /// between films, filling at least half of it (or 4.5 hours of a very long one). Null when nothing good fits.
    /// </summary>
    public Lineup? SuggestLineup(Random rng, double maxSeconds, double breakSeconds, ICollection<string>? skip = null)
    {
        static string Same(MediaItem f) => $"{Fold(f.Title)}|{f.Year}";
        var movies = All.Where(f => f.Kind == MediaKind.Movie && f.Playable).DistinctBy(Same).ToList();
        var seen = All.Where(f => f.Kind == MediaKind.Movie && IsWatched(f)).Select(Same).ToHashSet();
        bool Fresh(MediaItem f) => !seen.Contains(Same(f)) && Untouched(f) && f.Duration is > 0;

        // Series: in order, from the first one not seen.
        var series = new List<(string Key, string Name, IReadOnlyList<MediaItem> Films, bool Mine)>();
        var ordered = new List<IReadOnlyList<MediaItem>>();
        foreach (var c in Collections(MediaKind.Movie).Where(c => IsUserCollection(c.Id) || c.Id.StartsWith(ServerPrefix, StringComparison.Ordinal)))
        {
            var members = CollectionItems(c.Id).Where(m => m.Kind == MediaKind.Movie).DistinctBy(Same).ToList();
            if (members.Count is < 2 or > 40)
            {
                continue;  // a whole library in one collection isn't a programme
            }
            series.Add((c.Id, c.Title, members, IsUserCollection(c.Id)));
            if (!IsUserCollection(c.Id) && SeriesName().IsMatch(c.Title))
            {
                ordered.Add(members);
            }
        }
        foreach (var (name, films) in Franchises(movies))
        {
            var ids = films.Select(Same).ToHashSet();
            ordered.Add(films);
            if (!series.Any(s => s.Films.Count(f => ids.Contains(Same(f))) >= 2))
            {
                series.Add(("series:" + Slug(name), name, films, false));
            }
        }
        // Sequels whose earlier films are unseen only play as part of their series.
        var early = new HashSet<string>();
        foreach (var films in ordered)
        {
            var behind = false;
            foreach (var f in films)
            {
                if (behind)
                {
                    early.Add(Same(f));
                }
                behind |= !seen.Contains(Same(f));
            }
        }

        var found = new List<(Lineup Lineup, double Score)>();
        void Consider(string key, string title, Func<IReadOnlyList<MediaItem>, string> why, IReadOnlyList<MediaItem> films, double bond)
        {
            if (films.Count < 2 || skip?.Contains(key) == true)
            {
                return;
            }
            var length = Length(films, breakSeconds);
            var fill = length / maxSeconds;
            if (length < Math.Min(maxSeconds * 0.5, 4.5 * 3600))
            {
                return;
            }
            var score = bond + fill * 3 + films.Average(f => f.Rating ?? 6) / 4 + films.Count(OnWatchlist) * 0.5;
            found.Add((new Lineup(key, title, why(films), films), score));
        }

        foreach (var (key, name, films, mine) in series)
        {
            var run = new List<MediaItem>();
            foreach (var f in films.Where(f => !seen.Contains(Same(f))))
            {
                if (!Fresh(f) || !f.Playable || run.Count >= LineupMax || Length(run.Append(f), breakSeconds) > maxSeconds)
                {
                    break;
                }
                run.Add(f);
            }
            var started = films.Any(f => seen.Contains(Same(f)));
            Consider(key, name, _ => mine ? "From your own collection, in your order."
                : started ? "The next ones in the series, in order." : "In order, from the first one.", run, 3);
        }

        var pool = movies.Where(f => Fresh(f) && !early.Contains(Same(f)) && (f.Rating ?? 6) >= 5.5).ToList();
        double Liking(MediaItem f) => (f.Rating ?? 6) / 5 + (OnWatchlist(f) ? 1 : 0) + rng.NextDouble();
        List<MediaItem> Fill(IEnumerable<MediaItem> from, List<MediaItem> start)
        {
            foreach (var f in from)
            {
                if (start.Count < LineupMax && !start.Contains(f) && Length(start.Append(f), breakSeconds) <= maxSeconds)
                {
                    start.Add(f);
                }
            }
            return start;
        }

        foreach (var g in pool.SelectMany(f => f.Directors.Select(d => (d, f))).GroupBy(x => x.d, StringComparer.CurrentCultureIgnoreCase).Where(g => g.Count() >= 2))
        {
            var films = Fill(g.Select(x => x.f).OrderByDescending(Liking), []).OrderBy(f => f.Year ?? int.MaxValue).ToList();
            Consider("director:" + Slug(g.Key), $"Directed by {g.Key}", _ => "One director, oldest film first.", films, 2);
        }

        // Films alike in genre and era, around a film worth building on.
        foreach (var seed in pool.Where(f => f.Genres.Count > 0).OrderByDescending(Liking).Take(24))
        {
            var close = pool.Where(f => f != seed && Overlap(seed.Genres, f.Genres) >= 0.5 && Math.Abs((f.Year ?? 0) - (seed.Year ?? 0)) <= 15)
                .OrderByDescending(f => Overlap(seed.Genres, f.Genres) * 4 - Math.Abs((f.Year ?? 0) - (seed.Year ?? 0)) / 8.0 + Liking(f));
            var films = new List<MediaItem> { seed };
            var shared = seed.Genres.ToList();
            foreach (var f in close)
            {
                var still = shared.Where(x => f.Genres.Contains(x, StringComparer.OrdinalIgnoreCase)).ToList();
                if (still.Count > 0 && Fill([f], films).Contains(f))
                {
                    shared = still;
                }
            }
            if (films.Count < 2)
            {
                continue;
            }
            var (arc, why) = Arc(films);
            var name = string.Join(" & ", shared.Take(2));
            Consider($"genre:{Slug(name)}:{seed.Id}", $"{name}, {Era(arc)}", _ => why, arc, 1 + Math.Min(2, shared.Count) * 0.5);
        }

        // One of the best few, not always the same.
        var best = found.OrderByDescending(x => x.Score).Take(6).ToList();
        if (best.Count == 0)
        {
            return null;
        }
        var roll = rng.NextDouble() * best.Sum(b => b.Score);
        foreach (var (lineup, score) in best)
        {
            roll -= score;
            if (roll < 0)
            {
                return lineup;
            }
        }
        return best[0].Lineup;
    }

    private static double Length(IEnumerable<MediaItem> films, double breakSeconds)
    {
        var list = films.ToList();
        return list.Sum(f => f.Duration ?? 0) + Math.Max(0, list.Count - 1) * breakSeconds;
    }

    /// <summary>The best-rated film as the main event (last of two, else second to last), a short one to close; by year when ratings aren't known.</summary>
    private static (IReadOnlyList<MediaItem> Films, string Why) Arc(IReadOnlyList<MediaItem> films)
    {
        if (films.Any(f => f.Rating == null))
        {
            return (films.OrderBy(f => f.Year ?? int.MaxValue).ToList(), "Films in the same vein, oldest first.");
        }
        var main = films.MaxBy(f => f.Rating)!;
        var rest = films.Where(f => f != main).ToList();
        if (rest.Count == 1)
        {
            return ([rest[0], main], "Two films in the same vein, building up to the best rated.");
        }
        var closer = rest.MinBy(f => f.Duration)!;
        return ([.. rest.Where(f => f != closer).OrderBy(f => f.Rating), main, closer],
            "Films in the same vein, building up to the best rated, with a short one to close.");
    }

    private static string Era(IReadOnlyList<MediaItem> films)
    {
        var years = films.Select(f => f.Year).OfType<int>().ToList();
        return years.Count == 0 ? "back to back" : years.Min() / 10 == years.Max() / 10 ? $"{years.Min() / 10 * 10}s" : $"{years.Min()}–{years.Max()}";
    }
}
