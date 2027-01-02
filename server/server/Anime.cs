using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

public sealed record AnimeChoiceBody(string Id, string? Audio = null, bool? SkipIntro = null, bool? SkipFiller = null);
public sealed record AnimeMoveBody(string Id, bool Anime);

public sealed record AiringDto(string Date, int Season, int Episode, bool Last);

/// <summary>Where a film fits in its series.</summary>
/// <param name="After">Watch it after this season; null when it can go anywhere.</param>
/// <param name="Episode">For shows numbered straight through: the episode that was on when it came out.</param>
/// <param name="Left">Episodes to go before it's time.</param>
public sealed record AnimeFitDto(string ShowId, int? After, int? Episode, int Left);

/// <summary>A library title with what the Anime page adds to it.</summary>
/// <param name="Season">When it premiered: "2023-4" is autumn 2023, "2023" a year without a known date.</param>
public sealed record AnimeDto(ItemDto Item, string? Romaji, string? Japanese, string? Studio, string? Season, IReadOnlyList<string> Genres,
    bool Airing, IReadOnlyList<AiringDto> Dates, bool? Subbed, bool? Dubbed, bool PartlyDubbed, bool Started, AnimeFitDto? Fit);

/// <summary>A season or film in watch order.</summary>
/// <param name="Id">The library's film, or the season's episode to play; null when Lightcone doesn't have it.</param>
/// <param name="Request">What to ask for when it's missing ("tmdb:movie:1").</param>
public sealed record AnimeStepDto(string Kind, string Title, int? Season, int? Year, string? Date, int? Episodes, string? Duration, string? Poster,
    string? Id, bool Owned, bool Watched, bool Started, bool Next, bool Released, int? Episode, string? Request, bool Requested);

public sealed record AnimeArcDto(string? Name, int First, int Last);
public sealed record AnimeEpisodeDto(int N, string Title, string? Id, bool Filler, bool Watched);

/// <summary>
/// The Anime category: which titles belong in it, and what makes it more than a shelf (Japanese titles,
/// studios, seasons, what airs this week, films placed in their series, story arcs and filler).
/// </summary>
public sealed class Anime(AnimeLists lists, Tmdb tmdb, Discover discover, string? cacheDir = null)
{
    internal sealed record SeasonInfo(int Number, string Name, DateTime? Aired, int Episodes, string? Poster);

    internal sealed record Info(string? Japanese, string? Studio, DateTime? Aired, IReadOnlyList<string> Genres, bool Airing,
        IReadOnlyList<AiringDto> Dates, IReadOnlyList<SeasonInfo> Seasons)
    {
        public static readonly Info None = new(null, null, null, [], false, [], []);
    }

    /// <summary>One person's anime, worked out again when their library or the lists change.</summary>
    private sealed class View
    {
        public required int Library { get; init; }
        public required int Lists { get; init; }
        public required IReadOnlyList<MediaItem> Titles { get; init; }
        public required IReadOnlyDictionary<int, MediaItem> Shows { get; init; }
        public required ILookup<int, MediaItem> Films { get; init; }
        public ConcurrentDictionary<string, Numbered?> Numbers { get; } = new();
    }

    /// <summary>A long show's guide, matched to the episodes the library has.</summary>
    private sealed record Numbered(IReadOnlyList<GuideEpisode> Guide, IReadOnlyDictionary<string, int> ByEpisode, IReadOnlySet<int> Filler);

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<MediaLibrary, View> _views = new();

    // ---------------- which titles ----------------

    /// <summary>Gives one person's library its anime, and has it pass over filler where they asked for that.</summary>
    public void Attach(MediaLibrary library)
    {
        library.PassOver = e => e.ParentId is { } show && library.Lists.TrackChoice(show) is { SkipFiller: true } && IsFiller(library, e);
        library.Anime = lists.IsAnime;
        library.NotifyChanged();
    }

    private bool IsFiller(MediaLibrary library, MediaItem episode) =>
        library.Find(episode.ParentId!) is { } show && NumbersOf(library, show) is { } n && n.ByEpisode.TryGetValue(episode.Id, out var at) && n.Filler.Contains(at);

    private View ViewOf(MediaLibrary library)
    {
        var (version, listed) = (library.Version, lists.Version);
        if (_views.TryGetValue(library, out var v) && v.Library == version && v.Lists == listed)
        {
            return v;
        }
        var titles = library.All.Where(i => i.Kind is MediaKind.Movie or MediaKind.Show && !i.NotInLibrary && lists.IsAnime(i)).DistinctBy(i => i.Id).ToList();
        var shows = new Dictionary<int, MediaItem>();
        var films = new List<(int Series, MediaItem Film)>();
        foreach (var i in titles)
        {
            if (SeriesOf(i) is not { } series)
            {
                continue;
            }
            if (i.Kind == MediaKind.Show)
            {
                shows.TryAdd(series, i);
            }
            else
            {
                films.Add((series, i));
            }
        }
        v = new View { Library = version, Lists = listed, Titles = titles, Shows = shows, Films = films.ToLookup(f => f.Series, f => f.Film) };
        _views.AddOrUpdate(library, v);
        return v;
    }

