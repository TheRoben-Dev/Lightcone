namespace Lightcone.Web;

/// <summary>A movie or show that could be picked, with what tells it apart from others.</summary>
/// <param name="Score">What the world gives it, out of ten.</param>
public sealed record PickTitle(string Id, bool Show, string Name, int? Year, IReadOnlyList<string> Genres, IReadOnlyList<string> Directors, IReadOnlyList<string> Collections, bool Anime = false, double? Score = null);

/// <summary>What one person in the group thinks of the library.</summary>
public sealed class PickPerson(string id)
{
    public string Id { get; } = id;

    /// <summary>Title id → points out of ten.</summary>
    public Dictionary<string, int> Ratings { get; } = [];

    /// <summary>The ratings a reason may mention: shared reviews, and for the one who asks all their own. The rest only weighs in.</summary>
    public HashSet<string> Open { get; } = [];
    public HashSet<string> Seen { get; } = [];

    /// <summary>Shows they are in the middle of.</summary>
    public HashSet<string> Begun { get; } = [];

    /// <summary>On their watchlist.</summary>
    public HashSet<string> Listed { get; } = [];
}

/// <summary>Why a title is picked. Made only of what the one who asks may see (<see cref="PickPerson.Open"/>).</summary>
/// <param name="Kind">"loved" (the title itself, by <paramref name="Who"/>), "all" (everyone liked the title named), "each" (a title per person), "liked", "listed" (on your watchlist) or "rated".</param>
public sealed record PickWhy(string Kind, IReadOnlyList<string> Who, IReadOnlyList<string> Titles);

public sealed record GroupPick(PickTitle Title, PickWhy? Why);

/// <summary>
/// What a few people will probably enjoy together. Each person's liking for a title is read from the ones
/// like it that they rated or watched; the group's is the average, pulled towards whoever likes it least.
/// </summary>
public static class GroupPicks
{
    private const int Loved = 8, Liked = 7, Poor = 5, MostRated = 200;

    /// <summary>As alike as this, and one is a believable reason for the other.</summary>
    private const double Close = 0.42;

    public sealed record Result(List<GroupPick> Picks, List<GroupPick> Again);

    /// <param name="people">The one who asks first.</param>
    /// <param name="skip">Not these again, nor the rest of a series they are from.</param>
    public static Result For(IReadOnlyList<PickTitle> library, IReadOnlyList<PickPerson> people, int max = 19, IReadOnlySet<string>? skip = null)
    {
        var byId = library.DistinctBy(t => t.Id).ToDictionary(t => t.Id);
        var like = new Likeness(byId.Values);
        // What each person went by: their ratings, and a little for what they watched without rating it.
        var known = people.Select(p => p.Ratings.Where(r => byId.ContainsKey(r.Key)).Select(r => (Title: byId[r.Key], Weight: Math.Clamp((r.Value - 5.5) / 3.5, -1, 1)))
            .Concat(p.Seen.Where(s => byId.ContainsKey(s) && !p.Ratings.ContainsKey(s)).Order(StringComparer.Ordinal).Select(s => (Title: byId[s], Weight: 0.25))).Take(MostRated).ToList()).ToList();

        var scored = new Dictionary<string, double>();
        foreach (var t in byId.Values)
        {
            if (skip?.Contains(t.Id) == true || people.All(p => p.Seen.Contains(t.Id)) || people.Any(p => p.Ratings.TryGetValue(t.Id, out var had) && had <= Poor))
            {
                continue;
            }
            double sum = 0, least = double.MaxValue, off = 0;
            for (var i = 0; i < people.Count; i++)
            {
                var p = people[i];
                var rated = p.Ratings.TryGetValue(t.Id, out var points);
                var liking = rated ? Math.Clamp((points - 5.5) / 3.5, -1, 1) : Guess(like, t, known[i]);
                sum += liking;
                least = Math.Min(least, liking);
                off += p.Seen.Contains(t.Id) || rated ? points >= Loved ? 0.35 : 0.9 : p.Begun.Contains(t.Id) ? 0.5 : 0;
                off -= p.Listed.Contains(t.Id) ? 0.3 : 0;
            }
            scored[t.Id] = 0.6 * sum / people.Count + 0.4 * least - off / people.Count + Math.Clamp(((t.Score ?? 6) - 6.5) / 3.5, -1, 1) * 0.35 + (t.Show ? 0 : 0.05);
        }

        // One at a time, each a little different from the ones before, and a series only from where somebody is in it.
        var used = new Dictionary<string, int>();
        var picks = new List<GroupPick>();
        var series = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var left = scored.OrderByDescending(s => s.Value).ThenBy(s => s.Key, StringComparer.Ordinal).Take(max * 8).Select(s => (Title: byId[s.Key], Score: s.Value)).ToList();
        var films = library.SelectMany(t => t.Collections.Select(c => (c, t))).GroupBy(x => x.c, x => x.t, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() is > 1 and <= 12).ToDictionary(g => g.Key, g => g.OrderBy(t => t.Year ?? int.MaxValue).ToList(), StringComparer.OrdinalIgnoreCase);
        series.UnionWith((skip ?? new HashSet<string>()).Where(byId.ContainsKey).SelectMany(id => byId[id].Collections).Where(films.ContainsKey));
        while (picks.Count < max && left.Count > 0)
        {
            var at = 0;
            var best = double.MinValue;
            for (var i = 0; i < left.Count; i++)
            {
                var s = left[i].Score - (picks.Count == 0 ? 0 : 0.35 * picks.Max(p => like.Of(p.Title, left[i].Title)));
                if (s > best)
                {
                    (best, at) = (s, i);
                }
            }
            var t = left[at].Title;
            left.RemoveAt(at);
            if (t.Collections.Any(series.Contains))
            {
                continue;
            }
            if (t.Collections.FirstOrDefault(films.ContainsKey) is { } c && films[c].FirstOrDefault(f => scored.ContainsKey(f.Id)) is { } first)
            {
                t = first;
            }
            if (picks.Any(p => p.Title.Id == t.Id))
            {
                continue;
            }
            series.UnionWith(t.Collections.Where(films.ContainsKey));
            picks.Add(new(t, Why(like, byId, t, people, used)));
        }

        // Loved by everyone, as far as the one who asks may know.
        var again = people.Count < 2 ? [] : people[0].Ratings.Keys.Where(id => byId.ContainsKey(id) && people.All(p => p.Open.Contains(id) && p.Ratings.GetValueOrDefault(id) >= Loved))
            .OrderByDescending(id => people.Sum(p => p.Ratings[id])).ThenBy(id => byId[id].Name, StringComparer.CurrentCultureIgnoreCase).Take(12).Select(id => new GroupPick(byId[id], null)).ToList();
        return new(picks, again);
    }

