using System.Net;
using Lightcone.Web;
using Xunit;

public sealed class UpdaterTests
{
    private const string File = """{"stable":{"version":"1.0.1","notes":"S"},"test":{"version":"1.1.0-test.20","notes":"T"}}""";

    // GitHub's own order on 2027-01-02: test.9 first.
    private const string List = """
        [{"tag_name":"server-v1.1.0-test.9","draft":false,"prerelease":true,"body":"","assets":[]},
         {"tag_name":"server-v1.1.0-test.20","draft":false,"prerelease":true,"body":"T","assets":[]},
         {"tag_name":"server-v1.0.1","draft":false,"prerelease":false,"body":"S","assets":[]}]
        """;

    private sealed class GitHub : HttpMessageHandler
    {
        public string? File, List;
        public int Api;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var api = req.RequestUri!.Host == "api.github.com";
            Api += api ? 1 : 0;
            var body = api ? List : File;
            var res = new HttpResponseMessage(body != null ? HttpStatusCode.OK : api ? HttpStatusCode.Forbidden : HttpStatusCode.NotFound) { Content = new StringContent(body ?? "") };
            if (api && body == null)
            {
                res.Headers.Add("x-ratelimit-remaining", "0");
                res.Headers.Add("x-ratelimit-reset", DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds().ToString());
            }
            return Task.FromResult(res);
        }
    }

    private static WebUpdater Make(GitHub gh, string channel) =>
        new(new HttpClient(gh), new WebOptions { DataDir = "/tmp", WebRoot = "/tmp" }, () => new WebSettings { Channel = channel });

    [Theory]
    [InlineData("stable", "1.0.1", "S")]
    [InlineData("test", "1.1.0-test.20", "T")]
    public async Task The_file_answers_without_the_api_and_the_api_is_the_way_out(string channel, string version, string notes)
    {
        var gh = new GitHub { File = File };
        var r = await Make(gh, channel).CheckAsync();
        Assert.Equal((version, notes, 0), (r!.Version, r.Notes, gh.Api));

        foreach (var broken in new[] { null, "<html>", "{}", """{"stable":null,"test":null}""" })
        {
            gh = new GitHub { File = broken, List = List };
            r = await Make(gh, channel).CheckAsync();
            Assert.Equal((version, notes, 1), (r!.Version, r.Notes, gh.Api));
        }
    }

    [Fact]
    public async Task A_used_up_limit_says_when_it_ends_and_is_left_alone_until_then()
    {
        var gh = new GitHub();
        var u = Make(gh, "test");
        Assert.Null(await u.CheckAsync());
        Assert.Null(await u.CheckAsync());
        Assert.Equal(1, gh.Api);
        Assert.InRange(u.RetryAt!.Value, DateTime.UtcNow.AddMinutes(8), DateTime.UtcNow.AddMinutes(11));
        Assert.DoesNotContain("403", u.LastError);

        gh.File = File;   // the file is tried every time
        Assert.Equal("1.1.0-test.20", (await u.CheckAsync())!.Version);
        Assert.Null(u.RetryAt);
        Assert.Null(u.LastError);
    }
}
