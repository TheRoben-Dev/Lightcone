using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Xml;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <summary>One anime title: a season of a show, a film or a special, and where TVDB, TMDB and IMDb keep it.</summary>
/// <param name="Name">The rōmaji title.</param>
/// <param name="Tvdb">The TVDB show it belongs to. Films and seasons of one series share it.</param>
/// <param name="Season">Its TVDB season; 0 = a film or special, null = the show is numbered straight through.</param>
public sealed record AnimeEntry(int Id, string Name, int? Tvdb, int? Season, int Offset, int? TmdbShow, IReadOnlyList<int> TmdbMovies, IReadOnlyList<string> Imdb);

/// <summary>An episode of a long show: which story arc it's in, and whether it's filler (not from the manga).</summary>
public sealed record GuideEpisode(int Number, string Title, string? Arc, bool Filler, DateTime? Aired);

/// <summary>
/// Two open lists, fetched once a week and kept on disk: Anime-Lists (which titles are anime and
/// which films belong to which show; github.com/Anime-Lists/anime-lists) and SkipTheFiller's data
/// (story arcs and filler of the long shows; skipthefiller.com, CC BY 4.0).
/// </summary>
public sealed class AnimeLists
{
    private const string TitlesFile = "anime-list-master.xml", GuideFile = "filler.json";
    private const long MaxBytes = 40_000_000;
    private static readonly TimeSpan Fresh = TimeSpan.FromDays(7);

    // The guide's names → TVDB shows. Only where the guide covers that one show from its first episode.
    private static readonly Dictionary<int, string> Guides = new()
    {
        [273005] = "ace-of-diamond", [331753] = "black-clover", [74796] = "bleach", [248035] = "blue-exorcist", [321285] = "boruto",
        [70668] = "cardcaptor-sakura", [79635] = "d-gray-man", [72454] = "detective-conan", [76666] = "dragon-ball",
        [295068] = "dragon-ball-super", [81472] = "dragon-ball-z", [114801] = "fairy-tail", [79156] = "fist-of-the-north-star",
        [79895] = "gintama", [79685] = "hajime-no-ippo", [252322] = "hunter-x-hunter", [71361] = "inuyasha",
        [262954] = "jojos-bizarre-adventure", [80975] = "katekyo-hitman-reborn", [259635] = "kingdom", [305074] = "my-hero-academia",
        [78857] = "naruto", [79824] = "naruto-shippuden", [81797] = "one-piece", [76703] = "pokemon", [76932] = "ranma-1-2",
        [70863] = "rurouni-kenshin", [78500] = "sailor-moon", [352408] = "slime-isekai", [272309] = "yowamushi-pedal",
        [76665] = "yu-yu-hakusho", [83421] = "zatch-bell",
    };

    private sealed record Index(
        ILookup<int, AnimeEntry> ByShow, ILookup<int, AnimeEntry> ByTmdbShow, ILookup<int, AnimeEntry> ByMovie, ILookup<string, AnimeEntry> ByImdb)
    {
        public static Index Of(IReadOnlyList<AnimeEntry> all) => new(
            all.Where(e => e.Tvdb != null).ToLookup(e => e.Tvdb!.Value),
            all.Where(e => e.TmdbShow != null).ToLookup(e => e.TmdbShow!.Value),
            all.SelectMany(e => e.TmdbMovies.Select(id => (id, e))).ToLookup(x => x.id, x => x.e),
            all.SelectMany(e => e.Imdb.Select(id => (id, e))).ToLookup(x => x.id, x => x.e, StringComparer.Ordinal));
    }

    private readonly HttpClient _http;
    private readonly string _dir;
    private readonly string _overridesFile;
    private readonly string _titlesUrl;
    private readonly string _guideUrl;
    private volatile Index _index = Index.Of([]);
    private volatile IReadOnlyDictionary<string, IReadOnlyList<GuideEpisode>> _guide = new Dictionary<string, IReadOnlyList<GuideEpisode>>();
    private readonly ConcurrentDictionary<string, bool> _overrides;

