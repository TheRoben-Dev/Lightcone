using Lightcone.Web;
using Xunit;

public sealed class SwipesTests
{
    private DateTime _now = new(2027, 1, 2, 20, 0, 0, DateTimeKind.Utc);
    private readonly Swipes _all;

    public SwipesTests() => _all = new Swipes(() => _now);

    private string Start(params string[] people)
    {
        var id = _all.Start("ann", people, ["a", "b", "c"]);
        foreach (var p in people)
        {
            _all.Join(id, p);
        }
        return id;
    }
    private string? Match(string id) => _all.Read(id, "ann", s => s.Match);

    [Fact]
    public void The_first_title_everyone_likes_is_it()
    {
        var id = Start("bo", "cy");
        _all.Vote(id, "ann", "a", true);
        _all.Vote(id, "bo", "a", true);
        _all.Vote(id, "cy", "a", false);
        _all.Vote(id, "ann", "b", true);
        _all.Vote(id, "bo", "b", true);
        Assert.Null(Match(id));
        _all.Vote(id, "cy", "b", true);
        Assert.Equal("b", Match(id));
    }

    [Fact]
    public void It_waits_for_someone_who_was_asked_until_the_others_go_on_without_them()
    {
        var id = _all.Start("ann", ["bo", "cy"], ["a", "b"]);
        _all.Join(id, "bo");
        _all.Vote(id, "ann", "a", true);
        _all.Vote(id, "bo", "a", true);
        Assert.Null(Match(id));
        // Bo isn't the host, but Cy never opened it. Ann did.
        _all.Without(id, "bo", "ann");
        Assert.Equal(3, _all.Read(id, "ann", s => s.Counted.Count));
        _all.Without(id, "bo", "cy");
        Assert.Equal("a", Match(id));
    }

    [Fact]
    public void Nobody_matches_alone()
    {
        var id = Start("bo");
        _all.Vote(id, "ann", "a", true);
        _all.Leave(id, "bo");
        Assert.Null(Match(id));
        _all.Vote(id, "ann", "b", true);
        Assert.Null(Match(id));
    }

    [Fact]
    public void Going_on_never_brings_the_same_match_back()
    {
        var id = Start("bo");
        foreach (var t in new[] { "a", "b" })
        {
            _all.Vote(id, "ann", t, true);
            _all.Vote(id, "bo", t, true);
        }
        Assert.Equal("a", Match(id));
        _all.GoOn(id, "bo", "a");
        // What they agreed on meanwhile comes right after.
        Assert.Equal("b", Match(id));
        _all.GoOn(id, "ann", "a");
        Assert.Equal("b", Match(id));
        _all.GoOn(id, "ann", "b");
        Assert.Null(Match(id));
    }

    [Fact]
    public void A_swipe_can_be_taken_back_but_not_once_there_is_a_match()
    {
        var id = Start("bo");
        _all.Vote(id, "ann", "a", true);
        _all.Vote(id, "ann", "a", null);
        _all.Vote(id, "bo", "a", true);
        Assert.Null(Match(id));
        _all.Vote(id, "ann", "a", true);
        _all.Vote(id, "ann", "a", null);
        Assert.True(_all.Read(id, "ann", s => s.Likes("ann", "a")));
    }

    [Fact]
    public void Two_who_press_watch_get_one_party()
    {
        var id = Start("bo");
        _all.Vote(id, "ann", "a", true);
        _all.Vote(id, "bo", "a", true);
        Assert.Null(_all.Watch(id, "ann", "b", _ => "p0"));
        Assert.Equal("p1", _all.Watch(id, "ann", "a", who => { Assert.Equal(["ann", "bo"], who); return "p1"; }));
        Assert.Equal("p1", _all.Watch(id, "bo", "a", _ => "p2"));
    }

    [Fact]
    public void Strangers_see_nothing_and_an_old_round_is_gone()
    {
        var id = Start("bo");
        Assert.False(_all.Vote(id, "eve", "a", true));
        Assert.Empty(_all.Mine("eve", s => s.Id));
        Assert.Single(_all.Mine("bo", s => s.Id));
        _now += TimeSpan.FromHours(3);
        Assert.Empty(_all.Mine("bo", s => s.Id));
        Assert.False(_all.Join(id, "bo"));
    }

    [Fact]
    public void When_the_host_leaves_someone_else_has_it_and_the_last_one_ends_it()
    {
        var id = Start("bo", "cy");
        _all.Leave(id, "ann");
        Assert.Equal("bo", _all.Read(id, "bo", s => s.Host));
        _all.Leave(id, "bo");
        _all.Leave(id, "cy");
        Assert.False(_all.Join(id, "cy"));
    }
}
