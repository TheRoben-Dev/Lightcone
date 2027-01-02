using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lightcone.Web;
using Xunit;

public class ControlsTests
{
    private static TaskTime? Read(string json) => TasksApi.Time(JsonDocument.Parse(json).RootElement);

    [Fact]
    public void TaskTimesGoThereAndBack()
    {
        List<TaskTime> times = [new("daily", At: 270, Limit: 240), new("weekly", At: 60, Day: 6), new("interval", Every: 360), new("startup")];
        var sent = TasksApi.Triggers(times, out var wrong);
        Assert.Equal("", wrong);
        Assert.Equal(times, sent!.Select(t => Read(JsonSerializer.Serialize(t))!));
    }

    [Theory]
    [InlineData("daily", 1440, null, null, null)]
    [InlineData("daily", null, null, null, null)]
    [InlineData("weekly", 60, 7, null, null)]
    [InlineData("weekly", 60, null, null, null)]
    [InlineData("interval", null, null, 0, null)]
    [InlineData("startup", null, null, null, 1)]
    [InlineData("hourly", 1, 1, 60, null)]
    public void OddTaskTimesAreRefused(string type, int? at, int? day, int? every, int? limit)
    {
        Assert.Null(TasksApi.Triggers([new(type, at, day, every, limit)], out var wrong));
        Assert.NotEqual("", wrong);
    }

    [Fact]
    public void ReadsBothLogs()
    {
        var all = LogsApi.Parse("half a line\n[2027-01-02 14:37:46.614 +00:00] [INF] [12] Emby.Server.TaskManager: Done\n[2027-01-02 14:37:47.000 +00:00] [ERR] [3] A.B: Broke\nSystem.Exception: no\n   at X\n"
            + "[14:38:45] [WRN] [24] Main: careful\n\n14:37:45.114 WARN server: hm\n");
        Assert.Equal(["info", "error", "warn", "warn"], all.Select(e => e.Level));
        Assert.Equal(("2027-01-02", "14:37:46", "TaskManager", "Done", null), (all[0].Day, all[0].Time, all[0].From, all[0].Text, all[0].More));
        Assert.Equal("System.Exception: no\n   at X", all[1].More);
        Assert.Equal((null, "14:38:45", "Main"), (all[2].Day, all[2].Time, all[2].From));
        Assert.Equal("server: hm", all[3].Text);
    }

    [Theory]
    [InlineData("GET /x?api_key=abc123&y=1", "GET /x?api_key=***&y=1")]
    [InlineData("ApiKey=abc", "ApiKey=***")]
    [InlineData("Token=\"abc\", Client", "Token=\"***\", Client")]
    [InlineData("\"Password\": \"hunter2\"", "\"Password\": \"***\"")]
    [InlineData("nothing here", "nothing here")]
    public void LogsHaveNoKeys(string line, string shown) => Assert.Equal(shown, LogsApi.Scrub(line));

