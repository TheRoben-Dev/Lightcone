using System.Globalization;

namespace Lightcone.Host.Library;

/// <summary>
/// Festival nights: small themed programmes made from the library ("80s night", "Ada Lindqvist
/// retrospective", "Swedish cinema", "Midnight horror"), three films each, unwatched ones first,
/// played back to back. They change once a week so Home doesn't reshuffle on every visit.
/// </summary>
public sealed partial class MediaLibrary
{
    public const string FestivalPrefix = "collection:festival:";

    private bool _festivals = true;

    public bool Festivals
    {
        get => _festivals;
        set
        {
            if (_festivals != value)
            {
                _festivals = value;
                OnSourceChanged();
            }
        }
    }

    public static bool IsFestival(string id) => id.StartsWith(FestivalPrefix, StringComparison.Ordinal);

    /// <summary>"decade", "director", "country" or "genre" for a festival id (drives its poster).</summary>
    public static string FestivalKind(string id) => IsFestival(id) ? id[FestivalPrefix.Length..].Split(':')[0] : "";

    /// <summary>This week's festivals, for Home.</summary>
    public IReadOnlyList<MediaItem> FestivalNights() => Collections().Where(c => IsFestival(c.Id)).ToList();

    /// <summary>Changes every Monday.</summary>
    public static int FestivalSeed(DateTime now) => ISOWeek.GetYear(now) * 100 + ISOWeek.GetWeekOfYear(now);

    private static readonly Dictionary<string, string> Adjectives = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Sweden"] = "Swedish", ["Denmark"] = "Danish", ["Norway"] = "Norwegian", ["Finland"] = "Finnish", ["Iceland"] = "Icelandic",
        ["France"] = "French", ["Germany"] = "German", ["Italy"] = "Italian", ["Spain"] = "Spanish", ["Japan"] = "Japanese",
        ["South Korea"] = "Korean", ["Korea"] = "Korean", ["Korea, Republic of"] = "Korean", ["China"] = "Chinese", ["Hong Kong"] = "Hong Kong",
        ["India"] = "Indian", ["United Kingdom"] = "British", ["UK"] = "British", ["Ireland"] = "Irish", ["Mexico"] = "Mexican",
        ["Brazil"] = "Brazilian", ["Poland"] = "Polish", ["Russia"] = "Russian", ["Australia"] = "Australian", ["Canada"] = "Canadian",
        ["New Zealand"] = "New Zealand", ["Netherlands"] = "Dutch", ["Belgium"] = "Belgian", ["Iran"] = "Iranian", ["Argentina"] = "Argentine",
        ["United States of America"] = "American", ["United States"] = "American", ["USA"] = "American", ["Taiwan"] = "Taiwanese", ["Thailand"] = "Thai",
    };

    private static string GenreNight(string genre) => genre.ToLowerInvariant() switch
    {
        "horror" => "Midnight horror",
        "sci-fi" or "science fiction" or "science-fiction" => "Sci-fi night",
        "comedy" => "Comedy club",
        "documentary" => "Documentary evening",
        "animation" => "Animation matinee",
        "family" => "Family matinee",
        "romance" => "Date night",
        "thriller" => "Thriller night",
        "action" => "Action night",
        "western" => "Western night",
        "drama" => "Drama double bill",
        _ => $"{genre} night",
    };

    private static string DecadeName(int decade) => decade is >= 1900 and < 2000 ? $"{decade % 100:00}s night" : $"{decade}s night";

    /// <summary>
    /// The week's programmes: candidates from decades, directors (3+ films), countries (3+, not the
    /// library's main one) and genres (4+); each gets three films, unwatched first. Up to
    /// <paramref name="max"/>, mixing kinds.
    /// </summary>
    internal static IReadOnlyList<(string Id, string Name, IReadOnlyList<MediaItem> Films, string Overview)> FestivalNights(
        IReadOnlyList<MediaItem> films, Func<MediaItem, bool> watched, int seed, int max = 6)
    {
        var rng = new Random(seed);
        var playable = films.Where(f => f.Kind == MediaKind.Movie && f.Playable).DistinctBy(f => f.Id).ToList();
        var byKind = new List<List<(string Id, string Name, List<MediaItem> Pool, string Overview)>>();
        void Kind(IEnumerable<(string Id, string Name, List<MediaItem> Pool, string Overview)> c) => byKind.Add(c.OrderBy(_ => rng.Next()).ToList());

        Kind(playable.Where(f => f.Year is > 1900).GroupBy(f => f.Year!.Value / 10 * 10).Where(g => g.Count() >= 3)
            .Select(g => ($"{FestivalPrefix}decade:{g.Key}", DecadeName(g.Key), g.ToList(), $"Three films from the {g.Key}s, back to back.")));
        Kind(playable.SelectMany(f => f.Directors.Select(d => (d, f))).GroupBy(x => x.d, StringComparer.CurrentCultureIgnoreCase).Where(g => g.Count() >= 3)
            .Select(g => ($"{FestivalPrefix}director:{Slug(g.Key)}", $"{g.Key} retrospective", g.Select(x => x.f).ToList(), $"An evening with the films of {g.Key}.")));
        var countries = playable.SelectMany(f => f.Countries.Select(c => (c, f))).GroupBy(x => x.c, StringComparer.OrdinalIgnoreCase).ToList();
        Kind(countries.Where(g => g.Count() >= 3 && g.Count() * 2 <= playable.Count && Adjectives.ContainsKey(g.Key))
            .Select(g => ($"{FestivalPrefix}country:{Slug(g.Key)}", $"{Adjectives[g.Key]} cinema", g.Select(x => x.f).ToList(), $"A night of {Adjectives[g.Key]} film.")));
        Kind(playable.SelectMany(f => f.Genres.Select(g => (g, f))).GroupBy(x => x.g, StringComparer.CurrentCultureIgnoreCase).Where(g => g.Count() >= 4)
            .Select(g => ($"{FestivalPrefix}genre:{Slug(g.Key)}", GenreNight(g.Key), g.Select(x => x.f).ToList(), $"Three {g.Key.ToLowerInvariant()} films, picked for one night.")));

        var result = new List<(string, string, IReadOnlyList<MediaItem>, string)>();
        var used = new HashSet<string>();
        for (var round = 0; result.Count < max && byKind.Any(k => k.Count > round); round++)
        {
            foreach (var list in byKind.Where(k => k.Count > round))
            {
                if (result.Count >= max)
                {
                    break;
                }
                var (id, name, pool, overview) = list[round];
                // Unwatched first (shuffled), then rewatches; a film opens at most two programmes a week.
                var pick = pool.OrderBy(f => watched(f) ? 1 : 0).ThenBy(_ => rng.Next()).Take(3).OrderBy(f => f.Year ?? 0).ToList();
                if (pick.Count < 3 || pick.All(watched) || !used.Add(pick[0].Id) && result.Count > 0 && rng.Next(2) == 0)
                {
                    continue;
                }
                var minutes = pick.Sum(f => f.Duration ?? 0) / 60;
                var length = minutes >= 60 ? $"{(int)(minutes / 60)} h {(int)(minutes % 60)} min" : $"{(int)minutes} min";
                result.Add((id, name, pick, $"{overview} {pick.Count} films, {length}."));
            }
        }
        return result;
    }
}
