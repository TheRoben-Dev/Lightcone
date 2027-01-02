using Lightcone.Web;
using Xunit;

public sealed class WatchingTests
{
    private DateTime _now = new(2027, 1, 2, 20, 0, 0, DateTimeKind.Utc);
    private readonly Watching _all;
    public WatchingTests() => _all = new Watching(() => _now);

    private bool Say(string state, string item = "m1", double at = 100, string device = "pc", string who = "ann") => _all.Report(who, device, item, item, at, 6000, state);
    private void Pass(double seconds) => _now += TimeSpan.FromSeconds(seconds);

    [Fact]
    public void Starting_pausing_and_stopping_are_news_and_going_on_is_not()
    {
        Assert.True(Say("playing"));
        Pass(10);
        Assert.False(Say("playing", at: 110));
        Assert.Equal(110, _all.Of("ann")!.Place(_now), 3);
        Pass(5);
        Assert.Equal(115, _all.Of("ann")!.Place(_now), 3);
        Assert.True(Say("paused", at: 115));
        Pass(30);
        Assert.Equal(115, _all.Of("ann")!.Place(_now), 3);
        Assert.True(Say("stopped"));
        Assert.Null(_all.Of("ann"));
        Assert.Null(_all.Of("bo"));
    }

    [Fact]
    public void The_end_of_one_episode_told_late_does_not_end_the_next()
    {
        Say("playing", "e1");
        Assert.True(Say("playing", "e2"));
        Assert.False(Say("stopped", "e1"));
        Assert.Equal("e2", _all.Of("ann")!.ItemId);
    }

    [Fact]
    public void A_silent_player_is_gone_and_a_long_pause_is_not_watching()
    {
        Say("playing");
        Pass(81);
        Assert.Null(_all.Of("ann"));
        Say("paused");
        for (var i = 0; i < 61; i++)
        {
            Pass(10);
            Say("paused");
        }
        Assert.Null(_all.Of("ann"));
        Assert.True(Say("playing"));
        Assert.NotNull(_all.Of("ann"));
    }

    [Fact]
    public void Closing_the_page_ends_it()
    {
        Say("playing");
        Assert.False(_all.Close("ann", "phone"));
        Assert.True(_all.Close("ann", "pc"));
        Assert.Null(_all.Of("ann"));
    }

    [Fact]
    public void Of_two_screens_the_one_that_plays_counts()
    {
        Say("playing", "m1", device: "tv");
        Pass(1);
        Say("paused", "m2", device: "phone");
        Assert.Equal("m1", _all.Of("ann")!.ItemId);
        Say("stopped", "m1", device: "tv");
        Assert.Equal("m2", _all.Of("ann")!.ItemId);
    }

    [Fact]
    public void An_ask_is_answered_once_and_a_no_stands_for_a_while()
    {
        var (ask, news) = _all.Ask("bo", "ann");
        Assert.True(news);
        Assert.False(_all.Ask("bo", "ann").News);
        Assert.Single(_all.For("ann"));
        Assert.Null(_all.Answer(ask.Id, "cy", true));        // not theirs to answer
        Assert.NotNull(_all.Answer(ask.Id, "ann", false));
        Assert.Empty(_all.For("ann"));
        Assert.Null(_all.Answer(ask.Id, "ann", true));
        Assert.Null(_all.Withdraw("bo", "ann"));             // can't be used to ask again at once
        Assert.NotNull(_all.Ask("bo", "ann").Ask.No);
        Pass(601);
        Assert.True(_all.Ask("bo", "ann").News);
        Pass(121);
        Assert.Empty(_all.For("ann"));
    }

    [Fact]
    public void Taken_back_or_let_in_it_can_be_asked_again()
    {
        _all.Ask("bo", "ann");
        Assert.NotNull(_all.Withdraw("bo", "ann"));
        var (ask, news) = _all.Ask("bo", "ann");
        Assert.True(news);
        Assert.NotNull(_all.Answer(ask.Id, "ann", true));
        Assert.Null(_all.Between("bo", "ann"));
    }

    [Fact]
    public void It_is_off_until_turned_on_and_kept_after_a_restart()
    {
        var dir = Directory.CreateTempSubdirectory("lc-watching-").FullName;
        try
        {
            var s = new Social(dir);
            Assert.False(s.Of("ann").Watching);
            s.Change("ann", p => p with { Watching = true, Unseen = [new("s1", "Show", 2020, null)] });
            Assert.True(new Social(dir).Of("ann").Watching);
            Assert.Equal("s1", Assert.Single(new Social(dir).Of("ann").Unseen).ItemId);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
