using System.Globalization;

namespace Lightcone.Host.Library;

/// <summary>
/// A large made-up library for the UI benchmark (<c>--ui-bench</c>): thousands of movies and
/// shows with episodes, a server-side watched state and resume points spread over them, and
/// poster URLs on a local test server. Deterministic, so before / after runs see the same library.
/// Never shown to users.
/// </summary>
public sealed class SyntheticSource : IMediaSource
{
    public const string SourceId = "synthetic";

    public string Id => SourceId;
    public string Name => "Benchmark library";
    public string Type => "Demo";

    public IReadOnlyList<MediaItem> Items { get; }

    private readonly HashSet<string> _watched = new();
    private readonly Dictionary<string, Progress> _progress = new();

    private static readonly string[] Words =
    [
        "Silver", "Midnight", "Harbor", "Signal", "Glass", "Paper", "Northern", "Lantern", "Echo", "Velvet", "Iron", "Last",
        "Hidden", "Burning", "Quiet", "Electric", "Hollow", "Golden", "Broken", "Distant", "Crimson", "Frozen", "Wild", "Lost",
    ];

    private static readonly string[] Nouns =
    [
        "Orbit", "Tide", "Static", "Frontier", "Garden", "Archive", "Station", "Horizon", "Engine", "Letters", "Mirror", "Kingdom",
        "Shore", "Protocol", "Summer", "Circuit", "Empire", "Witness", "Carnival", "Voyage", "Signal", "Harvest", "Matinee", "City",
    ];

    private static readonly string[] Genres = ["Drama", "Thriller", "Sci-Fi", "Comedy", "Horror", "Documentary", "Family", "Romance", "Action", "Animation"];

    /// <param name="posterBase">Poster URLs are <c>{posterBase}/{n}.jpg</c>; null for no posters.</param>
    public SyntheticSource(int movies, int shows, int episodesPerShow, string? posterBase, int posterVariety = 400)
    {
        var rnd = new Random(1234);
        var t0 = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
        var items = new List<MediaItem>(movies + shows * (episodesPerShow + 1));
        string Poster(int n) => posterBase == null ? null! : $"{posterBase}/{n % posterVariety}.jpg";
        string Title(int i) =>
            $"{Words[rnd.Next(Words.Length)]} {Nouns[rnd.Next(Nouns.Length)]}" + (i % 7 == 0 ? $" {(i % 5) + 2}" : i % 11 == 0 ? $": Part {i % 3 + 1}" : "");
        for (var i = 0; i < movies; i++)
        {
            var year = 1960 + rnd.Next(67);
            var genre = Genres[rnd.Next(Genres.Length)];
            var id = $"{SourceId}:movie:{i}";
            items.Add(new MediaItem
            {
                Id = id,
                Title = Title(i),
                Kind = MediaKind.Movie,
                Year = year,
                Subtitle = $"{year} · {genre}",
                Genres = [genre],
                Directors = [$"Director {rnd.Next(movies / 6 + 1)}"],
                Duration = (80 + rnd.Next(80)) * 60,
                Added = t0.AddMinutes(-i * 97),
                SourceId = SourceId,
                SourceName = Name,
                PlayUrl = "av://lavfi:testsrc2=size=640x360:rate=24",
                PosterUrl = posterBase == null ? null : Poster(i),
                Guid = $"synthetic://movie/{i}",
            });
            if (rnd.Next(4) == 0)
            {
                _watched.Add(id);
            }
            else if (rnd.Next(25) == 0)
            {
                _progress[id] = new Progress(600 + rnd.Next(3000), null, t0.AddHours(-rnd.Next(500)));
            }
        }
        for (var s = 0; s < shows; s++)
        {
            var showId = $"{SourceId}:show:{s}";
            var title = Title(s + 100000);
            var year = 1990 + rnd.Next(37);
            var genre = Genres[rnd.Next(Genres.Length)];
            items.Add(new MediaItem
            {
                Id = showId,
                Title = title,
                Kind = MediaKind.Show,
                Year = year,
                Subtitle = $"{year} · {genre}",
                Genres = [genre],
                Added = t0.AddMinutes(-s * 331),
                SourceId = SourceId,
                SourceName = Name,
                PosterUrl = posterBase == null ? null : Poster(s + 7),
                Guid = $"synthetic://show/{s}",
            });
            var seen = rnd.Next(3) == 0 ? rnd.Next(episodesPerShow + 1) : 0;
            for (var e = 0; e < episodesPerShow; e++)
            {
                var season = e / 10 + 1;
                var epId = $"{SourceId}:ep:{s}:{e}";
                items.Add(new MediaItem
                {
                    Id = epId,
                    Title = $"Episode {e % 10 + 1}",
                    Kind = MediaKind.Episode,
                    Subtitle = string.Create(CultureInfo.InvariantCulture, $"S{season} · E{e % 10 + 1}"),
                    ParentId = showId,
                    ParentTitle = title,
                    Season = season,
                    Index = e % 10 + 1,
                    Duration = 42 * 60,
                    Added = t0.AddMinutes(-s * 331 - e),
                    SourceId = SourceId,
                    SourceName = Name,
                    PlayUrl = "av://lavfi:testsrc2=size=640x360:rate=24",
                });
                if (e < seen)
                {
                    _watched.Add(epId);
                }
            }
        }
        Items = items;
    }

    public Progress? ServerProgress(string itemId) => _progress.GetValueOrDefault(itemId);

    public bool? ServerWatched(string itemId) => _watched.Contains(itemId);
}
