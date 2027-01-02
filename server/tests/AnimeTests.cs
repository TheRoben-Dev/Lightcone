using System.Net;
using System.Text;
using System.Text.Json;
using Lightcone.Host;
using Lightcone.Host.Library;
using Lightcone.Web;
using Xunit;

public class AnimeTests
{
    private const string Titles = """
        <?xml version="1.0" encoding="utf-8"?>
        <anime-list>
          <anime anidbid="14107" tvdbid="348545" defaulttvdbseason="1" episodeoffset="" tmdbtv="85937" tmdbseason="1" tmdboffset="" tmdbid="" imdbid=""><name>Kimetsu no Yaiba</name></anime>
          <anime anidbid="15113" tvdbid="348545" defaulttvdbseason="0" episodeoffset="1" tmdbtv="" tmdbseason="" tmdboffset="" tmdbid="635302" imdbid="tt11032374"><name>Mugen Ressha Hen</name>
            <mapping-list><mapping anidbseason="1" tvdbseason="0">;1-2;</mapping></mapping-list></anime>
          <anime anidbid="69" tvdbid="81797" defaulttvdbseason="a" episodeoffset="" tmdbtv="37854" tmdbseason="a" tmdboffset="" tmdbid="" imdbid=""><name>One Piece</name></anime>
          <anime anidbid="219" tvdbid="76885" defaulttvdbseason="0" episodeoffset="" tmdbtv="30991" tmdbseason="0" tmdboffset="" tmdbid="" imdbid="tt0275277"><name>Tengoku no Tobira</name></anime>
          <anime anidbid="112" tvdbid="movie" defaulttvdbseason="1" episodeoffset="" tmdbtv="" tmdbseason="" tmdboffset="" tmdbid="129" imdbid="tt0245429"><name>Sen to Chihiro</name></anime>
        </anime-list>
        """;

    private static string Temp() => Directory.CreateTempSubdirectory("lc-anime").FullName;

