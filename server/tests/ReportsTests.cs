using Lightcone.Web;
using Xunit;

public sealed class ReportsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lc-reports-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private Reports Make() => new(Path.Combine(_dir, "r.json"));
    private static Told By(string who, double? at = 2480, string? note = null) => new(who, DateTime.UtcNow, at, note, null, null, null, null, null);

    [Fact]
    public void The_same_problem_is_one_report_and_saying_it_again_replaces_it()
    {
        var r = Make();
        var one = r.Add("m1", "Dune", null, "sound", By("ann"))!;
        Assert.Equal(one.Id, r.Add("m1", "Dune", null, "sound", By("bo"))!.Id);
        Assert.NotEqual(one.Id, r.Add("m1", "Dune", null, "subtitles", By("bo"))!.Id);
        r.Add("m1", "Dune", null, "sound", By("ann", 60, "crackles"));

        var now = Make().Get(one.Id)!;   // survives a restart
        Assert.Equal(["ann", "bo"], now.Told.Select(t => t.By));
        Assert.Equal((60d, "crackles"), (now.Told[0].Position!.Value, now.Told[0].Note));
    }

    [Fact]
    public void A_closed_one_is_gone_once_and_can_come_back()
    {
        var r = Make();
        var id = r.Add("m1", "Dune", null, "broken", By("ann", null))!.Id;
        Assert.NotNull(r.Close(id));
        Assert.Null(r.Close(id));
        Assert.NotEqual(id, r.Add("m1", "Dune", null, "broken", By("ann", null))!.Id);
    }

    [Fact]
    public void Nobody_floods_the_list_but_old_ones_can_still_be_changed()
    {
        var r = Make();
        for (var i = 0; i < Reports.Most; i++)
        {
            Assert.NotNull(r.Add("m" + i, "x", null, "other", By("ann")));
        }
        Assert.Null(r.Add("more", "x", null, "other", By("ann")));
        Assert.NotNull(r.Add("m3", "x", null, "other", By("ann", 5)));
        Assert.NotNull(r.Add("more", "x", null, "other", By("bo")));
    }

    [Fact]
    public void Someone_who_leaves_takes_what_only_they_said_along()
    {
        var r = Make();
        var mine = r.Add("m1", "Dune", null, "sound", By("ann"))!.Id;
        var ours = r.Add("m2", "Alien", null, "sound", By("ann"))!.Id;
        r.Add("m2", "Alien", null, "sound", By("bo"));
        r.ForgetAccount("ann");
        Assert.Null(r.Get(mine));
        Assert.Equal(["bo"], r.Get(ours)!.Told.Select(t => t.By));
    }

    [Fact]
    public void An_open_report_outlives_a_hundred_other_notices_until_it_is_dropped_for_everyone()
    {
        var n = new Notices(Path.Combine(_dir, "n.json"));
        n.Add("boss", "report", "r1", "ann", once: true);
        n.Add("boss2", "report", "r1", "ann", once: true);
        for (var i = 0; i < 150; i++)
        {
            n.Add("boss", "like", "clip:" + i, "ann");
        }
        Assert.Equal(101, n.Of("boss").Count);
        Assert.Contains(n.Of("boss"), x => x.Kind == "report");
        n.Drop("report", "r1");
        Assert.Equal(100, n.Of("boss").Count);
        Assert.Empty(n.Of("boss2"));
    }

    [Theory]
    [InlineData(5, "0:05")]
    [InlineData(2480, "41:20")]
    [InlineData(7265, "2:01:05")]
    public void Times_read_like_the_player(double s, string want) => Assert.Equal(want, ReportsApi.Clock(s));
}
