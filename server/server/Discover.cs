using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

public sealed record KeyBody(string? Key);
public sealed record RequestBody(string Id, List<int>? Seasons);
public sealed record RequestVoteBody(string Id, bool On);
public sealed record RequestStatusBody(string Id, string Status);
public sealed record PushBody(string? Endpoint, string? P256dh, string? Auth);

/// <summary>
/// Search and browse any movie or show (TMDB), with Play on the ones the library has, plus asking for
/// the ones it doesn't. Only movies, shows and people ever come out of here: other kinds of media in
/// Lightcone (music, game clips) are never looked at.
/// </summary>
public sealed partial class Discover(Tmdb tmdb, Requests requests, WebPush push, AccountStore accounts, Pairing pairing, Households households, Notices notices)
{
    /// <summary>Is there a key for the movie database?</summary>
    public bool Ready => tmdb.Ready;

    private const string Prefix = "tmdb:";
    private static readonly TimeSpan Lists = TimeSpan.FromHours(24);
    private static readonly TimeSpan Details = TimeSpan.FromDays(7);

    private readonly LibraryIndex _index = new(tmdb);

    internal LibraryIndex Index => _index;

    /// <summary>Whether the person asking has an open request for a title ("tv:1"), or for one season of it.</summary>
    internal bool Requested(string key, int? season) =>
        requests.Get(key) is { IsOpen: true } r && r.People.Contains(Cur.Account.Id) && (season is not { } n || r.Seasons.Count == 0 || r.Seasons.Contains(n));

    private sealed record TitleId(MediaKind Kind, int Id)
    {
        public string Type => Kind == MediaKind.Show ? "tv" : "movie";
        public string Key => $"{Type}:{Id}";
        public string ItemId => Prefix + Key;
    }

    /// <summary>The movie database id of a movie or show with this number.</summary>
    internal static string IdOf(MediaKind kind, string number) => $"{Prefix}{(kind == MediaKind.Show ? "tv" : "movie")}:{number}";

    public static bool IsDatabaseId(string id) => id.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>What a movie database title is called, for showing it somewhere else.</summary>
    public async Task<(string Kind, string Title, int? Year, string? Poster)?> NameAsync(string id, CancellationToken ct)
    {
        if (Parse(id) is not { } t)
        {
            return null;
        }
        var d = await DetailsAsync(t, ct);
        return (Tmdb.Str(d, "title") ?? Tmdb.Str(d, "name")) is not { } title ? null
            : (t.Kind == MediaKind.Show ? "show" : "movie", title, Tmdb.Year(Tmdb.Str(d, "release_date") ?? Tmdb.Str(d, "first_air_date")), Tmdb.Image(Tmdb.Str(d, "poster_path"), "w342"));
    }

    /// <summary>The number in a movie database id.</summary>
    public static string? Number(string id) => Parse(id) is { } t ? t.Id.ToString(CultureInfo.InvariantCulture) : null;

    private static TitleId? Parse(string id)
    {
        var p = id.Split(':');
        return p.Length == 3 && p[0] == "tmdb" && p[1] is "movie" or "tv" && int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? new TitleId(p[1] == "tv" ? MediaKind.Show : MediaKind.Movie, n)
            : null;
    }

    // ---------------- browse lists ----------------

    /// <param name="Kind">"movie", "tv" or "all" (each result says which it is).</param>
    private sealed record BrowseList(string Id, string Title, string Kind, string Path, (string, string?)[] Query);

    /// <param name="Movie">TMDB genre id for movies; null when only shows have it.</param>
    private sealed record Genre(string Id, string Name, int? Movie, int? Tv);

    private static readonly Genre[] Genres =
    [
        new("action", "Action", 28, 10759), new("adventure", "Adventure", 12, 10759), new("animation", "Animation", 16, 16),
        new("comedy", "Comedy", 35, 35), new("crime", "Crime", 80, 80), new("documentary", "Documentary", 99, 99),
        new("drama", "Drama", 18, 18), new("family", "Family", 10751, 10751), new("fantasy", "Fantasy", 14, 10765),
        new("history", "History", 36, null), new("horror", "Horror", 27, null), new("mystery", "Mystery", 9648, 9648),
        new("reality", "Reality", null, 10764), new("romance", "Romance", 10749, null), new("scifi", "Science fiction", 878, 10765),
        new("thriller", "Thriller", 53, null), new("war", "War", 10752, 10768), new("western", "Western", 37, 37),
    ];

    private async Task<string> AnimeKeywordAsync(CancellationToken ct)
    {
        var r = await tmdb.GetAsync("/3/search/keyword", TimeSpan.FromDays(30), ct, ("query", "anime"));
        return (Tmdb.List(r, "results").Where(k => Tmdb.Str(k, "name") == "anime").Select(k => Tmdb.Int(k, "id")).FirstOrDefault() ?? 210024)
            .ToString(CultureInfo.InvariantCulture);
    }