    private IReadOnlyList<AnimeEntry> EntriesOf(MediaItem item) => lists.Entries(item, discover.Index.TmdbIdOf(item));

    private int? SeriesOf(MediaItem item) => EntriesOf(item).Select(e => e.Tvdb).FirstOrDefault(t => t != null) ?? (item.Kind == MediaKind.Show ? AnimeLists.Number(item.TvdbId) : null);

    private int? TmdbIdOf(MediaItem item) => discover.Index.TmdbIdOf(item)
        ?? (item.Kind == MediaKind.Show ? EntriesOf(item).Where(e => e.Season != 0).Select(e => e.TmdbShow).FirstOrDefault(t => t != null) : EntriesOf(item).SelectMany(e => e.TmdbMovies).Select(m => (int?)m).FirstOrDefault());

    private string? RomajiOf(MediaItem item)
    {
        var all = EntriesOf(item);
        return item.Kind == MediaKind.Movie
            ? all.Select(e => e.Name).FirstOrDefault()
            : (all.Where(e => e.Season is null or 1).OrderBy(e => e.Offset).ThenBy(e => e.Id).FirstOrDefault() ?? all.FirstOrDefault(e => e.Season != 0))?.Name;
    }

    private Numbered? NumbersOf(MediaLibrary library, MediaItem show) => ViewOf(library).Numbers.GetOrAdd(show.Id, _ =>
    {
        if (lists.Guide(SeriesOf(show)) is not { } guide)
        {
            return null;
        }
        var filler = guide.Where(g => g.Filler).Select(g => g.Number).ToHashSet();
        // Short shows without filler have nothing to gain from it.
        return (guide.Count >= 100 || filler.Count > 0) && AnimeNumbers.Match(library.Children(show.Id), guide) is { } numbers ? new Numbered(guide, numbers, filler) : null;
    });

    // ---------------- details from TMDB and the media server ----------------

    private sealed record Kept(Info Info, DateTime Until);

    private readonly ConcurrentDictionary<string, Kept> _info = new();
    private ConcurrentDictionary<string, Heard>? _heardNow;
    private readonly object _saving = new();

    /// <summary>The languages in each file looked at, kept on disk so the page can sort by them at once after a restart.</summary>
    private ConcurrentDictionary<string, Heard> _heard
    {
        get
        {
            if (_heardNow == null)
            {
                lock (_saving)
                {
                    _heardNow ??= LoadHeard();
                }
            }
            return _heardNow;
        }
    }

    private readonly ConcurrentDictionary<string, byte> _asking = new();
    private readonly SemaphoreSlim _slots = new(6);
    private int _asked;

    /// <summary>Films (by list entry) the database had no answer for, and when to ask again.</summary>
    private readonly ConcurrentDictionary<int, DateTime> _silent = new();

    private static string InfoKey(MediaKind kind, int id) => $"{(kind == MediaKind.Show ? "tv" : "movie")}/{id}";

    /// <summary>What's known so far; anything missing or old is fetched behind the page.</summary>
    private Info InfoOf(MediaItem item)
    {
        if (TmdbIdOf(item) is not { } id)
        {
            return Info.None;
        }
        var key = InfoKey(item.Kind, id);
        var kept = _info.GetValueOrDefault(key);
        if (tmdb.Ready && (kept == null || kept.Until < DateTime.UtcNow))
        {
            Behind(key, ct => FetchAsync(item.Kind, id, ct));
        }
        return kept?.Info ?? Info.None;
    }