    /// <param name="mirror">A folder address holding both files, for tests; normally GitHub.</param>
    public AnimeLists(HttpClient http, string dataDir, string cacheDir, string? mirror = null)
    {
        _http = http;
        _dir = Path.Combine(cacheDir, "anime");
        _overridesFile = Path.Combine(dataDir, "anime.json");
        _titlesUrl = mirror != null ? $"{mirror.TrimEnd('/')}/{TitlesFile}" : $"https://raw.githubusercontent.com/Anime-Lists/anime-lists/master/{TitlesFile}";
        _guideUrl = mirror != null ? $"{mirror.TrimEnd('/')}/{GuideFile}" : "https://raw.githubusercontent.com/animecannonhunter-hash/anime-filler-list-data/HEAD/anime.json";
        Directory.CreateDirectory(_dir);
        Dictionary<string, bool>? kept = null;
        try
        {
            kept = File.Exists(_overridesFile) ? JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(_overridesFile)) : null;
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            AppLog.Warn($"anime: {_overridesFile} unreadable: {e.Message}");
        }
        _overrides = new(kept ?? []);
        Load();
    }

    /// <summary>Raised when what counts as anime may have changed.</summary>
    public event Action? Changed;

    /// <summary>Goes up with every change, for what's remembered from the lists.</summary>
    public int Version { get; private set; }

    /// <summary>The list of titles is here (it isn't until the first download is done).</summary>
    public bool Ready { get; private set; }

    // ---- which titles ----

    /// <summary>The entries of a library title: a show's seasons, or a film's own.</summary>
    public IReadOnlyList<AnimeEntry> Entries(MediaItem item, int? tmdbId = null)
    {
        var i = _index;
        var tmdb = Number(item.TmdbId) ?? tmdbId;
        if (item.Kind == MediaKind.Show)
        {
            var own = Number(item.TvdbId) is { } tvdb ? i.ByShow[tvdb].ToList() : [];
            return own.Count > 0 ? own : tmdb is { } t ? i.ByTmdbShow[t].ToList() : [];
        }
        if (item.Kind != MediaKind.Movie)
        {
            return [];
        }
        var film = tmdb is { } m ? i.ByMovie[m].ToList() : [];
        return film.Count > 0 ? film : item.ImdbId is { } imdb ? i.ByImdb[imdb].ToList() : [];
    }

    /// <summary>Everything in a series: its seasons, films and specials.</summary>
    public IReadOnlyList<AnimeEntry> Series(int tvdb) => _index.ByShow[tvdb].ToList();

    /// <summary>
    /// Japanese animation: on the list, or by its genre and country for titles without ids. What the
    /// owner said about a title wins.
    /// </summary>
    public bool IsAnime(MediaItem item)
    {
        if (item.Kind is not (MediaKind.Movie or MediaKind.Show))
        {
            return false;
        }
        if (_overrides.TryGetValue(Key(item), out var said))
        {
            return said;
        }
        if (Entries(item).Count > 0)
        {
            return true;
        }
        bool Genre(string g) => item.Genres.Contains(g, StringComparer.OrdinalIgnoreCase);
        var japan = item.Countries.Any(c => c is "Japan" or "JP" or "jp");
        return Genre("Anime") && (japan || item.Countries.Count == 0) || Genre("Animation") && japan;
    }

    /// <summary>Moves a title into Anime or out of it, whatever the lists say.</summary>
    public void Move(MediaItem item, bool anime)
    {
        _overrides.TryRemove(Key(item), out _);
        if (IsAnime(item) != anime)
        {
            _overrides[Key(item)] = anime;
        }
        Json.Save(_overridesFile, new Dictionary<string, bool>(_overrides));
        Bump();
    }

    // The same title is the same for everyone, whichever source it comes from.
    /// <summary>Titles have other ids now (see <see cref="Renamed"/>).</summary>
    public void Rename(IReadOnlyDictionary<string, string> ids)
    {
        if (Renamed.In(new Dictionary<string, bool>(_overrides), ids) is not { } next)
        {
            return;
        }
        _overrides.Clear();
        foreach (var (k, v) in next)
        {
            _overrides[k] = v;
        }
        Json.Save(_overridesFile, next);
        Bump();
    }

    private static string Key(MediaItem i) =>
        $"{(i.Kind == MediaKind.Show ? "tv" : "movie")}:" + (i.TmdbId is { } t ? "tmdb:" + t : i.TvdbId is { } v ? "tvdb:" + v : i.ImdbId is { } m ? "imdb:" + m : i.Id);

    public static int? Number(string? s) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    /// <summary>The episode guide of a show, when it's one of the long ones.</summary>
    public IReadOnlyList<GuideEpisode>? Guide(int? tvdb) =>
        tvdb is { } id && Guides.TryGetValue(id, out var name) ? _guide.GetValueOrDefault(name) : null;

    // ---- fetching ----

    /// <summary>Keeps both lists up to date for as long as the server runs.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                var ok = await UpdateAsync(ct);
                await Task.Delay(ok ? TimeSpan.FromHours(12) : TimeSpan.FromMinutes(10), ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Fetches what's older than a week. False when something couldn't be fetched.</summary>
    public async Task<bool> UpdateAsync(CancellationToken ct)
    {
        var titles = await FetchAsync(_titlesUrl, TitlesFile, s => ParseTitles(s).Count > 0, ct);
        var guide = await FetchAsync(_guideUrl, GuideFile, s => ParseGuide(s).Count > 0, ct);
        if (titles == true || guide == true)
        {
            Load();
            Bump();
        }
        return titles != null && guide != null;
    }

    /// <summary>True: a new copy. False: the one here is recent enough. Null: it couldn't be fetched.</summary>
    private async Task<bool?> FetchAsync(string url, string name, Func<Stream, bool> valid, CancellationToken ct)
    {
        var file = Path.Combine(_dir, name);
        if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < Fresh)
        {
            return false;
        }
        var tmp = file + ".part";
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMinutes(2));
            using var res = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            res.EnsureSuccessStatusCode();
            await using (var body = await res.Content.ReadAsStreamAsync(cts.Token))
            await using (var to = File.Create(tmp))
            {
                var buffer = new byte[1 << 16];
                for (int n; (n = await body.ReadAsync(buffer, cts.Token)) > 0;)
                {
                    if (to.Length + n > MaxBytes)
                    {
                        throw new IOException("the file is far too big");
                    }
                    await to.WriteAsync(buffer.AsMemory(0, n), cts.Token);
                }
            }
            // A broken download never replaces a good copy.
            using (var check = File.OpenRead(tmp))
            {
                if (!valid(check))
                {
                    throw new IOException("nothing in it");
                }
            }
            File.Move(tmp, file, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or XmlException or JsonException || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            AppLog.Warn($"anime: couldn't fetch {name}: {e.Message}");
            return null;
        }
    }

    private void Load()
    {
        T? Read<T>(string name, Func<Stream, T> parse) where T : class
        {
            var file = Path.Combine(_dir, name);
            try
            {
                if (!File.Exists(file))
                {
                    return null;
                }
                using var s = File.OpenRead(file);
                return parse(s);
            }
            catch (Exception e) when (e is IOException or XmlException or JsonException)
            {
                AppLog.Warn($"anime: {name} unreadable: {e.Message}");
                return null;
            }
        }
        if (Read(TitlesFile, ParseTitles) is { } titles)
        {
            _index = Index.Of(titles);
            Ready = true;
        }
        if (Read(GuideFile, ParseGuide) is { } guide)
        {
            _guide = guide;
        }
    }

    private void Bump()
    {
        Version++;
        Changed?.Invoke();
    }

    internal static IReadOnlyList<AnimeEntry> ParseTitles(Stream xml)
    {
        var list = new List<AnimeEntry>();
        using var r = XmlReader.Create(xml, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true, IgnoreWhitespace = true });
        while (r.Read())
        {
            if (r.NodeType != XmlNodeType.Element || r.Name != "anime")
            {
                continue;
            }
            string A(string name) => r.GetAttribute(name) ?? "";
            var (id, tvdb, season, offset, tmdbShow) = (Number(A("anidbid")), Number(A("tvdbid")), A("defaulttvdbseason"), Number(A("episodeoffset")) ?? 0, Number(A("tmdbtv")));
            var movies = A("tmdbid").Split(',').Select(Number).OfType<int>().ToList();
            var imdb = A("imdbid").Split(',').Where(x => x.StartsWith("tt", StringComparison.Ordinal)).ToList();
            if (id == null || r.IsEmptyElement || !r.ReadToDescendant("name"))
            {
                continue;
            }
            var name = r.ReadElementContentAsString();
            if (tvdb != null || tmdbShow != null || movies.Count > 0 || imdb.Count > 0)
            {
                list.Add(new AnimeEntry(id.Value, name, tvdb, season == "0" ? 0 : Number(season), offset, tmdbShow, movies, imdb));
            }
        }
        return list;
    }

    // "Five Kage Summit (Filler)" is a part of "Five Kage Summit": the episodes themselves say what's filler.
    private static string? Plain(string? arc) => arc == null ? null : System.Text.RegularExpressions.Regex.Replace(arc, @"\s*\((Filler|Mixed)( Arc)?\)\s*$", "");

    internal static IReadOnlyDictionary<string, IReadOnlyList<GuideEpisode>> ParseGuide(Stream json)
    {
        using var doc = JsonDocument.Parse(json);
        var guide = new Dictionary<string, IReadOnlyList<GuideEpisode>>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return guide;
        }
        foreach (var show in doc.RootElement.EnumerateArray())
        {
            if (Tmdb.Str(show, "slug") is not { } slug)
            {
                continue;
            }
            guide[slug] = Tmdb.List(show, "episodes").Where(e => Tmdb.Int(e, "number") is > 0).Select(e => new GuideEpisode(
                Tmdb.Int(e, "number")!.Value, Tmdb.Str(e, "title") ?? "", Plain(Tmdb.Str(e, "arc")), Tmdb.Str(e, "type") == "Filler",
                DateTime.TryParse(Tmdb.Str(e, "airDate"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d.Date : null))
                .OrderBy(e => e.Number).DistinctBy(e => e.Number).ToList();
        }
        return guide;
    }
}