    private async Task<IReadOnlyList<BrowseList>> BrowseListsAsync(CancellationToken ct)
    {
        var anime = await AnimeKeywordAsync(ct);
        string Day(int offset) => DateTime.UtcNow.AddDays(offset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return
        [
            new("trending", "Trending this week", "all", "/3/trending/all/week", []),
            new("new-movies", "New in cinemas", "movie", "/3/movie/now_playing", [("region", tmdb.Region)]),
            new("popular-movies", "Popular movies", "movie", "/3/movie/popular", [("region", tmdb.Region)]),
            new("popular-shows", "Popular shows", "tv", "/3/discover/tv", [("sort_by", "popularity.desc"), ("vote_count.gte", "300")]),
            new("anime-now", "Anime airing now", "tv", "/3/discover/tv", [("with_keywords", anime), ("sort_by", "popularity.desc"), ("air_date.gte", Day(-10)), ("air_date.lte", Day(7))]),
            new("anime", "Popular anime", "tv", "/3/discover/tv", [("with_keywords", anime), ("sort_by", "popularity.desc")]),
            new("anime-movies", "Anime movies", "movie", "/3/discover/movie", [("with_keywords", anime), ("sort_by", "popularity.desc")]),
            new("anime-top", "Top rated anime", "tv", "/3/discover/tv", [("with_keywords", anime), ("sort_by", "vote_average.desc"), ("vote_count.gte", "400")]),
            new("coming", "Coming soon", "movie", "/3/discover/movie", [("sort_by", "popularity.desc"), ("primary_release_date.gte", Day(1)), ("primary_release_date.lte", Day(270))]),
            new("top-movies", "Top rated movies", "movie", "/3/movie/top_rated", []),
            new("top-shows", "Top rated shows", "tv", "/3/tv/top_rated", []),
        ];
    }

    // ---------------- cards ----------------

    /// <summary>A TMDB result as a tile: the library's own item when it has the title, else a "not in Lightcone" one.</summary>
    private ItemDto? Card(JsonElement r, string? kind = null)
    {
        kind = Tmdb.Str(r, "media_type") ?? kind;
        if (kind is not ("movie" or "tv") || Tmdb.Int(r, "id") is not { } id || (Tmdb.Str(r, "title") ?? Tmdb.Str(r, "name")) is not { } title)
        {
            return null;
        }
        var t = new TitleId(kind == "tv" ? MediaKind.Show : MediaKind.Movie, id);
        var year = Tmdb.Year(Tmdb.Str(r, "release_date") ?? Tmdb.Str(r, "first_air_date"));
        return Owned(t, r, title, year) is { } mine ? Cur.Map.Item(mine) : Missing(t, r, title, year);
    }

    private MediaItem? Owned(TitleId t, JsonElement r, string title, int? year) =>
        _index.Find(Cur.Host.Library, t.Kind, t.Id, title, Tmdb.Str(r, "original_title") ?? Tmdb.Str(r, "original_name"), year);

    private ItemDto Missing(TitleId t, JsonElement r, string title, int? year)
    {
        var minutes = t.Kind == MediaKind.Movie ? Tmdb.Int(r, "runtime") : null;
        var genres = Tmdb.List(r, "genres").Select(g => Tmdb.Str(g, "name")).OfType<string>().Take(4).ToList();
        var request = requests.Get(t.Key);
        return new ItemDto(
            t.ItemId, title, t.Kind.ToString().ToLowerInvariant(), year?.ToString(CultureInfo.InvariantCulture), year, Tmdb.Str(r, "overview"), genres,
            minutes is > 0 ? minutes * 60 : null, minutes is > 0 ? MediaItem.FormatDuration(minutes.Value * 60) : null,
            Tmdb.Image(Tmdb.Str(r, "poster_path"), "w342"),
            null, null, null, null, null,
            "tmdb", "Not in Lightcone", false, Cur.Host.Tickets.Of(t.ItemId) != null, null, null,
            Cur.Host.Library.Lists.OnWatchlist(t.ItemId), Certificate(r),
            Tmdb.Num(r, "vote_average") is { } v and > 0 && Tmdb.Num(r, "vote_count") is >= 10 ? Math.Round(v, 1) : null,
            true, [], [], null, request?.Status);
    }

    private List<ItemDto> Cards(JsonElement page, string? kind = null) =>
        Tmdb.List(page, "results").Select(r => Card(r, kind)).OfType<ItemDto>().DistinctBy(i => i.Id).ToList();

    private string? Certificate(JsonElement r)
    {
        foreach (var region in new[] { tmdb.Region, "US" }.Distinct())
        {
            if (r.TryGetProperty("release_dates", out var rd) && Tmdb.List(rd, "results").FirstOrDefault(x => Tmdb.Str(x, "iso_3166_1") == region) is { ValueKind: JsonValueKind.Object } m &&
                Tmdb.List(m, "release_dates").Select(x => Tmdb.Str(x, "certification")).FirstOrDefault(c => c != null) is { } cert)
            {
                return cert;
            }
            if (r.TryGetProperty("content_ratings", out var cr) && Tmdb.List(cr, "results").FirstOrDefault(x => Tmdb.Str(x, "iso_3166_1") == region) is { ValueKind: JsonValueKind.Object } s &&
                Tmdb.Str(s, "rating") is { } rating)
            {
                return rating;
            }
        }
        return null;
    }

    private static object PersonDto(JsonElement p, string? role, string job) => new
    {
        name = Tmdb.Str(p, "name") ?? "", role, job, credit = role ?? job, photo = Tmdb.Image(Tmdb.Str(p, "profile_path"), "w185"),
        key = $"{Prefix}person:{Tmdb.Int(p, "id")}", sourceId = "tmdb",
    };

    /// <summary>The cast in TMDB's order, each person once: TMDB lists someone with two roles twice.</summary>
    internal static List<(JsonElement Who, string? Roles)> Cast(JsonElement credits) =>
        Tmdb.List(credits, "cast").GroupBy(p => (Tmdb.Int(p, "id"), Tmdb.Str(p, "name"))).Select(g =>
        {
            var roles = g.Select(p => Tmdb.Str(p, "character") ?? Tmdb.List(p, "roles").Select(r => Tmdb.Str(r, "character")).FirstOrDefault(x => x != null))
                .OfType<string>().Distinct().ToList();
            return (g.First(), roles.Count > 0 ? string.Join(" / ", roles) : null);
        }).ToList();

    // ---------------- a title ----------------

    private Task<JsonElement> DetailsAsync(TitleId t, CancellationToken ct) => tmdb.GetAsync($"/3/{t.Key.Replace(':', '/')}", Details, ct,
        ("append_to_response", t.Kind == MediaKind.Show ? "aggregate_credits,videos,recommendations,content_ratings" : "credits,videos,recommendations,release_dates"),
        ("include_video_language", "en,ja,null"));

    /// <summary>The page of a title that isn't in the library; when it is, where to go instead.</summary>
    public async Task<IResult> PageAsync(string id, CancellationToken ct)
    {
        if (Parse(id) is not { } t)
        {
            return Results.NotFound();
        }
        var d = await DetailsAsync(t, ct);
        var title = Tmdb.Str(d, "title") ?? Tmdb.Str(d, "name") ?? "";
        var year = Tmdb.Year(Tmdb.Str(d, "release_date") ?? Tmdb.Str(d, "first_air_date"));
        if (Owned(t, d, title, year) is { } mine)
        {
            return Results.Ok(new { redirect = mine.Id });
        }
        var credits = d.TryGetProperty(t.Kind == MediaKind.Show ? "aggregate_credits" : "credits", out var c) ? c : default;
        var people = Cast(credits).Take(20)
            .Select(p => PersonDto(p.Who, p.Roles, "Actor"))
            .Concat(Tmdb.List(credits, "crew").Where(p => Tmdb.Str(p, "job") == "Director").Take(3).Select(p => PersonDto(p, null, "Director")))
            .Concat(Tmdb.List(d, "created_by").Take(3).Select(p => PersonDto(p, null, "Creator")));
        return Results.Ok(new
        {
            item = Missing(t, d, title, year),
            people,
            similar = d.TryGetProperty("recommendations", out var rec) ? Cards(rec, t.Type) : [],
            database = About(t, d, null),
        });
    }

    private sealed record SeasonInfo(int Number, string Title, int? Year, int Episodes, string? Poster, bool Owned);

    private object About(TitleId t, JsonElement d, MediaItem? mine)
    {
        var seasons = Seasons(d, mine);
        var release = Tmdb.Str(d, "release_date") ?? Tmdb.Str(d, "first_air_date");
        var r = requests.Get(t.Key);
        return new
        {
            id = t.ItemId,
            tagline = Tmdb.Str(d, "tagline"),
            backdrop = Tmdb.Image(Tmdb.Str(d, "backdrop_path"), "w1280"),
            trailer = Trailer(d),
            released = release != null && string.CompareOrdinal(release, DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) <= 0,
            releaseDate = release,
            seasons,
            missing = mine == null ? [] : MissingSeasons(d, mine),
            request = r == null ? null : new { r.Status, r.Seasons, mine = r.People.Contains(Cur.Account.Id), votes = Votes(r) },
        };
    }

    private static List<SeasonInfo> Seasons(JsonElement d, MediaItem? mine)
    {
        var owned = OwnedSeasons(mine);
        return Tmdb.List(d, "seasons").Where(s => Tmdb.Int(s, "season_number") is > 0)
            .Select(s => new SeasonInfo(Tmdb.Int(s, "season_number")!.Value, Tmdb.Str(s, "name") ?? $"Season {Tmdb.Int(s, "season_number")}",
                Tmdb.Year(Tmdb.Str(s, "air_date")), Tmdb.Int(s, "episode_count") ?? 0, Tmdb.Image(Tmdb.Str(s, "poster_path"), "w342"),
                owned.Contains(Tmdb.Int(s, "season_number")!.Value))).ToList();
    }

    private static HashSet<int> OwnedSeasons(MediaItem? show, MediaLibrary? library = null) =>
        show is not { Kind: MediaKind.Show } ? [] : (library ?? Cur.Host.Library).Seasons(show).Where(s => s.Number is > 0 && s.Episodes.Count > 0).Select(s => s.Number!.Value).ToHashSet();

    /// <summary>
    /// Aired seasons the library lacks. Anime is often numbered differently (one long season, or TVDB's
    /// seasons), so nothing is called missing when the numbers can't be compared.
    /// </summary>
    private static List<int> MissingSeasons(JsonElement d, MediaItem show)
    {
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var aired = Tmdb.List(d, "seasons").Where(s => Tmdb.Int(s, "season_number") is > 0 && Tmdb.Str(s, "air_date") is { } a && string.CompareOrdinal(a, today) <= 0)
            .ToDictionary(s => Tmdb.Int(s, "season_number")!.Value, s => Tmdb.Int(s, "episode_count") ?? 0);
        if (show.Kind != MediaKind.Show)
        {
            return [];
        }
        var episodes = Cur.Host.Library.Seasons(show).Where(s => s.Number is > 0).ToDictionary(s => s.Number!.Value, s => s.Episodes.Count);
        return Compare(aired, episodes);
    }

    internal static List<int> Compare(IReadOnlyDictionary<int, int> aired, IReadOnlyDictionary<int, int> owned) =>
        owned.Count == 0 || owned.Keys.Any(n => !aired.ContainsKey(n)) || owned.Values.Sum() >= aired.Values.Sum()
            ? []
            : aired.Keys.Where(n => !owned.ContainsKey(n)).Order().ToList();

    private static string? Trailer(JsonElement d) =>
        !d.TryGetProperty("videos", out var v) ? null
        : Tmdb.List(v, "results")
            .Where(x => Tmdb.Str(x, "site") == "YouTube" && Tmdb.Str(x, "type") is "Trailer" or "Teaser" && Tmdb.Str(x, "key") is { } k && VideoKey().IsMatch(k))
            .OrderBy(x => Tmdb.Str(x, "type") == "Trailer" ? 0 : 1)
            .ThenBy(x => x.TryGetProperty("official", out var o) && o.ValueKind == JsonValueKind.True ? 0 : 1)
            .ThenBy(x => Tmdb.Str(x, "iso_639_1") == "en" ? 0 : 1)
            .Select(x => "https://www.youtube.com/watch?v=" + Tmdb.Str(x, "key")).FirstOrDefault();

    // ---------------- watchlist ----------------

    /// <summary>This person's saved titles the library doesn't have, newest first.</summary>
    public async Task<IReadOnlyList<ItemDto>> WatchlistAsync(CancellationToken ct)
    {
        Cur.Cinema.TidyWatchlist();
        var lists = Cur.Host.Library.Lists;
        var found = await Task.WhenAll(lists.Watchlist().Where(IsDatabaseId).Select(async id =>
        {
            if (Parse(id) is not { } t)
            {
                return null;
            }
            try
            {
                var d = await DetailsAsync(t, ct);
                var title = Tmdb.Str(d, "title") ?? Tmdb.Str(d, "name") ?? "";
                var year = Tmdb.Year(Tmdb.Str(d, "release_date") ?? Tmdb.Str(d, "first_air_date"));
                if (Owned(t, d, title, year) is { } mine)
                {
                    Cur.Host.Library.SetWatchlist(mine, true);
                    lists.MoveOnWatchlist(id, mine.Id);
                    return null;
                }
                return Missing(t, d, title, year);
            }
            catch (TmdbException)
            {
                return null;  // stays saved; shown again when TMDB answers
            }
        }));
        return found.OfType<ItemDto>().ToList();
    }

    /// <summary>How many people want a title the library doesn't have. Null when nobody asked, or it was answered.</summary>
    public int? VotesFor(string itemId) => Parse(itemId) is { } t && requests.Get(t.Key) is { IsOpen: true } r ? Votes(r) : null;

    public async Task<IResult> SetWatchlistAsync(string id, bool on, CancellationToken ct)
    {
        if (Parse(id) is not { } t)
        {
            return Results.NotFound();
        }
        var d = await DetailsAsync(t, ct);
        Cur.Host.Library.Lists.SetWatchlist(t.ItemId, on);
        return Results.Ok(Missing(t, d, Tmdb.Str(d, "title") ?? Tmdb.Str(d, "name") ?? "", Tmdb.Year(Tmdb.Str(d, "release_date") ?? Tmdb.Str(d, "first_air_date"))));
    }

    // ---------------- seen somewhere else ----------------

    /// <summary>
    /// A film seen at the cinema or a friend's place: its ticket goes in the Scrapbook.
    /// When the library has it after all, that film is marked watched instead. Null: no such film.
    /// </summary>
    public async Task<(ItemDto Item, Lightcone.Host.Cinema.Ticket? Ticket, bool Review)?> SeenAsync(string id, DateTime when, CancellationToken ct)
    {
        if (Parse(id) is not { Kind: MediaKind.Movie } t)
        {
            return null;
        }
        var d = await DetailsAsync(t, ct);
        var title = Tmdb.Str(d, "title") ?? "";
        var year = Tmdb.Year(Tmdb.Str(d, "release_date"));
        if (Owned(t, d, title, year) is { } mine)
        {
            var r = Cur.Cinema.Mark(mine, true);
            return (Cur.Map.Item(mine), r.Ticket is { } p ? Cur.Host.Tickets.Edit(p.ItemId, p.Number, when: when) : null, r.Review);
        }
        var credits = d.TryGetProperty("credits", out var c) ? c : default;
        var film = new MediaItem
        {
            Id = t.ItemId, Title = title, Kind = MediaKind.Movie, Year = year, SourceId = "tmdb", SourceName = "TMDB",
            PosterUrl = Tmdb.Image(Tmdb.Str(d, "poster_path"), "w342"),
            Duration = Tmdb.Int(d, "runtime") is { } m and > 0 ? m * 60 : null,
            Genres = Tmdb.List(d, "genres").Select(g => Tmdb.Str(g, "name")).OfType<string>().ToList(),
            Directors = Tmdb.List(credits, "crew").Where(p => Tmdb.Str(p, "job") == "Director").Select(p => Tmdb.Str(p, "name")).OfType<string>().Take(3).ToList(),
        };
        var seen = Cur.Cinema.Seen(film, when);
        return (Missing(t, d, title, year), seen.Ticket, seen.Review);
    }

    // ---------------- finished, or waiting for next week ----------------

    /// <summary>
    /// Takes back the question about a show whose season is still coming out: having seen this week's
    /// episode isn't having seen the show. It's asked after the last one instead. A season that did end is
    /// asked about by itself while the show is about to go on.
    /// </summary>
    public async Task<Cinema.ReportResult> SettleAsync(MediaLibrary library, Cinema.ReportResult r)
    {
        if (!r.Review || r.Show is not { } show || !tmdb.Ready || _index.TmdbIdOf(show) is not { } id)
        {
            return r;
        }
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var d = await tmdb.GetAsync($"/3/tv/{id}", TimeSpan.FromHours(6), cts.Token);
            var have = library.Children(show.Id).Where(e => e.Playable && e.Season != 0).Select(e => (Season: e.Season ?? 1, Number: e.Index ?? 0)).ToList();
            if (!MoreToCome(d, have, DateTime.UtcNow.Date) || r is { Whole: false, Season: { } early } && early.Number < have.Max(e => e.Season))
            {
                return r;
            }
            var ended = r.Season is { } s && d.TryGetProperty("next_episode_to_air", out var next) && Tmdb.Int(next, "season_number") > s.Number;
            return ended ? r with { Whole = false } : r with { Review = false, Show = null, Season = null, Whole = false };
        }
        catch (Exception e) when (e is TmdbException or OperationCanceledException or HttpRequestException)
        {
            return r;
        }
    }