    /// <summary>How they'd probably like it, -1 to 1. Near 0 when nothing they know is like it.</summary>
    private static double Guess(Likeness like, PickTitle t, List<(PickTitle Title, double Weight)> known)
    {
        double sum = 0, all = 0.6;
        foreach (var (title, weight) in known)
        {
            var s = title.Id == t.Id ? 0 : like.Of(t, title);
            sum += s * s * weight;
            all += s * s;
        }
        return sum / all;
    }

    private static PickWhy? Why(Likeness like, Dictionary<string, PickTitle> byId, PickTitle t, IReadOnlyList<PickPerson> people, Dictionary<string, int> used)
    {
        int Points(PickPerson p, string id) => p.Open.Contains(id) ? p.Ratings.GetValueOrDefault(id) : 0;
        var me = people[0];
        if (people.Where(p => Points(p, t.Id) >= Loved).Select(p => p.Id).ToList() is { Count: > 0 } fans)
        {
            return new("loved", fans, []);
        }
        // The same title isn't the reason for everything.
        PickTitle? Near(Func<string, bool> counts, IEnumerable<string> from, double least) => from.Where(id => id != t.Id && byId.ContainsKey(id) && counts(id))
            .Select(id => (Title: byId[id], Is: like.Of(t, byId[id]))).Where(x => x.Is >= least)
            .OrderByDescending(x => x.Is - 0.08 * used.GetValueOrDefault(x.Title.Id)).ThenBy(x => x.Title.Id, StringComparer.Ordinal).Select(x => x.Title).FirstOrDefault();
        PickWhy Say(string kind, IReadOnlyList<string> who, params PickTitle[] titles)
        {
            foreach (var x in titles)
            {
                used[x.Id] = used.GetValueOrDefault(x.Id) + 1;
            }
            return new(kind, who, titles.Select(x => x.Name).ToList());
        }
        if (people.Count > 1 && Near(id => people.All(p => Points(p, id) >= Liked), me.Ratings.Keys, Close) is { } shared)
        {
            return Say("all", [], shared);
        }
        var mine = Near(id => Points(me, id) >= Liked, me.Ratings.Keys, Close);
        var (other, theirs) = people.Skip(1).Select(p => (p, Near(id => Points(p, id) >= Liked, p.Ratings.Keys, Close))).FirstOrDefault(x => x.Item2 != null);
        if (mine != null && theirs != null && mine.Id != theirs.Id)
        {
            return Say("each", [me.Id, other.Id], mine, theirs);
        }
        return me.Listed.Contains(t.Id) ? new("listed", [], [])
            : mine != null ? Say("liked", [me.Id], mine)
            : theirs != null ? Say("liked", [other.Id], theirs)
            : t.Score >= 7.5 ? new("rated", [], []) : null;
    }

    /// <summary>How much two titles are alike, 0 to 1. A rare genre in common says more than Drama does.</summary>
    private sealed class Likeness
    {
        private readonly Dictionary<string, double> _worth;

        public Likeness(IReadOnlyCollection<PickTitle> all) =>
            _worth = all.SelectMany(t => t.Genres.Distinct(StringComparer.OrdinalIgnoreCase)).GroupBy(g => g, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => 0.4 + Math.Log(1.0 + all.Count / (double)g.Count()), StringComparer.OrdinalIgnoreCase);

        public double Of(PickTitle a, PickTitle b)
        {
            double both = 0, any = 0;
            foreach (var g in a.Genres)
            {
                var w = _worth.GetValueOrDefault(g, 1);
                any += w;
                both += Has(b.Genres, g) ? w : 0;
            }
            foreach (var g in b.Genres)
            {
                any += Has(a.Genres, g) ? 0 : _worth.GetValueOrDefault(g, 1);
            }
            var s = any > 0 ? 0.65 * both / any : 0;
            s += Common(a.Directors, b.Directors) ? 0.25 : 0;
            s += Common(a.Collections, b.Collections) ? 0.3 : 0;
            s += s > 0 && a.Show == b.Show ? 0.08 : 0;
            s += s > 0 && a.Year is { } y && b.Year is { } z ? 0.1 * Math.Max(0, 1 - Math.Abs(y - z) / 15.0) : 0;
            s = a.Anime && b.Anime ? s + 0.15 : a.Anime != b.Anime ? s * 0.7 : s;
            return Math.Min(1, s);
        }

        private static bool Common(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            foreach (var x in a)
            {
                if (Has(b, x))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool Has(IReadOnlyList<string> list, string x)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], x, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