/// <summary>Where a library's episodes sit in the straight count the arcs and filler lists use.</summary>
public static class AnimeNumbers
{
    /// <summary>
    /// Episode id → its number from the first episode on, or null when that can't be told for sure.
    /// Air dates decide where both sides have them, whatever the library's seasons are called;
    /// otherwise the library's own numbers, checked against the titles or the length of the list.
    /// </summary>
    public static IReadOnlyDictionary<string, int>? Match(IReadOnlyList<MediaItem> episodes, IReadOnlyList<GuideEpisode> guide)
    {
        var eps = episodes.Where(e => e.Season != 0 && e.Kind == MediaKind.Episode).ToList();
        return eps.Count == 0 || guide.Count == 0 ? null : ByDate(eps, guide) ?? ByNumber(eps, guide);
    }

    private static Dictionary<string, int>? ByDate(List<MediaItem> eps, IReadOnlyList<GuideEpisode> guide)
    {
        if (eps.Count(e => e.Aired != null) < eps.Count * 0.8 || guide.Count(g => g.Aired != null) < guide.Count * 0.9)
        {
            return null;
        }
        var found = new Dictionary<string, int>();
        var at = 0;
        foreach (var e in eps.Where(e => e.Aired != null).OrderBy(e => e.Aired).ThenBy(e => e.Season).ThenBy(e => e.Index))
        {
            // Two on one evening go in order; a day either way is a time zone.
            while (at < guide.Count && (guide[at].Aired == null || (e.Aired!.Value - guide[at].Aired!.Value).TotalDays > 1))
            {
                at++;
            }
            if (at < guide.Count && Math.Abs((guide[at].Aired!.Value - e.Aired!.Value).TotalDays) <= 1)
            {
                found[e.Id] = guide[at++].Number;
            }
        }
        return found.Count >= eps.Count * 0.85 ? found : null;
    }