    /// <summary>Whether the season someone is in goes on: an announced later season doesn't count until it's about to start.</summary>
    internal static bool MoreToCome(JsonElement d, IReadOnlyList<(int Season, int Number)> have, DateTime today)
    {
        if (have.Count == 0 || !d.TryGetProperty("next_episode_to_air", out var next) || next.ValueKind != JsonValueKind.Object)
        {
            return false;
        }
        var (season, number) = (Tmdb.Int(next, "season_number") ?? 0, Tmdb.Int(next, "episode_number") ?? 0);
        if (have.Contains((season, number)))
        {
            // On the day it airs TMDB still calls it the next one. The finale is the end all the same.
            var count = Tmdb.List(d, "seasons").Where(s => Tmdb.Int(s, "season_number") == season).Select(s => Tmdb.Int(s, "episode_count")).FirstOrDefault();
            return Tmdb.Str(next, "episode_type") != "finale" && !(count > 0 && number >= count);
        }
        // Libraries that number a show otherwise than TMDB (anime) go by the date.
        return season <= have.Max(e => e.Season)
            || DateTime.TryParseExact(Tmdb.Str(next, "air_date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day <= today.AddDays(14);
    }

    // ---------------- endpoints ----------------

    /// <summary>Titles waiting for an answer. Only admins get them.</summary>
    internal int Open(Account me) => me.IsAdmin ? requests.All.Count(r => r.IsOpen) : 0;

    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static PairedDevice Dev(HttpContext ctx) => (PairedDevice)ctx.Items["device"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    public void Map(WebApplication app)
    {
        app.MapGet("/api/discover", (HttpContext ctx) => Results.Ok(new
        {
            ready = tmdb.Ready,
            genres = Genres.Select(g => new { g.Id, g.Name }),
            openRequests = Open(Me(ctx)),
        }));

        app.MapGet("/api/discover/home", async (CancellationToken ct) =>
        {
            var lists = await BrowseListsAsync(ct);
            var rows = await Task.WhenAll(lists.Select(async l =>
            {
                try
                {
                    return new RowDto(l.Id, l.Title, false, Cards(await tmdb.GetAsync(l.Path, Lists, ct, l.Query), l.Kind));
                }
                catch (TmdbException e) when (!e.BadKey)
                {
                    return new RowDto(l.Id, l.Title, false, []);  // one list failing doesn't take the page with it
                }
            }));
            return Results.Ok(rows.Where(r => r.Items.Count > 0));
        });

        app.MapGet("/api/discover/list/{id}", async (string id, string? kind, int? page, CancellationToken ct) =>
        {
            var p = Math.Clamp(page ?? 1, 1, 500);
            var genre = Genres.FirstOrDefault(g => g.Id == id);
            BrowseList? list;
            if (genre != null)
            {
                var type = kind == "tv" && genre.Tv != null || genre.Movie == null ? "tv" : "movie";
                var number = (type == "tv" ? genre.Tv : genre.Movie)!.Value.ToString(CultureInfo.InvariantCulture);
                list = new(id, genre.Name, type, $"/3/discover/{type}", [("with_genres", number), ("sort_by", "popularity.desc")]);
            }
            else
            {
                list = (await BrowseListsAsync(ct)).FirstOrDefault(l => l.Id == id);
            }
            if (list == null)
            {
                return Results.NotFound();
            }
            var r = await tmdb.GetAsync(list.Path, Lists, ct, [.. list.Query, ("page", p.ToString(CultureInfo.InvariantCulture))]);
            return Results.Ok(new
            {
                title = list.Title, kind = list.Kind, both = genre is { Movie: not null, Tv: not null },
                items = Cards(r, list.Kind), page = p, pages = Math.Min(500, Tmdb.Int(r, "total_pages") ?? 1),
            });
        });

        app.MapGet("/api/discover/search", async (string q, int? page, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(q))
            {
                return Results.Ok(new { items = Array.Empty<ItemDto>(), people = Array.Empty<object>(), page = 1, pages = 1 });
            }
            var p = Math.Clamp(page ?? 1, 1, 500);
            // Titles are matched by original, translated and other known names (so anime is found by its Japanese or English name).
            var r = await tmdb.GetAsync("/3/search/multi", Lists, ct, ("query", q.Trim()[..Math.Min(q.Trim().Length, 200)]), ("include_adult", "true"), ("page", p.ToString(CultureInfo.InvariantCulture)));
            return Results.Ok(new
            {
                items = Cards(r),
                people = Tmdb.List(r, "results").Where(x => Tmdb.Str(x, "media_type") == "person").Select(x => PersonDto(x, Tmdb.Str(x, "known_for_department"), "Person")),
                page = p, pages = Math.Min(500, Tmdb.Int(r, "total_pages") ?? 1),
            });
        });

        app.MapGet("/api/discover/person/{id:int}", async (int id, CancellationToken ct) =>
        {
            var d = await tmdb.GetAsync($"/3/person/{id}", Details, ct, ("append_to_response", "combined_credits"));
            var credits = d.TryGetProperty("combined_credits", out var cc) ? cc : default;
            var directs = Tmdb.Str(d, "known_for_department") == "Directing";
            var acted = Tmdb.List(credits, "cast");
            var made = Tmdb.List(credits, "crew").Where(c => Tmdb.Str(c, "job") is "Director" or "Writer" or "Creator" or "Screenplay");
            var items = (directs ? made.Concat(acted) : acted.Concat(made))
                .OrderByDescending(c => (Tmdb.Num(c, "vote_count") ?? 0) * (directs && Tmdb.Str(c, "job") == "Director" ? 10 : 1))
                .Select(c => Card(c)).OfType<ItemDto>().DistinctBy(i => i.Id).Take(120).ToList();
            return Results.Ok(new { name = Tmdb.Str(d, "name"), photo = Tmdb.Image(Tmdb.Str(d, "profile_path"), "w342"), bio = Tmdb.Str(d, "biography"), known = Tmdb.Str(d, "known_for_department"), items });
        });

        // What TMDB adds to a title the library has: a trailer and seasons that are missing.
        app.MapGet("/api/discover/about", async (string id, CancellationToken ct) =>
        {
            if (!tmdb.Ready || Cur.Host.Library.Find(id) is not { } item || _index.TmdbIdOf(item) is not { } n)
            {
                return Results.Ok(null);
            }
            var t = new TitleId(item.Kind, n);
            return Results.Ok(About(t, await DetailsAsync(t, ct), item));
        });

        app.MapGet("/api/discover/img/{size}/{name}", async (string size, string name, HttpContext ctx) =>
        {
            if (await tmdb.ImageFileAsync(size, name, ctx.RequestAborted) is not { } file)
            {
                return Results.NotFound();
            }
            ctx.Response.Headers.CacheControl = "private, max-age=604800, immutable";
            return Results.File(file, name.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "image/jpeg");
        });

        app.MapPost("/api/admin/tmdb", async (KeyBody b, CancellationToken ct) =>
        {
            try
            {
                await tmdb.SetKeyAsync(b.Key ?? "", ct);
            }
            catch (TmdbException e)
            {
                return Error(e.Message);
            }
            _index.Refresh();
            return Results.Ok(new { ready = true });
        });
        app.MapDelete("/api/admin/tmdb", () =>
        {
            tmdb.ClearKey();
            return Results.Ok(new { ready = false });
        });

        MapRequests(app);
        MapPush(app);
    }

    // ---------------- requests ----------------

    /// <summary>People who left don't count.</summary>
    private int Votes(MediaRequest r) => r.People.Count(p => accounts.Get(p) != null);

    /// <summary>Open requests are for everyone to see and vote on, but only admins see who wants what. Answered ones are the admins' own record,
    /// and a kids account sees only what it asked for.</summary>
    private IEnumerable<MediaRequest> Visible(Account me) =>
        requests.All.Where(r => me.IsAdmin || (me.Role == Role.Kids ? r.People.Contains(me.Id) : true) && r.IsOpen);

    /// <summary>Most wanted first, and of those the one that has waited longest.</summary>
    private IEnumerable<MediaRequest> Wanted(Account me) =>
        Visible(me).OrderByDescending(r => r.IsOpen).ThenByDescending(r => r.IsOpen ? Votes(r) : 0).ThenBy(r => r.IsOpen ? r.Asked.Ticks : -(r.Closed ?? r.Asked).Ticks);

    /// <summary>How many open requests there are to see. Null when titles can't be asked for here.</summary>
    internal int? Wishes(Account me) => Visible(me).Count(r => r.IsOpen) is var n && (n > 0 || tmdb.Ready) ? n : null;

    private object RequestDto(MediaRequest r, Account me)
    {
        MediaItem? mine = Parse(Prefix + r.Id) is { } t ? _index.Find(Cur.Host.Library, t.Kind, t.Id, r.Title, null, r.Year) : null;
        return new
        {
            r.Id, r.Title, r.Year, r.Kind, r.Poster, r.Seasons, r.Asked, r.Status, r.Closed,
            itemId = mine?.Id ?? Prefix + r.Id,
            people = me.IsAdmin ? r.People.Select(p => accounts.Get(p)?.Name ?? "Someone who left") : [],
            mine = r.People.Contains(me.Id),
            votes = Votes(r),
        };
    }

    private void MapRequests(WebApplication app)
    {
        app.MapGet("/api/requests", async (HttpContext ctx) =>
        {
            await CheckArrivedAsync();
            var me = Me(ctx);
            return Results.Ok(Wanted(me).Select(r => RequestDto(r, me)));
        });

        app.MapPost("/api/requests", async (HttpContext ctx, RequestBody b, CancellationToken ct) =>
        {
            if (Parse(b.Id) is not { } t)
            {
                return Results.NotFound();
            }
            var me = Me(ctx);
            // Title, year and seasons come from TMDB, never from the browser.
            var d = await DetailsAsync(t, ct);
            var title = Tmdb.Str(d, "title") ?? Tmdb.Str(d, "name") ?? "";
            var year = Tmdb.Year(Tmdb.Str(d, "release_date") ?? Tmdb.Str(d, "first_air_date"));
            var known = Tmdb.List(d, "seasons").Select(s => Tmdb.Int(s, "season_number")).OfType<int>().Where(n => n > 0).ToHashSet();
            var seasons = (b.Seasons ?? []).Where(known.Contains).Distinct().Order().ToList();
            if (Owned(t, d, title, year) is { } mine)
            {
                seasons = seasons.Except(OwnedSeasons(mine)).ToList();
                if (seasons.Count == 0)
                {
                    return Error("That’s already in Lightcone.");
                }
            }
            if (requests.All.Count(r => r.IsOpen && r.People[0] == me.Id && r.Id != t.Key) >= 50)
            {
                return Error("You have 50 open requests. Take one back before asking for more.");
            }
            var made = requests.Add(me.Id, t.Key, title, year, t.Kind.ToString().ToLowerInvariant(), Tmdb.Image(Tmdb.Str(d, "poster_path"), "w342"), seasons, out var news);
            if (news)
            {
                AppLog.Info($"requests: {me.Username} asked for {t.Key}");
                var admins = accounts.All.Where(a => a.IsAdmin).Select(a => a.Id).ToList();
                foreach (var a in admins.Where(a => a != me.Id))
                {
                    notices.Add(a, "wish", Prefix + made.Id, me.Id, title: Describe(made with { Seasons = seasons }), poster: made.Poster);
                }
                Notify(admins, new PushMessage("New request", $"{me.Name} would like {Describe(made with { Seasons = seasons })}", "/ballot", "request:" + made.Id));
            }
            return Results.Ok(RequestDto(made, me));
        });

        // Wanting what someone already asked for is a vote. It tells nobody.
        app.MapPost("/api/requests/vote", (HttpContext ctx, RequestVoteBody b) =>
        {
            var me = Me(ctx);
            return Visible(me).Any(r => r.Id == b.Id) && requests.Vote(b.Id, me.Id, b.On)
                ? Results.Ok(requests.Get(b.Id) is { } r ? RequestDto(r, me) : null)
                : Error("That request isn’t open any more.", 404);
        });

        app.MapDelete("/api/requests", (HttpContext ctx, string id) =>
            requests.Withdraw(id, Me(ctx).Id) ? Results.Ok() : Results.NotFound());

        app.MapPost("/api/admin/requests", (HttpContext ctx, RequestStatusBody b) =>
        {
            if (b.Status == "removed")
            {
                return requests.Remove(b.Id) ? Results.Ok() : Results.NotFound();
            }
            if (b.Status is not ("declined" or "available"))
            {
                return Error("Unknown status.");
            }
            if (requests.Close(b.Id, b.Status) is not { } r)
            {
                return Results.NotFound();
            }
            var me = Me(ctx);
            Answered(r, r.People.Where(p => p != me.Id).ToList());
            return Results.Ok(RequestDto(r, me));
        });
    }

    /// <summary>Tells the people who asked that it has arrived, or won't be added.</summary>
    private void Answered(MediaRequest r, IReadOnlyCollection<string> people)
    {
        var ready = r.Status == "available";
        foreach (var p in people)
        {
            notices.Add(p, ready ? "ready" : "declined", Prefix + r.Id, title: Describe(r), poster: r.Poster);
        }
        Notify(people, ready ? new PushMessage("Ready to watch", $"{Describe(r)} is in Lightcone now.", "/item/" + Uri.EscapeDataString(Prefix + r.Id), "request:" + r.Id)
            : new PushMessage("Request declined", $"{Describe(r)} won’t be added.", "/notifications", "request:" + r.Id));
    }

    internal static string Describe(MediaRequest r) =>
        r.Title + (r.Year is { } y ? $" ({y})" : "") + (r.Seasons.Count switch
        {
            0 => "",
            1 => $", season {r.Seasons[0]}",
            _ => $", seasons {string.Join(", ", r.Seasons.SkipLast(1))} and {r.Seasons[^1]}",
        });

    private void Notify(IReadOnlyCollection<string> to, PushMessage message)
    {
        if (to.Count > 0)
        {
            _ = Task.Run(() => push.SendAsync(to, message, SignedIn));
        }
    }

    private bool SignedIn(string deviceId) => pairing.Devices.Any(d => d.Id == deviceId && d.AccountId != null);

    private readonly SemaphoreSlim _checking = new(1, 1);

    /// <summary>Closes requests whose title has landed in the library of someone who asked, and tells them.</summary>
    private async Task CheckArrivedAsync()
    {
        if (!await _checking.WaitAsync(0))
        {
            return;
        }
        try
        {
            foreach (var r in requests.All.Where(r => r.IsOpen))
            {
                if (Parse(Prefix + r.Id) is not { } t)
                {
                    continue;
                }
                foreach (var person in r.People)
                {
                    if (accounts.Get(person) is not { } a)
                    {
                        continue;
                    }
                    var library = households.Get(a).Host.Library;
                    if (_index.Find(library, t.Kind, t.Id, r.Title, null, r.Year) is { } item && (r.Seasons.Count == 0 || OwnedSeasons(item, library).IsSupersetOf(r.Seasons)))
                    {
                        Answered(requests.Close(r.Id, "available") ?? r, r.People);
                        break;
                    }
                }
            }
        }
        finally
        {
            _checking.Release();
        }
    }

    /// <summary>Watches for requested titles arriving, and keeps the cache small.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            for (var n = 0; ; n++)
            {
                await Task.Delay(TimeSpan.FromMinutes(3), ct);
                try
                {
                    await CheckArrivedAsync();
                    if (n % 480 == 0)
                    {
                        tmdb.Prune();
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    AppLog.Warn($"discover: {e.GetType().Name}: {e.Message}");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    // ---------------- notifications ----------------

    private void MapPush(WebApplication app)
    {
        app.MapGet("/api/push", (HttpContext ctx) => Results.Ok(new { key = push.PublicKey, on = push.Has(Dev(ctx).Id, Me(ctx).Id) }));
        app.MapPost("/api/push", (HttpContext ctx, PushBody b) =>
            push.Add(Dev(ctx).Id, Me(ctx).Id, b.Endpoint, b.P256dh, b.Auth) ? Results.Ok() : Error("This browser’s notification service isn’t supported."));
        app.MapDelete("/api/push", (HttpContext ctx) =>
        {
            push.Remove(Dev(ctx).Id);
            return Results.Ok();
        });
        app.MapPost("/api/push/test", async (HttpContext ctx) =>
            await push.SendAsync([Me(ctx).Id], new PushMessage("Lightcone", "Notifications work on this device.", "/notifications", "test"), SignedIn, Dev(ctx).Id) > 0
                ? Results.Ok()
                : Error("The push service didn’t take the test. Turn notifications off and on again."));
    }

    [GeneratedRegex(@"^[\w-]{6,20}$")]
    private static partial Regex VideoKey();
}
