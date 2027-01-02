using Lightcone.Web;
using Xunit;

public sealed class PartiesTests
{
    private DateTime _now = new(2027, 1, 2, 20, 0, 0, DateTimeKind.Utc);
    private readonly Parties _all;
    private readonly string _id;

    public PartiesTests()
    {
        _all = new Parties(() => _now, tick: false);
        _id = _all.Start("ann", new PartyTitle("m1", "Dune", 600));
        _all.Invite(_id, "ann", ["bo", "cy"]);
        _all.Join(_id, "ann", "pc");
        _all.Join(_id, "bo", "phone");
    }

    private T Look<T>(Func<Party, T> read) => _all.Read(_id, "ann", read)!;
    private double Place => Look(p => p.Now(_now));
    private int Jump => Look(p => p.Jump);

    /// <summary>Time passes with everyone named saying they're fine.</summary>
    private void Pass(double seconds, params string[] who)
    {
        for (var left = seconds; left > 0; left--)
        {
            _now += TimeSpan.FromSeconds(Math.Min(1, left));
            foreach (var w in who)
            {
                Ready(w);
            }
            _all.Tick();
        }
    }
    private bool Ready(string who, bool ready = true, double? at = null) => _all.Report(_id, who, who == "ann" ? "pc" : "phone", new(ready, Jump, at ?? Place));

    private void Begin()
    {
        Ready("ann");
        Ready("bo");
        _all.Do(_id, "ann", "play");
        Pass(3.4, "ann", "bo");
    }

    [Fact]
    public void It_starts_for_everyone_after_a_countdown_once_all_are_ready()
    {
        Ready("ann");
        _all.Do(_id, "ann", "play");
        Assert.False(Look(p => p.Running));
        Ready("bo");
        Assert.True(Look(p => p.Running));
        Assert.Equal(3.4, (Look(p => p.At) - _now).TotalSeconds, 3);
        Pass(3.4, "ann", "bo");
        Assert.Equal(0, Place, 3);
        Pass(10, "ann", "bo");
        Assert.Equal(10, Place, 3);
    }

    [Fact]
    public void Someone_buffering_is_waited_for_but_not_forever()
    {
        Begin();
        Pass(10, "ann", "bo");
        Ready("bo", false);
        Assert.False(Look(p => p.Running));
        Pass(5, "ann");
        Ready("bo", false);
        Assert.Equal(10, Place, 3);
        Ready("bo");
        Assert.True(Look(p => p.Running));
        Pass(1, "ann", "bo");

        Ready("bo", false);
        for (var i = 0; i < 15; i++)
        {
            Ready("bo", false);
            Pass(1, "ann");
        }
        Assert.True(Look(p => p.Running));
        // Still loading, they hold nobody up; back where the others are, they count again.
        Ready("bo", false);
        Assert.True(Look(p => p.Running));
        Pass(3, "ann");
        Ready("bo", at: 0);
        Assert.True(Look(p => p.Member("bo")!.Behind));
        Ready("bo");
        Assert.False(Look(p => p.Member("bo")!.Behind));
    }

    [Fact]
    public void Who_goes_quiet_or_comes_late_holds_nobody_up()
    {
        Begin();
        Pass(20, "ann");
        Assert.True(Look(p => p.Running));
        Assert.False(Look(p => p.IsHere(p.Member("bo")!, _now)));
        _all.Join(_id, "cy", "phone");
        Assert.True(Look(p => p.Running));
        Pass(90, "ann", "cy");
        Assert.Equal(["ann", "cy"], Look(p => p.Members.Select(m => m.Id)));
    }

    [Fact]
    public void With_everyone_gone_the_film_stays_where_it_was()
    {
        Begin();
        Pass(5, "ann", "bo");
        Pass(30);
        Assert.False(Look(p => p.Playing));
        Assert.InRange(Place, 5, 5 + Parties.AwayAfter.TotalSeconds + 1);
    }

    [Fact]
    public void A_seek_waits_until_everyone_is_there()
    {
        Begin();
        _all.Do(_id, "bo", "seek", 300);
        Assert.Equal(300, Place);
        Assert.False(Look(p => p.Running));
        // Still on the old place.
        _all.Report(_id, "bo", "phone", new(true, Jump - 1, 3));
        Ready("ann");
        Assert.False(Look(p => p.Running));
        Ready("bo");
        Assert.True(Look(p => p.Running));
        Assert.Equal(("bo", "seek"), Look(p => (p.Last!.Who, p.Last.What)));
    }

    [Fact]
    public void The_host_can_keep_the_controls_and_hands_them_on_when_leaving()
    {
        Assert.False(_all.SetHostOnly(_id, "bo", true));
        Assert.True(_all.SetHostOnly(_id, "ann", true));
        Assert.Equal(Parties.Done.HostOnly, _all.Do(_id, "bo", "play"));
        _all.Leave(_id, "ann");
        Assert.Equal("bo", Look(p => p.Host));
        Assert.Equal(Parties.Done.Ok, _all.Do(_id, "bo", "play"));
    }