    private sealed class Web(Func<string, string?> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct) => Task.FromResult(
            answer(req.RequestUri!.AbsolutePath) is { } body ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8) } : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private static async Task<AnimeLists> Lists(string? guide = null, string? data = null)
    {
        var lists = new AnimeLists(new HttpClient(new Web(p => p.EndsWith(".xml") ? Titles : guide ?? """[{"slug":"x","episodes":[]}]""")), data ?? Temp(), Temp(), "http://lists.test");
        Assert.True(await lists.UpdateAsync(default));
        return lists;
    }

    private static MediaItem Item(string id, MediaKind kind, string title = "", string? tmdb = null, string? imdb = null, string? tvdb = null, string[]? genres = null, string[]? countries = null) => new()
    {
        Id = "t:" + id, Title = title.Length > 0 ? title : id, Kind = kind, Year = 2019, SourceId = "t", SourceName = "Test", TmdbId = tmdb, ImdbId = imdb, TvdbId = tvdb, Genres = genres ?? [], Countries = countries ?? [],
    };

    private static MediaItem Episode(int n, int? season = 1, int? index = null, DateTime? aired = null, string? title = null, string show = "t:show") => new()
    {
        Id = $"t:s{season}e{index ?? n}", Title = title ?? $"Episode {n}", Kind = MediaKind.Episode, ParentId = show, Season = season, Index = index ?? n, Aired = aired, SourceId = "t", SourceName = "Test", PlayUrl = "file:///x",
    };

    private static GuideEpisode Guide(int n, string? arc = null, bool filler = false, DateTime? aired = null) => new(n, $"Episode {n}", arc, filler, aired);

    [Fact]
    public async Task Japanese_animation_is_recognised_and_nothing_else()
    {
        var l = await Lists();
        Assert.True(l.IsAnime(Item("1", MediaKind.Show, tvdb: "348545")));
        Assert.True(l.IsAnime(Item("2", MediaKind.Show, tmdb: "37854")));
        Assert.True(l.IsAnime(Item("3", MediaKind.Movie, tmdb: "129")));
        Assert.True(l.IsAnime(Item("4", MediaKind.Movie, imdb: "tt0275277")));
        Assert.True(l.IsAnime(Item("5", MediaKind.Movie, genres: ["Animation"], countries: ["Japan"])));
        Assert.True(l.IsAnime(Item("6", MediaKind.Show, genres: ["Anime"])));
        Assert.False(l.IsAnime(Item("7", MediaKind.Show, "One Piece", tmdb: "111110", genres: ["Action & Adventure"], countries: ["Japan"])));   // the live-action one
        Assert.False(l.IsAnime(Item("8", MediaKind.Show, "Gravity Falls", tmdb: "40075", genres: ["Animation"], countries: ["United States of America"])));
        Assert.False(l.IsAnime(Item("9", MediaKind.Movie, tmdb: "37854")));                                                                        // a show's number on a film
        Assert.False(l.IsAnime(Item("10", MediaKind.Movie, genres: ["Drama"], countries: ["Japan"])));
        Assert.Equal(2, l.Series(348545).Count);
    }

    [Fact]
    public async Task The_owner_can_move_a_title_and_it_is_remembered()
    {
        var data = Temp();
        var l = await Lists(data: data);
        var show = Item("8", MediaKind.Show, tmdb: "40075");
        l.Move(show, true);
        Assert.True(l.IsAnime(show));
        Assert.True((await Lists(data: data)).IsAnime(show));
        l.Move(show, false);
        Assert.False(l.IsAnime(show));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(data, "anime.json")).Replace("\n", "").Trim());
    }

    [Fact]
    public async Task A_broken_download_keeps_the_copy_that_works()
    {
        var (data, cache, good) = (Temp(), Temp(), true);
        var http = new HttpClient(new Web(p => p.EndsWith(".xml") ? good ? Titles : "<anime-list>oops" : """[{"slug":"x","episodes":[]}]"""));
        Assert.True(await new AnimeLists(http, data, cache, "http://lists.test").UpdateAsync(default));
        good = false;
        File.SetLastWriteTimeUtc(Path.Combine(cache, "anime", "anime-list-master.xml"), DateTime.UtcNow.AddDays(-30));
        var again = new AnimeLists(http, data, cache, "http://lists.test");
        Assert.False(await again.UpdateAsync(default));
        Assert.True(again.IsAnime(Item("1", MediaKind.Show, tvdb: "348545")));
    }

    [Fact]
    public void Air_dates_place_episodes_whatever_the_seasons_are_called()
    {
        var start = new DateTime(2000, 1, 1);
        var guide = Enumerable.Range(1, 120).Select(n => Guide(n, aired: start.AddDays(7 * n))).ToList();
        // Cut into seasons of 50, numbered from 1 again, a day off, and starting at episode 11.
        var eps = Enumerable.Range(11, 100).Select(n => Episode(n, (n - 1) / 50 + 1, (n - 1) % 50 + 1, start.AddDays(7 * n + 1))).ToList();
        var numbers = AnimeNumbers.Match(eps, guide)!;
        Assert.All(eps.Zip(Enumerable.Range(11, 100)), x => Assert.Equal(x.Second, numbers[x.First.Id]));
        Assert.Null(AnimeNumbers.Match(eps.Select(e => e with { Aired = e.Aired!.Value.AddYears(12), Title = "Other" }).ToList(), guide));
    }

    [Fact]
    public void Without_dates_the_numbers_have_to_be_backed_up()
    {
        var guide = Enumerable.Range(1, 120).Select(n => Guide(n)).ToList();
        var straight = Enumerable.Range(1, 120).Select(n => Episode(n, n <= 61 ? 1 : 2)).ToList();                       // season 2 starts at 62
        Assert.Equal(62, AnimeNumbers.Match(straight, guide)!["t:s2e62"]);
        var again = Enumerable.Range(1, 120).Select(n => Episode(n, n <= 61 ? 1 : 2, n <= 61 ? n : n - 61)).ToList();   // season 2 starts at 1
        Assert.Equal(62, AnimeNumbers.Match(again, guide)!["t:s2e1"]);
        Assert.Null(AnimeNumbers.Match(again.Take(80).Select(e => e with { Title = "Something else" }).ToList(), guide));
    }

    [Fact]
    public void A_flashback_inside_an_arc_belongs_to_it()
    {
        var guide = Enumerable.Range(1, 60).Select(n => Guide(n, n <= 20 ? "First" : n is 30 or 31 ? "Flashback" : n <= 50 ? "Second" : null)).ToList();
        Assert.Equal([("First", 1, 20), ("Second", 21, 50), (null, 51, 60)], AnimeNumbers.Arcs(guide).Select(a => (a.Name, a.First, a.Last)));
    }

    [Fact]
    public async Task Filler_is_passed_over_only_when_asked()
    {
        var guide = """[{"slug":"one-piece","episodes":[""" + string.Join(",", Enumerable.Range(1, 5).Select(n => $$"""{"number":{{n}},"title":"Episode {{n}}","arc":"A","type":"{{(n is 2 or 3 ? "Filler" : "Canon")}}","airDate":null}""")) + "]}]";
        var lists = await Lists(guide);
        var tmdb = new Tmdb(new HttpClient(), Temp(), Temp(), "en", "US");
        var anime = new Anime(lists, tmdb, new Discover(tmdb, new Requests(Path.Combine(Temp(), "r.json")), null!, null!, null!, null!, null!));
        var lib = new MediaLibrary(new ProgressStore(Path.Combine(Temp(), "progress.json")));
        var show = Item("show", MediaKind.Show, "One Piece", tvdb: "81797");
        lib.Add(new Source([show, .. Enumerable.Range(1, 5).Select(n => Episode(n))]));
        anime.Attach(lib);
        lib.SetWatched(lib.Find("t:s1e1")!, true);
        Assert.Equal("t:s1e2", lib.NextToPlay(show)?.Id);
        lib.Lists.RememberSkips(show.Id, filler: true);
        Assert.Equal("t:s1e4", lib.NextToPlay(show)?.Id);
        Assert.Equal("t:s1e4", lib.NextAfter(lib.Find("t:s1e1")!)?.Id);
        Assert.Equal("t:s1e4", lib.UpNext().Single().Id);
    }

    [Fact]
    public async Task Anime_leaves_the_genre_shelves_of_movies_and_shows()
    {
        var lists = await Lists();
        var lib = new MediaLibrary(new ProgressStore(Path.Combine(Temp(), "progress.json")));
        var anime = Enumerable.Range(1, 5).Select(n => Item("a" + n, MediaKind.Movie, "Anime " + (char)('A' + n), genres: ["Animation", "Fantasy"], countries: ["Japan"]) with { Collections = ["Ghibli"] });
        var other = Enumerable.Range(1, 5).Select(n => Item("m" + n, MediaKind.Movie, "Film " + (char)('A' + n), genres: ["Fantasy"]));
        lib.Add(new Source([.. anime, .. other]));
        Assert.Equal(10, lib.CollectionItems("collection:auto:movies:genre:fantasy").Count);
        lib.Anime = lists.IsAnime;
        lib.NotifyChanged();
        Assert.Equal(5, lib.CollectionItems("collection:auto:movies:genre:fantasy").Count);
        Assert.DoesNotContain(lib.CollectionShelves(MediaKind.Movie).SelectMany(r => r.Items), c => c.Title == "Ghibli");
        Assert.Contains(lib.AnimeCollections(), c => c.Title == "Ghibli");
    }

    [Theory]
    [InlineData("2023-09-29", "2023-4")]
    [InlineData("2023-12-28", "2024-1")]
    [InlineData("2024-04-06", "2024-2")]
    public void A_premiere_counts_for_the_season_it_opens(string day, string season) => Assert.Equal(season, Anime.SeasonOf(DateTime.Parse(day), 1990));

    [Fact]
    public void Details_name_the_studio_and_not_the_sponsors()
    {
        using var d = JsonDocument.Parse("""
            {"original_language":"ja","original_name":"葬送のフリーレン","first_air_date":"2023-09-29","production_companies":[{"name":"Aniplex"},{"name":"MADHOUSE"},{"name":"TOHO"}],
             "keywords":{"results":[{"name":"shounen"},{"name":"elves"}]},"last_episode_to_air":{"air_date":"2026-12-25","season_number":2,"episode_number":9},
             "next_episode_to_air":{"air_date":"2027-01-01","season_number":2,"episode_number":10,"episode_type":"finale"},"seasons":[{"season_number":0},{"season_number":1,"name":"Season 1","episode_count":28,"air_date":"2023-09-29"}]}
            """);
        var i = Anime.Read(d.RootElement, MediaKind.Show);
        Assert.Equal(("葬送のフリーレン", "Madhouse", true), (i.Japanese, i.Studio, i.Airing));
        Assert.Equal(["Shōnen"], i.Genres);
        Assert.Equal([9, 10], i.Dates.Select(x => x.Episode));
        Assert.True(i.Dates[1].Last);
        Assert.Single(i.Seasons);
        Assert.Equal("Pierrot", AnimeStudios.Pick(["Studio Pierrot"]));
        Assert.Equal("Toei Animation", AnimeStudios.Pick(["Shueisha", "Toei Animation"]));
        Assert.Null(AnimeStudios.Pick(["Shueisha", "TV Tokyo"]));
    }

    [Theory]
    [InlineData("jpn", "eng", true, false)]
    [InlineData("jpn eng", "eng", true, true)]
    [InlineData("eng", "", false, true)]
    [InlineData("jpn", "", false, false)]
    [InlineData("und", "und", true, false)]
    [InlineData("und", "", null, null)]
    [InlineData("eng", "eng", false, true)]
    public void Files_say_whether_a_title_is_here_subbed_or_dubbed(string audio, string subtitles, bool? subbed, bool? dubbed)
    {
        static string[] L(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal((subbed, dubbed, false), AnimeTracks.Versions([new TrackLanguages(L(audio), L(subtitles))]));
        Assert.Equal((null, null, false), AnimeTracks.Versions([]));
    }

    [Fact]
    public void A_series_with_only_some_seasons_dubbed_counts_as_both_and_says_so() =>
        Assert.Equal((true, true, true), AnimeTracks.Versions([new(["jpn", "eng"], ["eng"]), new(["jpn"], ["eng"])]));

    [Fact]
    public void Subbed_and_dubbed_choose_audio_and_subtitles()
    {
        var s = new AppSettings { AudioLanguages = ["en"], SubtitleLanguages = ["sv"], AnimeAudio = "sub" };
        Assert.Equal("jpn", AnimeTracks.Audio(null, s, true)[0]);
        Assert.Equal(["en"], AnimeTracks.Audio(null, s, false));
        var (c, signs) = AnimeTracks.Subtitles(null, s, true, "jpn");
        Assert.Equal(("sv", false, false), (c!.Subtitle, c.SubtitlesOff, signs));
        var dub = s with { AnimeAudio = "dub" };
        Assert.Equal("en", AnimeTracks.Audio(null, dub, true)[0]);
        (c, signs) = AnimeTracks.Subtitles(null, dub, true, "eng");
        Assert.Equal((true, true), (c!.SubtitlesOff, signs));
        Assert.Equal("sv", AnimeTracks.Subtitles(null, dub, true, "jpn").Choice!.Subtitle);              // no dub in the file: subtitles after all
        var picked = new TrackChoice("eng", "fre", false);
        Assert.Same(picked, AnimeTracks.Subtitles(picked, s, true, "eng").Choice);                          // picked by hand stays
        Assert.Null(AnimeTracks.Subtitles(null, s with { AnimeAudio = "" }, true, "jpn").Choice);
        Assert.Equal("dub", AnimeTracks.Style("eng", "sub"));
    }

    [Theory]
    [InlineData("Season 3", null)]
    [InlineData("Säsong 2", null)]
    [InlineData("Specials", "Specials")]
    [InlineData("Entertainment District Arc", "Entertainment District Arc")]
    public void Seasons_with_a_name_use_it(string title, string? name) => Assert.Equal(name, Anime.Named(title));

    private sealed class Source(IReadOnlyList<MediaItem> items) : IMediaSource
    {
        public string Id => "t";
        public string Name => "Test";
        public string Type => "Folder";
        public IReadOnlyList<MediaItem> Items => items;
    }
}