    private void Behind(string key, Func<CancellationToken, Task> work)
    {
        if (!_asking.TryAdd(key, 0))
        {
            return;
        }
        Interlocked.Increment(ref _asked);
        _ = Task.Run(async () =>
        {
            await _slots.WaitAsync();
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                await work(cts.Token);
            }
            catch (Exception e)
            {
                AppLog.Warn($"anime: {key}: {e.GetType().Name}: {e.Message}");
            }
            finally
            {
                _asking.TryRemove(key, out _);
                _slots.Release();
            }
        });
    }

    private async Task<Info> FetchAsync(MediaKind kind, int id, CancellationToken ct)
    {
        var key = InfoKey(kind, id);
        if (_info.GetValueOrDefault(key) is { } have && have.Until > DateTime.UtcNow)
        {
            return have.Info;
        }
        try
        {
            var info = Read(await RawAsync(kind, id, ct), kind);
            _info[key] = new Kept(info, DateTime.UtcNow.AddHours(12));
            return info;
        }
        catch (Exception e) when (e is TmdbException or OperationCanceledException)
        {
            // Asked again later, not on every page.
            _info[key] = new Kept(_info.GetValueOrDefault(key)?.Info ?? Info.None, DateTime.UtcNow.AddMinutes(10));
            return _info[key].Info;
        }
    }

    // What airs changes by the day; the rest hardly ever.
    private Task<JsonElement> RawAsync(MediaKind kind, int id, CancellationToken ct) =>
        tmdb.GetAsync($"/3/{InfoKey(kind, id)}", kind == MediaKind.Show ? TimeSpan.FromHours(12) : TimeSpan.FromDays(14), ct, ("append_to_response", "keywords"));

    private static DateTime? Date(string? s) =>
        DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private static string? Day(DateTime? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static Info Read(JsonElement d, MediaKind kind)
    {
        var show = kind == MediaKind.Show;
        var dates = new List<AiringDto>();
        foreach (var name in new[] { "last_episode_to_air", "next_episode_to_air" })
        {
            if (d.TryGetProperty(name, out var e) && Date(Tmdb.Str(e, "air_date")) is { } day)
            {
                dates.Add(new AiringDto(Day(day)!, Tmdb.Int(e, "season_number") ?? 0, Tmdb.Int(e, "episode_number") ?? 0, Tmdb.Str(e, "episode_type") == "finale"));
            }
        }
        var next = d.TryGetProperty("next_episode_to_air", out var n) && n.ValueKind == JsonValueKind.Object;
        var words = d.TryGetProperty("keywords", out var k) ? Tmdb.List(k, show ? "results" : "keywords").Select(x => Tmdb.Str(x, "name")).OfType<string>().ToList() : [];
        return new Info(
            Tmdb.Str(d, "original_language") == "ja" ? Tmdb.Str(d, show ? "original_name" : "original_title") : null,
            AnimeStudios.Pick(Tmdb.List(d, "production_companies").Select(c => Tmdb.Str(c, "name")).OfType<string>()),
            Date(Tmdb.Str(d, show ? "first_air_date" : "release_date")),
            AnimeGenres.FromKeywords(words), next, dates,
            Tmdb.List(d, "seasons").Where(s => Tmdb.Int(s, "season_number") is > 0).Select(s => new SeasonInfo(
                Tmdb.Int(s, "season_number")!.Value, Tmdb.Str(s, "name") ?? "", Date(Tmdb.Str(s, "air_date")), Tmdb.Int(s, "episode_count") ?? 0, Tmdb.Image(Tmdb.Str(s, "poster_path"), "w342"))).ToList());
    }

    private sealed record Heard(TrackLanguages? Tracks, DateTime Until);

    private ConcurrentDictionary<string, Heard> LoadHeard()
    {
        try
        {
            if (cacheDir != null && File.Exists(HeardFile) && JsonSerializer.Deserialize<Dictionary<string, Heard>>(File.ReadAllText(HeardFile), Json.Options) is { } kept)
            {
                return new(kept);
            }
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            AppLog.Warn($"anime: languages file unreadable: {e.Message}");
        }
        return new();
    }

    private string HeardFile => Path.Combine(cacheDir!, "anime", "languages.json");

    private void SaveHeard()
    {
        if (cacheDir == null)
        {
            return;
        }
        lock (_saving)
        {
            try
            {
                Json.Save(HeardFile, _heard.ToDictionary(h => h.Key, h => h.Value));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn($"anime: languages not saved: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Whether it's here in Japanese with subtitles, and whether it's here dubbed. Null: not known (yet).
    /// A series is judged by the first and last episode of each season, as a dub often comes later or stops partway.
    /// </summary>
    private (bool? Subbed, bool? Dubbed, bool PartlyDubbed) VersionsOf(MediaLibrary library, MediaItem item)
    {
        IReadOnlyList<MediaItem> files = item.Kind == MediaKind.Movie ? [item] : Sample(library.Children(item.Id));
        var known = new List<TrackLanguages>();
        foreach (var file in files)
        {
            var have = _heard.GetValueOrDefault(file.Id);
            if (file.Playable && (have == null || have.Until < DateTime.UtcNow) && library.Sources.FirstOrDefault(s => s.Id == file.SourceId) is { Online: true } source)
            {
                Behind("languages " + file.Id, async ct =>
                {
                    try
                    {
                        _heard[file.Id] = new(await source.LanguagesAsync(file, ct), DateTime.UtcNow.AddDays(3));
                    }
                    catch (Exception)
                    {
                        // What was known stays.
                        _heard[file.Id] = new(have?.Tracks, DateTime.UtcNow.AddMinutes(10));
                        throw;
                    }
                    finally
                    {
                        if (_asking.Count <= 1)
                        {
                            SaveHeard();
                        }
                    }
                });
            }
            if (have?.Tracks is { } tracks)
            {
                known.Add(tracks);
            }
        }
        return AnimeTracks.Versions(known);
    }

    /// <summary>The episodes that speak for a series: each season's first and last, of eight seasons at most.</summary>
    internal static IReadOnlyList<MediaItem> Sample(IReadOnlyList<MediaItem> episodes)
    {
        var playable = episodes.Where(e => e.Playable).ToList();
        // Specials only count when there is nothing else.
        var regular = playable.Where(e => e.Season != 0).ToList();
        var seasons = (regular.Count > 0 ? regular : playable).GroupBy(e => e.Season ?? 1).OrderBy(g => g.Key).Select(g => g.OrderBy(e => e.Index).ToList()).ToList();
        var some = seasons.Count > 8 ? seasons.Take(4).Concat(seasons.TakeLast(4)) : seasons;
        return some.SelectMany(s => new[] { s[0], s[^1] }).DistinctBy(e => e.Id).ToList();
    }

    // ---------------- the page ----------------

    /// <summary>"2023-4": the season something premiered in. The first week or so of a season often starts before it.</summary>
    internal static string? SeasonOf(DateTime? aired, int? year) =>
        aired is { } d ? $"{d.AddDays(10).Year}-{(d.AddDays(10).Month - 1) / 3 + 1}" : year?.ToString(CultureInfo.InvariantCulture);

    private static IReadOnlyList<MediaItem> Regular(MediaLibrary library, MediaItem show) =>
        library.Children(show.Id).Where(e => e.Playable && e.Season != 0).ToList();

    private AnimeFitDto? FitOf(MediaLibrary library, View view, MediaItem film, Info info)
    {
        if (SeriesOf(film) is not { } series || !view.Shows.TryGetValue(series, out var show))
        {
            return null;
        }
        var out_ = film.Aired ?? info.Aired;
        var episodes = Regular(library, show);
        if (NumbersOf(library, show) is { } long_)
        {
            var at = out_ == null ? null : long_.Guide.LastOrDefault(g => g.Aired <= out_)?.Number;
            var before = at == null ? 0 : episodes.Count(e => long_.ByEpisode.TryGetValue(e.Id, out var n) && n <= at && !library.IsWatched(e) && library.PassOver?.Invoke(e) != true);
            return new AnimeFitDto(show.Id, null, at, before);
        }
        var starts = Starts(episodes, InfoOf(show));
        int? after = null;
        foreach (var (season, start) in starts)
        {
            if (out_ != null ? start <= out_ : film.Year is { } y && start.Year <= y)
            {
                after = after is { } a ? Math.Max(a, season) : season;
            }
        }
        var left = after == null ? 0 : episodes.Count(e => (e.Season ?? 1) <= after && !library.IsWatched(e));
        return new AnimeFitDto(show.Id, after, null, left);
    }

    /// <summary>The seasons the library has, with the day each began.</summary>
    private static IReadOnlyList<(int Season, DateTime Start)> Starts(IReadOnlyList<MediaItem> episodes, Info info)
    {
        var seasons = episodes.GroupBy(e => e.Season ?? 1).OrderBy(g => g.Key).ToList();
        var same = SameNumbers(seasons.ToDictionary(g => g.Key, g => g.Count()), info);
        return seasons.Select(g => (g.Key, Start: g.Where(e => e.Aired != null).Min(e => e.Aired) ?? (same ? info.Seasons.First(s => s.Number == g.Key).Aired : null)))
            .Where(x => x.Start != null).Select(x => (x.Key, x.Start!.Value)).ToList();
    }

    /// <summary>TMDB's seasons are the library's: anime is often cut up differently.</summary>
    private static bool SameNumbers(IReadOnlyDictionary<int, int> owned, Info info) =>
        owned.All(o => info.Seasons.Any(s => s.Number == o.Key && s.Episodes >= o.Value));

    private object Page()
    {
        var library = Cur.Host.Library;
        var view = ViewOf(library);
        var asked = Volatile.Read(ref _asked);
        var items = view.Titles.Select(i =>
        {
            var info = InfoOf(i);
            var movie = i.Kind == MediaKind.Movie;
            var aired = i.Aired ?? info.Aired;
            var (subbed, dubbed, partly) = VersionsOf(library, i);
            return new AnimeDto(Cur.Map.Item(i), RomajiOf(i), info.Japanese, info.Studio, movie ? null : SeasonOf(aired, i.Year), AnimeGenres.Of(i.Genres, info.Genres),
                info.Airing, info.Dates, subbed, dubbed, partly,
                movie ? library.PositionOf(i) != null : library.Children(i.Id).Any(e => library.IsWatched(e) || library.PositionOf(e) != null),
                movie ? FitOf(library, view, i, info) : null);
        }).ToList();
        var mine = view.Titles.Select(i => i.Id).ToHashSet();
        bool Mine(MediaItem i) => mine.Contains(i.Kind == MediaKind.Episode ? i.ParentId ?? "" : i.Id);
        var started = library.InProgress().Where(Mine).Where(library.OnContinue).ToList();
        return new
        {
            items,
            resume = Cur.Map.Continue(started.Take(1)),
            upNext = Cur.Map.Continue(started.Skip(1).Concat(library.UpNext().Where(Mine).Where(library.OnContinue)).DistinctBy(i => i.Id).Take(20)),
            collections = Cur.Map.Items(library.AnimeCollections()),
            // Still being looked up: the page asks again in a moment.
            filling = !lists.Ready && items.Count == 0 || !_asking.IsEmpty || Volatile.Read(ref _asked) != asked,
            database = tmdb.Ready,
        };
    }

    // ---------------- one title ----------------

    private async Task<object?> TitleAsync(MediaItem item, CancellationToken ct)
    {
        var library = Cur.Host.Library;
        if (!library.IsAnime(item))
        {
            return null;
        }
        var view = ViewOf(library);
        var info = tmdb.Ready && TmdbIdOf(item) is { } id ? await FetchAsync(item.Kind, id, ct) : Info.None;
        var show = item.Kind == MediaKind.Show ? item : SeriesOf(item) is { } series ? view.Shows.GetValueOrDefault(series) : null;
        var numbers = show == null ? null : NumbersOf(library, show);
        var choice = library.Lists.TrackChoice(item.Id);
        var (subbed, dubbed, partly) = VersionsOf(library, item);
        var owned = new Dictionary<int, MediaItem>();
        if (item.Kind == MediaKind.Show && numbers != null)
        {
            foreach (var e in library.Children(show!.Id))
            {
                if (numbers.ByEpisode.TryGetValue(e.Id, out var n))
                {
                    owned.TryAdd(n, e);
                }
            }
        }
        return new
        {
            showId = show?.Id,
            romaji = RomajiOf(item),
            japanese = info.Japanese,
            studio = info.Studio,
            airing = info.Dates.LastOrDefault(d => info.Airing),
            subbed,
            dubbed,
            partlyDubbed = partly,
            audio = AnimeTracks.Style(choice?.Audio, Cur.Host.Settings.AnimeAudio),
            skipIntro = choice?.SkipIntro,
            skipFiller = choice?.SkipFiller ?? false,
            order = await OrderAsync(library, view, item, show, numbers, ct),
            arcs = owned.Count == 0 ? null : AnimeNumbers.Arcs(numbers!.Guide).Select(a => new AnimeArcDto(a.Name, a.First, a.Last)),
            episodes = owned.Count == 0 ? null : numbers!.Guide.Select(g => owned.GetValueOrDefault(g.Number) is { } e
                ? new AnimeEpisodeDto(g.Number, e.Title, e.Playable ? e.Id : null, g.Filler, library.IsWatched(e))
                : new AnimeEpisodeDto(g.Number, g.Title, null, g.Filler, false)),
            // Episodes that came after the guide was last written.
            newer = item.Kind == MediaKind.Show && numbers != null ? library.Children(item.Id).Count(e => e.Playable && e.Season != 0 && !numbers.ByEpisode.ContainsKey(e.Id)) : 0,
        };
    }

    private sealed record Step(AnimeStepDto Dto, DateTime? Out, int Rank);

    /// <summary>Seasons and films of a series in the order they came out, the ones Lightcone lacks among them.</summary>
    private async Task<IReadOnlyList<AnimeStepDto>> OrderAsync(MediaLibrary library, View view, MediaItem item, MediaItem? show, Numbered? numbers, CancellationToken ct)
    {
        if (SeriesOf(item) is not { } series)
        {
            return [];
        }
        var entries = lists.Series(series);
        var steps = new List<Step>();
        var today = DateTime.UtcNow.Date;

        // Seasons. A show with story arcs is one long run instead, with only its films placed in it.
        var showId = show != null ? TmdbIdOf(show) : entries.Where(e => e.Season != 0).Select(e => e.TmdbShow).FirstOrDefault(t => t != null);
        var about = tmdb.Ready && showId is { } sid ? await FetchAsync(MediaKind.Show, sid, ct) : Info.None;
        if (numbers == null)
        {
            var seasons = show == null ? [] : library.Seasons(show).Where(s => s.Number != 0 && s.Episodes.Any(e => e.Playable)).ToList();
            var counts = seasons.ToDictionary(s => s.Number ?? 1, s => s.Episodes.Count);
            var same = SameNumbers(counts, about);
            foreach (var s in seasons)
            {
                var number = s.Number ?? 1;
                var known = same ? about.Seasons.FirstOrDefault(x => x.Number == number) : null;
                var episodes = s.Episodes.Where(e => e.Playable).ToList();
                var began = episodes.Where(e => e.Aired != null).Min(e => e.Aired) ?? known?.Aired;
                var play = episodes.FirstOrDefault(e => library.PositionOf(e) != null && !library.IsWatched(e)) ?? episodes.FirstOrDefault(e => !library.IsWatched(e)) ?? episodes[0];
                var name = Named(s.Title) ?? Named(known?.Name) ?? show!.Title;
                steps.Add(new Step(new AnimeStepDto("season", name, number, began?.Year ?? episodes[0].Year, Day(began), episodes.Count, null,
                    Cur.Map.Season(s).Poster ?? known?.Poster ?? Cur.Map.Item(show!).Poster,
                    play.Id, true, episodes.All(library.IsWatched), episodes.Any(e => library.IsWatched(e) || library.PositionOf(e) != null), false, true, null, null, false), began, number));
            }
            var aired = about.Seasons.Where(s => s.Aired <= today).ToDictionary(s => s.Number, s => s.Episodes);
            var missing = show == null ? aired.Keys.ToList() : Discover.Compare(aired, counts);
            foreach (var s in about.Seasons.Where(s => missing.Contains(s.Number)))
            {
                steps.Add(new Step(new AnimeStepDto("season", Named(s.Name) ?? show?.Title ?? about.Japanese ?? $"Season {s.Number}", s.Number, s.Aired?.Year, Day(s.Aired), s.Episodes, null, s.Poster,
                    null, false, false, false, false, true, null, $"tmdb:tv:{showId}", discover.Requested($"tv:{showId}", s.Number)), s.Aired, s.Number));
            }
        }

        // Films the library has.
        var films = view.Films[series].ToList();
        int? During(DateTime? day) => numbers == null || day == null ? null : numbers.Guide.LastOrDefault(g => g.Aired <= day)?.Number;
        foreach (var f in films)
        {
            var day = f.Aired ?? InfoOf(f).Aired;
            steps.Add(new Step(new AnimeStepDto("movie", f.Title, null, day?.Year ?? f.Year, Day(day), null, f.DurationText, Cur.Map.Item(f).Poster, f.Id, true,
                library.IsWatched(f), library.PositionOf(f) != null, false, true, During(day), null, false), day ?? (f.Year is { } y ? new DateTime(y, 12, 31) : null), 1000));
        }

        // Films it doesn't have. Shorts, specials and films cut from the episodes are left out.
        if (tmdb.Ready)
        {
            var have = films.SelectMany(f => EntriesOf(f)).Select(e => e.Id).ToHashSet();
            var wanted = entries.Where(e => !have.Contains(e.Id) && (e.TmdbMovies.Count > 0 || e.Season == 0 && e.Imdb.Count > 0)).Take(30);
            // A slow or missing database must not hold the page: what didn't answer is asked again later.
            using var soon = CancellationTokenSource.CreateLinkedTokenSource(ct);
            soon.CancelAfter(TimeSpan.FromSeconds(5));
            var found = await Task.WhenAll(wanted.Select(async e =>
            {
                if (_silent.TryGetValue(e.Id, out var until) && until > DateTime.UtcNow)
                {
                    return null;
                }
                try
                {
                    return await MissingFilmAsync(library, e, soon.Token);
                }
                catch (Exception x) when (x is TmdbException or JsonException or OperationCanceledException && !ct.IsCancellationRequested)
                {
                    _silent[e.Id] = DateTime.UtcNow.AddMinutes(10);
                    return null;
                }
            }));
            foreach (var f in found.OfType<MissingFilm>().DistinctBy(f => f.Id))
            {
                steps.Add(new Step(new AnimeStepDto("movie", f.Title, null, f.Out?.Year, Day(f.Out), null, MediaItem.FormatDuration(f.Minutes * 60), f.Poster, null, false,
                    false, false, false, f.Out <= today, During(f.Out), $"tmdb:movie:{f.Id}", discover.Requested($"movie:{f.Id}", null)), f.Out, 1000));
            }
        }

        var ordered = steps.OrderBy(s => s.Out ?? DateTime.MaxValue).ThenBy(s => s.Rank).Select(s => s.Dto).ToList();
        var next = ordered.FindIndex(s => s.Owned && !s.Watched);
        if (next >= 0)
        {
            ordered[next] = ordered[next] with { Next = true };
        }
        return ordered;
    }

    private sealed record MissingFilm(int Id, string Title, DateTime? Out, int Minutes, string? Poster);

    private async Task<MissingFilm?> MissingFilmAsync(MediaLibrary library, AnimeEntry e, CancellationToken ct)
    {
        var id = e.TmdbMovies.Count > 0 ? e.TmdbMovies[0] : (int?)null;
        if (id == null)
        {
            var r = await tmdb.GetAsync($"/3/find/{e.Imdb[0]}", TimeSpan.FromDays(30), ct, ("external_source", "imdb_id"));
            id = Tmdb.List(r, "movie_results").Select(x => Tmdb.Int(x, "id")).FirstOrDefault(x => x != null);
        }
        if (id == null)
        {
            return null;
        }
        var d = await RawAsync(MediaKind.Movie, id.Value, ct);
        var title = Tmdb.Str(d, "title") ?? "";
        var date = Date(Tmdb.Str(d, "release_date"));
        var words = d.TryGetProperty("keywords", out var k) ? Tmdb.List(k, "keywords").Select(x => Tmdb.Str(x, "name") ?? "") : [];
        return title.Length > 0 && Tmdb.Int(d, "runtime") is { } minutes and >= 60 && !words.Any(w => w.Contains("compilation", StringComparison.OrdinalIgnoreCase) || w.Contains("recap", StringComparison.OrdinalIgnoreCase))
               && discover.Index.Find(library, MediaKind.Movie, id.Value, title, Tmdb.Str(d, "original_title"), date?.Year) == null
            ? new MissingFilm(id.Value, title, date, minutes, Tmdb.Image(Tmdb.Str(d, "poster_path"), "w342"))
            : null;
    }

    /// <summary>A season's own name ("Entertainment District Arc"), or null for "Season 3".</summary>
    internal static string? Named(string? title) =>
        title is { Length: > 0 } && !System.Text.RegularExpressions.Regex.IsMatch(title, @"^\s*(season|series|säsong|staffel|saison|part|episodes?)?\s*\d*\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? title : null;

    // ---------------- endpoints ----------------

    public void Map(WebApplication app)
    {
        app.MapGet("/api/anime", () => Results.Ok(Page()));

        app.MapGet("/api/anime/title", async (string id, CancellationToken ct) =>
            Results.Ok(Cur.Host.Library.Find(id) is { } item ? await TitleAsync(item, ct) : null));

        app.MapPost("/api/anime/choice", (AnimeChoiceBody b) =>
        {
            var library = Cur.Host.Library;
            if (library.Find(b.Id) is not { Kind: MediaKind.Movie or MediaKind.Show } item)
            {
                return Results.NotFound();
            }
            if (b.Audio is "sub" or "dub")
            {
                library.Lists.RememberTracks(item.Id, b.Audio == "sub" ? "jpn" : AnimeTracks.DubLanguage(Cur.Host.Settings), AnimeTracks.Auto, false);
            }
            if (b.SkipIntro != null || b.SkipFiller != null)
            {
                library.Lists.RememberSkips(item.Id, b.SkipIntro, b.SkipFiller);
            }
            return Results.Ok();
        });

        app.MapPost("/api/admin/anime", (AnimeMoveBody b) =>
        {
            if (Cur.Host.Library.Find(b.Id) is not { Kind: MediaKind.Movie or MediaKind.Show } item)
            {
                return Results.NotFound();
            }
            lists.Move(item, b.Anime);
            return Results.Ok();
        });
    }
}

/// <summary>Which audio and subtitles anime starts with.</summary>
public static class AnimeTracks
{
    /// <summary>Remembered as a subtitle: follow the audio, instead of a language picked by hand.</summary>
    public const string Auto = "auto";

    public static bool IsJapanese(string? language) => language != null && (language.StartsWith("ja", StringComparison.OrdinalIgnoreCase) || language.StartsWith("jp", StringComparison.OrdinalIgnoreCase));

    /// <summary>From the languages in a title's files: is it here subbed, is it here dubbed? Null when the files don't say.</summary>
    public static (bool? Subbed, bool? Dubbed, bool PartlyDubbed) Versions(IReadOnlyList<TrackLanguages> files)
    {
        static bool Unnamed(string l) => l is "und" or "zxx" or "mul" or "mis";
        // Audio that doesn't say its language but comes with subtitles is taken to be the original.
        var subbed = files.Any(f => f.Subtitles.Any(l => !IsJapanese(l)) && f.Audio.Count > 0 && (f.Audio.Any(IsJapanese) || f.Audio.All(Unnamed)));
        var dubs = files.Count(f => f.Audio.Any(l => !IsJapanese(l) && !Unnamed(l)));
        return subbed || dubs > 0 || files.Any(f => f.Audio.Any(IsJapanese)) ? (subbed, dubs > 0, dubs > 0 && dubs < files.Count) : (null, null, false);
    }

    public static string DubLanguage(AppSettings s) => s.AudioLanguages.FirstOrDefault(l => !IsJapanese(l)) ?? "en";

    /// <summary>"sub" or "dub" for a title: its own choice, else the one for all anime, else empty.</summary>
    public static string Style(string? remembered, string setting) => remembered != null ? IsJapanese(remembered) ? "sub" : "dub" : setting;

    /// <summary>The audio languages to try, best first.</summary>
    public static IReadOnlyList<string> Audio(TrackChoice? choice, AppSettings s, bool anime)
    {
        var usual = choice?.Audio is { } lang ? [lang, .. s.AudioLanguages] : s.AudioLanguages;
        return !anime ? usual
            : Style(choice?.Audio, s.AnimeAudio) switch
            {
                "sub" => ["jpn", "ja", .. usual],
                "dub" when choice?.Audio == null => [DubLanguage(s), .. usual],
                _ => usual,
            };
    }

    /// <summary>
    /// Subtitles to go with the audio that was found: the person's language under Japanese, only signs
    /// and songs with a dub. A language picked by hand, or off, stays.
    /// </summary>
    public static (TrackChoice? Choice, bool SignsOnly) Subtitles(TrackChoice? choice, AppSettings s, bool anime, string? playing)
    {
        var auto = choice?.Subtitle == Auto;
        var picked = choice?.SubtitleTrack != null || choice?.Subtitle != null && !auto;
        if (!anime || choice?.SubtitlesOff == true || picked || !auto && s.AnimeAudio.Length == 0)
        {
            return (auto ? choice! with { Subtitle = null } : choice, false);
        }
        choice ??= new TrackChoice(null, null, false);
        var dubbed = playing != null && !IsJapanese(playing) && playing != "und" || playing is null or "und" && Style(choice.Audio, s.AnimeAudio) == "dub";
        return dubbed
            ? (choice with { Subtitle = null, SubtitlesOff = true }, true)
            : (choice with { Subtitle = s.SubtitleLanguages.FirstOrDefault() ?? "en" }, false);
    }
}

/// <summary>Genres as anime is sorted: the library's, plus the ones only anime has.</summary>
public static class AnimeGenres
{
    private static readonly Dictionary<string, string> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["shounen"] = "Shōnen", ["shonen"] = "Shōnen", ["shōnen"] = "Shōnen", ["shoujo"] = "Shōjo", ["shojo"] = "Shōjo", ["shōjo"] = "Shōjo",
        ["seinen"] = "Seinen", ["josei"] = "Josei", ["isekai"] = "Isekai", ["mecha"] = "Mecha", ["slice of life"] = "Slice of life",
        ["magical girl"] = "Magical girl", ["mahou shoujo"] = "Magical girl", ["sports"] = "Sports", ["school"] = "School", ["high school"] = "School", ["school life"] = "School",
        ["supernatural"] = "Supernatural", ["psychological"] = "Psychological", ["psychological thriller"] = "Psychological", ["samurai"] = "Samurai",
        ["cyberpunk"] = "Cyberpunk", ["romance"] = "Romance", ["horror"] = "Horror", ["iyashikei"] = "Healing", ["historical"] = "Historical",
    };

    private static readonly Dictionary<string, string[]> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Animation"] = [], ["Anime"] = [], ["Kids"] = [], ["Family"] = [], ["Action & Adventure"] = ["Action", "Adventure"],
        ["Sci-Fi & Fantasy"] = ["Sci-fi & fantasy"], ["Science Fiction"] = ["Sci-fi"], ["Sci-Fi"] = ["Sci-fi"], ["Shounen"] = ["Shōnen"], ["Shoujo"] = ["Shōjo"],
        ["Slice of Life"] = ["Slice of life"], ["Mahou Shoujo"] = ["Magical girl"], ["War & Politics"] = ["War"], ["TV Movie"] = [],
    };

    internal static IReadOnlyList<string> FromKeywords(IEnumerable<string> words) => words.Select(w => Words.GetValueOrDefault(w)).OfType<string>().Distinct().ToList();

    public static IReadOnlyList<string> Of(IEnumerable<string> library, IEnumerable<string> known) =>
        library.SelectMany(g => Named.TryGetValue(g, out var n) ? n : [g]).Concat(known).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>TMDB lists everyone who paid for a show; these are the ones who draw them.</summary>
public static class AnimeStudios
{
    private static readonly string[] Known =
    [
        "MAPPA", "ufotable", "Madhouse", "Bones", "Production I.G", "Wit Studio", "A-1 Pictures", "CloverWorks", "Kyoto Animation", "Studio Ghibli",
        "Toei Animation", "Pierrot", "Trigger", "Gainax", "Sunrise", "Bandai Namco Filmworks", "J.C.Staff", "David Production", "TMS Entertainment",
        "Tokyo Movie Shinsha", "OLM", "Shaft", "P.A. Works", "Doga Kobo", "White Fox", "Studio Deen", "Lidenfilms", "Science SARU", "CoMix Wave Films",
        "CygamesPictures", "Kinema Citrus", "Lerche", "Silver Link", "feel.", "8bit", "Troyca", "Brain's Base", "Tatsunoko Production", "Nippon Animation",
        "Satelight", "Xebec", "Gonzo", "Manglobe", "Studio 4°C", "Polygon Pictures", "Orange", "Studio Chizu", "Studio Khara", "Studio Colorido",
        "NUT", "Studio Bind", "Passione", "Ajia-do Animation Works", "Bibury Animation Studios", "C2C", "Telecom Animation Film", "Diomedéa", "Zexcs",
        "GoHands", "Artland", "AIC", "Bee Train", "Group TAC", "Hal Film Maker", "Geno Studio", "Signal.MD", "Shuka", "Seven Arcs", "Ashi Productions",
        "Toho Animation Studio", "E&H Production", "Studio Kai", "Yokohama Animation Laboratory", "EMT Squared", "Project No.9", "Tezuka Productions",
        "Topcraft", "Mushi Production", "Magic Bus", "Studio Gallop", "SynergySP", "Actas", "Geek Toys", "Millepensée", "Engi", "Cloud Hearts",
        "Studio Ponoc", "Imagin", "Radix", "TNK", "Arms", "Studio Comet", "Encourage Films", "SANZIGEN", "Graphinica", "Felix Film", "Studio VOLN", "MAHO FILM",
    ];

    private static readonly Dictionary<string, string> ByName = Known.GroupBy(Bare).ToDictionary(g => g.Key, g => g.First());

    private static string Bare(string s)
    {
        var words = s.ToLowerInvariant().Replace("co., ltd.", "").Replace("inc.", "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is not ("studio" or "studios" or "animation" or "co." or "ltd.")).ToList();
        return string.Concat(string.Concat(words.Count > 0 ? words : [s.ToLowerInvariant()]).Where(char.IsLetterOrDigit));
    }

    public static string? Pick(IEnumerable<string> companies) => companies.Select(c => ByName.GetValueOrDefault(Bare(c))).FirstOrDefault(s => s != null);
}