    [Fact]
    public void Several_players_at_the_end_go_on_to_one_next_episode()
    {
        Begin();
        var two = new PartyTitle("e2", "Two", 600);
        Assert.Equal(Parties.Done.Ok, _all.Next(_id, "ann", Jump, two, byItself: true));
        Assert.Equal("m1", Look(p => p.Title.Id)); // not near the end
        _all.Do(_id, "ann", "seek", 590);
        Ready("ann");
        Ready("bo");
        Pass(12, "ann", "bo");
        Assert.True(Look(p => p.Ended));
        var at = Jump;
        _all.Next(_id, "ann", at, two, byItself: true);
        _all.Next(_id, "bo", at, new PartyTitle("e3", "Three", 600), byItself: true);
        Assert.Equal("e2", Look(p => p.Title.Id));
        Assert.True(Look(p => p.Playing && !p.Running));
    }

    [Fact]
    public void Only_people_who_were_asked_see_it_and_one_device_watches()
    {
        Assert.False(_all.Join(_id, "dee", "tv"));
        Assert.Null(_all.Read(_id, "dee", p => p.Id));
        Assert.True(_all.Join(_id, "bo", "tv"));
        Assert.False(Ready("bo"));
        _all.Leave(_id, "bo", "phone");
        Assert.NotNull(Look(p => p.Member("bo")));
        Assert.Null(_all.Invite(_id, "ann", Enumerable.Range(0, 12).Select(i => "x" + i)));
        Assert.False(_all.Finish(_id, "bo"));
        Assert.True(_all.Finish(_id, "ann"));
        Assert.Null(_all.Read(_id, "ann", p => p.Id));
    }

    [Fact]
    public void Someone_is_in_one_party_at_a_time()
    {
        var other = _all.Start("ann", new PartyTitle("m2", "Heat", 600));
        _all.Join(other, "ann", "pc");
        Assert.Equal("bo", Look(p => p.Host));
        Assert.Null(Look(p => p.Member("ann")));
    }

    [Fact]
    public void WhoeverOpensItFirstDoesntTakeThePartyFromTheOneWhoMadeIt()
    {
        var id = _all.Start("cat", new("x", "X", 0));
        _all.Invite(id, "cat", ["dan"]);
        Assert.True(_all.Join(id, "dan", "d"));
        Assert.Equal("cat", _all.Read(id, "dan", p => p.Host));
        Assert.True(_all.Join(id, "cat", "c"));
        _all.Leave(id, "cat");
        Assert.Equal("dan", _all.Read(id, "dan", p => p.Host));
        // No known length: the player says when it's near the end.
        _all.Next(id, "dan", 0, new("y", "Y", 0), true);
        Assert.Equal("y", _all.Read(id, "dan", p => p.Title.Id));
    }

    [Fact]
    public void EnoughOfTheSameBringsTheWholeHouse()
    {
        _all.Join(_id, "bo", "tv");
        Assert.Null(_all.Throw(_id, "ann", "brick"));
        Assert.Null(_all.Throw(_id, "dee", "tomato"));
        var t = Enumerable.Range(0, 5).Select(i => _all.Throw(_id, i % 2 == 0 ? "ann" : "bo", "tomato")!).ToList();
        Assert.Equal([false, false, false, false, true], t.Select(x => x.House));
        Assert.Contains("bo", t[0].To);
        // Not again right away, and nobody fills the air alone.
        var alone = Enumerable.Range(0, 20).Select(_ => _all.Throw(_id, "ann", "popcorn")).ToList();
        Assert.DoesNotContain(alone, x => x?.House == true);
        Assert.Null(alone[^1]);
    }

    [Fact]
    public void TheScreenBlowsUpOnceInAWhile()
    {
        _all.Join(_id, "bo", "tv");
        Assert.False(_all.Throw(_id, "ann", "boom")!.House);
        Assert.Null(_all.Throw(_id, "bo", "boom"));
        Assert.NotNull(_all.Throw(_id, "bo", "popcorn"));
        _now += Parties.Smoke;
        Assert.Contains("ann", _all.Throw(_id, "bo", "boom")!.To);
    }

    [Fact]
    public void ReactionsStayOnALineOnce()
    {
        _all.Say(_id, "ann", "Look out!");
        var seq = Look(p => p.Lines[^1].Seq);
        Assert.True(_all.Mark(_id, "ann", seq, "gasp", true));
        Assert.False(_all.Mark(_id, "ann", seq, "gasp", true));
        Assert.False(_all.Mark(_id, "ann", seq + 9, "gasp", true));
        Assert.Single(Look(p => p.Marks)!);
        Assert.True(_all.Mark(_id, "ann", seq, "gasp", false));
        Assert.Empty(Look(p => p.Marks)!);
    }

    [Theory]
    [InlineData("https://static.klipy.com/a/b.webp", true)]
    [InlineData("http://static.klipy.com/a/b.webp", false)]
    [InlineData("https://klipy.com.example.org/a.webp", false)]
    [InlineData("https://notklipy.com/a.webp", false)]
    [InlineData("https://static.klipy.com@example.org/a.webp", false)]
    [InlineData("javascript:alert(1)", false)]
    public void OnlyPicturesFromTheGifServiceAreShown(string url, bool ok) => Assert.Equal(ok, Gifs.Check(new(url, 200, 120, "x")) != null);
}
