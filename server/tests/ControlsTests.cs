using System.Net;
using System.Text.Json;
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
}
