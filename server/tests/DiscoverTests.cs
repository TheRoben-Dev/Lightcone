using System.Net;
using System.Security.Cryptography;
using System.Text;
using Lightcone.Host.Library;
using Lightcone.Web;
using Xunit;

public class DiscoverTests
{
    private sealed class FakeTmdb(Func<HttpRequestMessage, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            lock (Asked)
            {
                Asked.Add(req.RequestUri!.PathAndQuery);
            }
            var (code, body) = answer(req);
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private const string Key = "0123456789abcdef0123456789abcdef";

    private static string Temp() => Directory.CreateTempSubdirectory("lc-discover").FullName;

    private static MediaItem Item(string id, MediaKind kind, string title, int? year, string? tmdb = null, string? imdb = null, string? tvdb = null) =>
        new() { Id = "t:" + id, Title = title, Kind = kind, Year = year, SourceId = "t", SourceName = "Test", TmdbId = tmdb, ImdbId = imdb, TvdbId = tvdb };

    private static MediaLibrary Library(params MediaItem[] items)
    {
        var lib = new MediaLibrary(new ProgressStore(Path.Combine(Temp(), "progress.json")));
        lib.Add(new FakeSource(items));
        return lib;
    }

    [Fact]
    public void Titles_match_by_id_first_and_by_name_only_without_one()
    {
        var index = new LibraryIndex(new Tmdb(new HttpClient(), Temp(), Temp(), "en", "US"));
        var lib = Library(
            Item("1", MediaKind.Movie, "The Matrix", 1999, tmdb: "603"),
            Item("2", MediaKind.Show, "Severance", 2022),
            Item("3", MediaKind.Movie, "Dune", 1984, tmdb: "841"));
        Assert.Equal("t:1", index.Find(lib, MediaKind.Movie, 603, "Matrix", null, 1999)?.Id);
        Assert.Null(index.Find(lib, MediaKind.Show, 603, "Something", null, 1999));       // same number, but a show
        Assert.Equal("t:2", index.Find(lib, MediaKind.Show, 95396, "SEVERANCE", null, 2022)?.Id);
        Assert.Null(index.Find(lib, MediaKind.Show, 1, "Severance", null, 2006));         // another year
        Assert.Null(index.Find(lib, MediaKind.Movie, 95396, "Severance", null, 2022));    // another kind
        Assert.Null(index.Find(lib, MediaKind.Movie, 438631, "Dune", null, 1984));        // its id says it's another film
    }

    [Fact]
    public void Only_movies_and_shows_can_ever_match()
    {
        var index = new LibraryIndex(new Tmdb(new HttpClient(), Temp(), Temp(), "en", "US"));
        foreach (var kind in Enum.GetValues<MediaKind>().Where(k => k is not (MediaKind.Movie or MediaKind.Show)))
        {
            var lib = Library(Item("1", kind, "Fortnite", 2017, tmdb: "77"));
            Assert.Null(index.Find(lib, MediaKind.Movie, 77, "Fortnite", null, 2017));
            Assert.Null(index.Find(lib, MediaKind.Show, 77, "Fortnite", null, 2017));
        }
    }

    [Fact]
    public async Task Tvdb_ids_are_looked_up_and_then_match()
    {
        var fake = new FakeTmdb(r => (HttpStatusCode.OK, r.RequestUri!.AbsolutePath == "/3/find/81797" ? """{"tv_results":[{"id":37854}],"movie_results":[]}""" : "{}"));
        var tmdb = new Tmdb(new HttpClient(fake), Temp(), Temp(), "en", "US");
        await tmdb.SetKeyAsync(Key, default);
        var index = new LibraryIndex(tmdb);
        var lib = Library(Item("1", MediaKind.Show, "ONE PIECE (JP)", 1999, tvdb: "81797"));
        MediaItem? hit = null;
        for (var i = 0; i < 100 && hit == null; i++)
        {
            hit = index.Find(lib, MediaKind.Show, 37854, "One Piece", "ワンピース", 1999);
            await Task.Delay(20);
        }
        Assert.Equal("t:1", hit?.Id);
        Assert.Equal(37854, index.TmdbIdOf(hit!));
    }

    [Fact]
    public void Missing_seasons_are_only_named_when_the_numbering_agrees()
    {
        var aired = new Dictionary<int, int> { [1] = 10, [2] = 10, [3] = 8 };
        Assert.Equal([2, 3], Discover.Compare(aired, new Dictionary<int, int> { [1] = 10 }));
        Assert.Empty(Discover.Compare(aired, new Dictionary<int, int> { [1] = 28 }));             // one long season holds it all
        Assert.Empty(Discover.Compare(aired, new Dictionary<int, int> { [1] = 5, [4] = 5 }));     // numbered another way
        Assert.Empty(Discover.Compare(aired, new Dictionary<int, int>()));
    }

    [Fact]
    public async Task Answers_are_cached_and_the_key_is_checked_and_kept_private()
    {
        var down = false;
        var fake = new FakeTmdb(r => down ? (HttpStatusCode.InternalServerError, "") : r.RequestUri!.Query.Contains(Key) ? (HttpStatusCode.OK, """{"results":[1]}""") : (HttpStatusCode.Unauthorized, "{}"));
        var (data, cache) = (Temp(), Temp());
        var tmdb = new Tmdb(new HttpClient(fake), data, cache, "en", "US");
        await Assert.ThrowsAsync<TmdbException>(() => tmdb.GetAsync("/3/x", TimeSpan.FromHours(1), default));
        Assert.Empty(fake.Asked);
        await Assert.ThrowsAsync<TmdbException>(() => tmdb.SetKeyAsync("not a key", default));
        Assert.True((await Assert.ThrowsAsync<TmdbException>(() => tmdb.SetKeyAsync(Key.Replace('0', '1'), default))).BadKey);
        Assert.False(tmdb.Ready);
        await tmdb.SetKeyAsync(Key, default);
        fake.Asked.Clear();
        await tmdb.GetAsync("/3/x", TimeSpan.FromHours(1), default, ("query", "a&b"));
        await tmdb.GetAsync("/3/x", TimeSpan.FromHours(1), default, ("query", "a&b"));
        Assert.Single(fake.Asked);
        Assert.Contains("query=a%26b", fake.Asked[0]);
        down = true;
        await tmdb.GetAsync("/3/x", TimeSpan.Zero, default, ("query", "a&b"));  // TMDB is down: the old answer is used
        Assert.True(new Tmdb(new HttpClient(fake), data, cache, "en", "US").Ready);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(data, "tmdb.json")));
        }
    }

    [Theory]
    [InlineData("/abcdefgh1234.jpg", true)]
    [InlineData("/../../etc/passwd", false)]
    [InlineData("/abcdefgh1234.svg", false)]
    [InlineData(null, false)]
    public void Artwork_links_only_take_tmdb_file_names(string? path, bool ok) => Assert.Equal(ok, Tmdb.Image(path, "w342") != null);

    [Fact]
    public void Requests_join_reopen_and_go_away()
    {
        var file = Path.Combine(Temp(), "requests.json");
        var r = new Requests(file);
        r.Add("a", "tv:1", "Show", 2020, "show", null, [4], out var news);
        Assert.True(news);
        r.Add("a", "tv:1", "Show", 2020, "show", null, [4], out news);
        Assert.False(news);
        Assert.Equal([4, 5], r.Add("b", "tv:1", "Show", 2020, "show", null, [5], out news).Seasons);
        Assert.True(news);
        Assert.Equal(["a", "b"], new Requests(file).Get("tv:1")!.People);
        Assert.Empty(r.Add("b", "tv:1", "Show", 2020, "show", null, [], out news).Seasons);
        r.Close("tv:1", "declined");
        Assert.Equal(["b"], r.Add("b", "tv:1", "Show", 2020, "show", null, [], out news).People);
        Assert.True(news);
        Assert.False(r.Withdraw("tv:1", "a"));
        Assert.True(r.Withdraw("tv:1", "b"));
        Assert.Empty(r.All);
    }

    [Fact]
    public void A_vote_joins_an_open_request_as_it_stands()
    {
        var r = new Requests(Path.Combine(Temp(), "requests.json"));
        Assert.False(r.Vote("tv:1", "b", true));
        r.Add("a", "tv:1", "Show", 2020, "show", null, [4], out _);
        Assert.True(r.Vote("tv:1", "b", true));
        Assert.True(r.Vote("tv:1", "b", true));
        Assert.Equal(["a", "b"], r.Get("tv:1")!.People);
        Assert.Equal([4], r.Get("tv:1")!.Seasons);
        // Asking for what is already asked for is a vote too: nothing new to tell the admins.
        r.Add("c", "tv:1", "Show", 2020, "show", null, [4], out var news);
        Assert.False(news);
        Assert.Equal(3, r.Get("tv:1")!.People.Count);
        foreach (var p in new[] { "a", "b", "c" })
        {
            Assert.True(r.Vote("tv:1", p, false));
        }
        Assert.Null(r.Get("tv:1"));
        r.Add("a", "tv:1", "Show", 2020, "show", null, [], out _);
        r.Close("tv:1", "declined");
        Assert.False(r.Vote("tv:1", "b", true));
    }

    [Fact]
    public void Requests_read_like_a_sentence()
    {
        var r = new MediaRequest("tv:1", "Severance", 2022, "show", null, [], [1, 2, 3], DateTime.UtcNow);
        Assert.Equal("Severance (2022), seasons 1, 2 and 3", Discover.Describe(r));
        Assert.Equal("Severance (2022), season 2", Discover.Describe(r with { Seasons = [2] }));
    }

    // The worked example in RFC 8291, appendix A.
    [Fact]
    public void Push_messages_are_encrypted_as_the_standard_says()
    {
        var pub = WebPush.From64("BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8");
        using var mine = ECDiffieHellman.Create(WebPush.Parameters(pub, WebPush.From64("yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw")));
        var got = WebPush.Encrypt("When I grow up, I want to be a watermelon"u8.ToArray(),
            WebPush.From64("BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4"),
            WebPush.From64("BTBZMqHH6r4Tts7J_aSIgg"), mine, WebPush.From64("DGv6ra1nlYgDCS1FRnbzlw"));
        Assert.Equal("DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN", WebPush.Url64(got));
    }

    [Theory]
    [InlineData("https://web.push.apple.com/abc", true)]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc", true)]
    [InlineData("http://web.push.apple.com/abc", false)]
    [InlineData("https://web.push.apple.com:8443/abc", false)]
    [InlineData("https://192.168.0.1/abc", false)]
    [InlineData("https://push.apple.com.evil.example/abc", false)]
    public void Only_real_push_services_are_called(string url, bool ok) => Assert.Equal(ok, WebPush.IsPushService(url));

    [Fact]
    public async Task A_push_is_signed_for_its_service_and_dropped_subscriptions_are_forgotten()
    {
        HttpStatusCode code = HttpStatusCode.Created;
        string? auth = null;
        var fake = new FakeTmdb(r => { auth = string.Join(' ', r.Headers.GetValues("Authorization")); return (code, ""); });
        var push = new WebPush(new HttpClient(fake), Temp());
        using var browser = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var key = WebPush.Url64(WebPush.Point(browser.ExportParameters(false).Q));
        Assert.False(push.Add("d1", "a", "https://10.0.0.1/x", key, WebPush.Url64(new byte[16])));
        Assert.True(push.Add("d1", "a", "https://web.push.apple.com/x", key, WebPush.Url64(new byte[16])));
        var msg = new PushMessage("New request", "Robin would like Heat (1995)", "/requests", "t");
        Assert.Equal(0, await push.SendAsync(["b"], msg, _ => true));
        Assert.Equal(1, await push.SendAsync(["a"], msg, _ => true));

        var jwt = auth!.Split("t=")[1].Split(',')[0].Split('.');
        Assert.Contains("\"aud\":\"https://web.push.apple.com\"", Encoding.UTF8.GetString(WebPush.From64(jwt[1])));
        using var ec = ECDsa.Create(WebPush.Parameters(WebPush.From64(push.PublicKey), null));
        Assert.True(ec.VerifyData(Encoding.ASCII.GetBytes(jwt[0] + "." + jwt[1]), WebPush.From64(jwt[2]), HashAlgorithmName.SHA256));

        code = HttpStatusCode.Gone;
        Assert.Equal(0, await push.SendAsync(["a"], msg, _ => true));
        Assert.False(push.Has("d1", "a"));
    }

    [Fact]
    public void Someone_with_two_roles_is_listed_once()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""
            {"cast":[{"id":1,"name":"Alva Berg","character":"Twin one"},{"id":2,"name":"Noel Strand","character":""},
                     {"id":1,"name":"Alva Berg","character":"Twin two"},{"id":1,"name":"Alva Berg","character":"Twin two"},{"id":2,"name":"Noel Strand","character":""}]}
            """);
        var cast = Discover.Cast(doc.RootElement);
        Assert.Equal([("Alva Berg", "Twin one / Twin two"), ("Noel Strand", null)], cast.Select(c => (Tmdb.Str(c.Who, "name"), c.Roles)));
    }

    private sealed class FakeSource(IReadOnlyList<MediaItem> items) : IMediaSource
    {
        public string Id => "t";
        public string Name => "Test";
        public string Type => "Folder";
        public IReadOnlyList<MediaItem> Items => items;
    }
}