    /// <summary>Jellyfin as the restart sees it: up, asked, away, up.</summary>
    private sealed class Fake(bool listens) : HttpMessageHandler
    {
        private int _away;
        public int Asked { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            if (r.Method == HttpMethod.Post)
            {
                Asked++;
                _away = listens ? 3 : 0;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent) { Content = new StringContent("") });
            }
            return Task.FromResult(_away-- > 0 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        }
    }

    private static async Task<(Restarter R, Fake F)> RestartAsync(bool listens)
    {
        var f = new Fake(listens);
        var r = new Restarter(new JellyfinAdmin("http://jf", Directory.CreateTempSubdirectory().FullName, new HttpClient(f)), new HostHelper("/nowhere"))
            { Beat = TimeSpan.FromMilliseconds(5), Going = TimeSpan.FromMilliseconds(200), Coming = TimeSpan.FromSeconds(5) };
        Assert.True(r.Start());
        Assert.False(r.Start());
        for (var n = 0; r.Busy && n < 500; n++)
        {
            await Task.Delay(10);
        }
        return (r, f);
    }

    [Fact]
    public async Task ARestartIsOverWhenJellyfinIsBack()
    {
        var (r, f) = await RestartAsync(true);
        Assert.Equal((false, null, 1), (r.Busy, r.Error, f.Asked));
    }

    [Fact]
    public async Task ARestartThatDoesNothingSaysSo()
    {
        var (r, _) = await RestartAsync(false);
        Assert.False(r.Busy);
        Assert.Contains("host helper", r.Error);
    }

    private static readonly JsonElement Sources = JsonDocument.Parse("""
        [{"Type":"Movie","MetadataFetchers":[{"Name":"TMDB","DefaultEnabled":true},{"Name":"OMDb","DefaultEnabled":true}],"ImageFetchers":[{"Name":"TMDB","DefaultEnabled":true},{"Name":"Embedded","DefaultEnabled":true}]},
         {"Type":"Other","MetadataFetchers":[{"Name":"TMDB","DefaultEnabled":true}],"ImageFetchers":[]}]
        """).RootElement;

    private static JsonElement Shown(JsonObject options) => JsonSerializer.SerializeToElement(ControlsApi.Read("movies", options, Sources));

    [Fact]
    public void ALibraryThatWasNeverChangedAsksEverySource()
    {
        var seen = Shown(JsonNode.Parse("""{"EnableRealtimeMonitor":true,"TypeOptions":[]}""")!.AsObject());
        Assert.True(seen.GetProperty("watch").GetBoolean());
        Assert.False(seen.GetProperty("previews").GetBoolean());
        Assert.True(seen.GetProperty("filePictures").GetBoolean());
        Assert.All(seen.GetProperty("sources").EnumerateArray(), x => Assert.True(x.GetProperty("On").GetBoolean()));
    }

    [Fact]
    public void LibraryOptionsChangeOnlyWhatWasAsked()
    {
        var options = JsonNode.Parse("""{"PathInfos":[{"Path":"/media"}],"SaveLocalMetadata":true,"TypeOptions":[{"Type":"Movie","MetadataFetchers":["TMDB"],"MetadataFetcherOrder":["TMDB","OMDb"],"ImageFetchers":["TMDB"],"ImageFetcherOrder":["TMDB","Embedded"],"ImageOptions":[{"Type":"Logo","Limit":1}]}]}""")!.AsObject();
        ControlsApi.Apply(options, new LibraryOptionsBody(true, null, null, null, null, null), Sources);
        Assert.Single(options["TypeOptions"]!.AsArray());   // nothing about sources was asked, so nothing is written down for them
        ControlsApi.Apply(options, new LibraryOptionsBody(null, null, null, 30, null, [new("OMDb", true), new("TMDB", true)]), Sources);
        var movie = options["TypeOptions"]![0]!;
        Assert.Equal(["OMDb", "TMDB"], movie["MetadataFetchers"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal(["TMDB"], movie["ImageFetchers"]!.AsArray().Select(x => x!.GetValue<string>()));   // stills stay off
        Assert.Equal("Logo", movie["ImageOptions"]![0]!["Type"]!.GetValue<string>());
        Assert.Equal("/media", options["PathInfos"]![0]!["Path"]!.GetValue<string>());
        Assert.True(options["SaveLocalMetadata"]!.GetValue<bool>());
        Assert.Equal((true, 30, "OMDb"), (Shown(options).GetProperty("previews").GetBoolean(), Shown(options).GetProperty("refreshDays").GetInt32(), Shown(options).GetProperty("sources")[0].GetProperty("Name").GetString()));
    }

    [Fact]
    public void TranscodingGoesThereAndBack()
    {
        var sent = ControlsApi.Changes(new TranscodingBody(true, "hable", ["av1", "hevc10", "h264"], true, 0, null, true))!;
        Assert.False(sent.ContainsKey("EnableThrottling"));
        sent["HardwareAccelerationType"] = "qsv";
        sent["EnableDecodingColorDepth10Vp9"] = false;
        var seen = JsonSerializer.SerializeToElement(ControlsApi.Transcoding(JsonSerializer.SerializeToElement(sent)));
        Assert.Equal(["h264", "hevc10", "av1"], seen.GetProperty("decode").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal((true, "hable", 0, -1), (seen.GetProperty("hardware").GetBoolean(), seen.GetProperty("toneMethod").GetString(), seen.GetProperty("threads").GetInt32(), sent["EncodingThreadCount"]!.GetValue<int>()));
        Assert.Null(ControlsApi.Changes(new TranscodingBody(null, "sepia", null, null, null, null, null)));
        Assert.Null(ControlsApi.Changes(new TranscodingBody(null, null, ["mp3"], null, null, null, null)));
    }

    [Theory]
    [InlineData("original", null, 90, "original")]
    [InlineData("original", "4000", 90, "4000")]
    [InlineData("original", "4000", 0, "4000")]   // nobody knows how big the file is
    [InlineData("original", "4000", 3, "original")]
    [InlineData("20000", "4000", 3, "4000")]
    [InlineData("1000", "4000", 90, "1000")]
    public void StreamsStayWithinTheLimit(string asked, string? limit, int mbps, string got) =>
        Assert.Equal(got, Streams.Within(Lightcone.Playback.QualityPolicy.Find(asked), limit, mbps * 1_000_000L).Id);

    [Fact]
    public void TheAppsOwnWayInKeepsTheLimitToo()
    {
        var asked = new Microsoft.AspNetCore.Http.QueryCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>
        {
            ["Static"] = "true", ["videobitrate"] = "90000000", ["MaxWidth"] = "640", ["api_key"] = "k",
        });
        var q = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(JellyfinProxy.Within(asked, "abc", Lightcone.Playback.QualityPolicy.Find("4000")));
        Assert.DoesNotContain(q.Keys, k => k.Equals("static", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(("3808000", "640", "720", "abc", "k"), (q["videobitrate"].ToString(), q["MaxWidth"].ToString(), q["MaxHeight"].ToString(), q["MediaSourceId"].ToString(), q["api_key"].ToString()));
    }

    [Fact]
    public void CollectionOrdersStayAndFollowMovedTitles()
    {
        var file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var a = new Arranged(file);
        string was = new('a', 32), moved = new('b', 32);
        a.Set("set", "custom", ["one", was, "three"]);
        a.Set("other", "title", ["one"]);
        a.Rename(new Dictionary<string, string> { [was] = moved });
        a = new Arranged(file);
        Assert.Equal(["one", moved, "three"], a.For("set")!.Value.Titles);
        Assert.Equal(Lightcone.Host.Library.CollectionOrder.Title, a.For("other")!.Value.Order);
        var titles = JsonDocument.Parse("""[{"Id":"three","Name":"A","ProductionYear":2001},{"Id":"new","Name":"B","ProductionYear":1990},{"Id":"MOVED","Name":"C"},{"Id":"one","Name":"D","ProductionYear":1980}]""".Replace("MOVED", moved)).RootElement.EnumerateArray().ToList();
        string[] In(string order) => CollectionsApi.Sorted(titles, order, a.Of("set")!.Titles).Select(t => t.GetProperty("Id").GetString()!).ToArray();
        Assert.Equal(["one", moved, "three", "new"], In("custom"));
        Assert.Equal(["one", "new", "three", moved], In("release"));
        Assert.Equal(["three", "new", moved, "one"], In("title"));
        a.Forget("set");
        Assert.Null(a.For("set"));
        File.Delete(file);
    }
}