    private static Dictionary<string, int>? ByNumber(List<MediaItem> eps, IReadOnlyList<GuideEpisode> guide)
    {
        if (eps.Any(e => e.Index == null))
        {
            return null;
        }
        var seasons = eps.GroupBy(e => e.Season ?? 1).OrderBy(g => g.Key).ToList();
        var found = new Dictionary<string, int>();
        var (before, highest) = (0, 0);
        foreach (var s in seasons)
        {
            // TMDB counts One Piece straight through its seasons; others start each at 1.
            var straight = s.Min(e => e.Index!.Value) > highest;
            before = straight ? 0 : highest;
            foreach (var e in s)
            {
                found[e.Id] = before + e.Index!.Value;
            }
            highest = before + s.Max(e => e.Index!.Value);
        }
        var titles = guide.ToDictionary(g => g.Number, g => Letters(g.Title));
        var named = eps.Where(e => titles.TryGetValue(found[e.Id], out var t) && t.Length > 0 && Letters(e.Title) is { Length: > 0 }).ToList();
        var same = named.Count(e => titles[found[e.Id]] == Letters(e.Title));
        return same >= Math.Max(3, named.Count * 0.4) || eps.Count == highest && Math.Abs(highest - guide.Count) <= 3 ? found : null;
    }

    private static string Letters(string s) => string.Concat(s.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    public sealed record Arc(string? Name, int First, int Last);

    /// <summary>
    /// The story arcs in order. A flashback or special inside an arc counts as part of it; stretches
    /// without an arc become blocks of a hundred.
    /// </summary>
    public static IReadOnlyList<Arc> Arcs(IReadOnlyList<GuideEpisode> guide)
    {
        if (guide.Count == 0)
        {
            return [];
        }
        var names = new string?[guide.Count];
        foreach (var g in guide.Select((e, i) => (e.Arc, i)).Where(x => x.Arc != null).GroupBy(x => x.Arc!).OrderByDescending(g => g.Count()).ThenBy(g => g.First().i))
        {
            var at = g.Select(x => x.i).ToList();
            for (var k = 0; k < at.Count; k++)
            {
                names[at[k]] ??= g.Key;
                // Fill a gap between two parts of the same arc, unless a longer arc is in it.
                if (k > 0 && at[k] - at[k - 1] <= 30 && Enumerable.Range(at[k - 1] + 1, at[k] - at[k - 1] - 1).All(i => names[i] == null))
                {
                    for (var i = at[k - 1] + 1; i < at[k]; i++)
                    {
                        names[i] = g.Key;
                    }
                }
            }
        }
        var arcs = new List<Arc>();
        for (int i = 0, from = 0; i < names.Length; i++)
        {
            if (i + 1 == names.Length || names[i + 1] != names[from] || names[from] == null && guide[i].Number % 100 == 0)
            {
                arcs.Add(new Arc(names[from], guide[from].Number, guide[i].Number));
                from = i + 1;
            }
        }
        return arcs;
    }
}
