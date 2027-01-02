using Lightcone.Host.Library;
using Lightcone.Web;
using Xunit;

public sealed class TalkTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lc-talk-").FullName;
    private static readonly Account Ann = new() { Id = "ann", Username = "ann", DisplayName = "Ann" };
    private static readonly Account Bo = new() { Id = "bo", Username = "bo.berg", DisplayName = "Bo" };

    public void Dispose() => Directory.Delete(_dir, true);

    private string File(string name) => Path.Combine(_dir, name);

    [Fact]
    public void Five_awards_a_week_and_new_ones_on_monday()
    {
        var now = new DateTime(2027, 1, 3, 23, 0, 0);   // a Sunday
        var a = new Awards(File("a.json"), () => now);
        for (var i = 0; i < Awards.PerWeek; i++)
        {
            a.Give("popcorn", "ann", "bo", $"review:{i}");
        }
        Assert.Equal(429, Assert.Throws<ClipException>(() => a.Give("popcorn", "ann", "bo", "review:9")).Status);
        Assert.Equal((0, Awards.PerWeek), (a.Left("ann"), a.Left("bo")));
        Assert.Equal(new DateTime(2027, 1, 4), a.Next);
        now = now.AddHours(1);
        Assert.Equal(Awards.PerWeek, new Awards(File("a.json"), () => now).Left("ann"));
    }

    [Fact]
    public void An_award_is_for_someone_else_and_once_of_each_kind()
    {
        var a = new Awards(File("a.json"));
        Assert.Throws<ClipException>(() => a.Give("popcorn", "ann", "ann", "clip:1"));
        Assert.Throws<ClipException>(() => a.Give("gold", "ann", "bo", "clip:1"));
        a.Give("popcorn", "ann", "bo", "clip:1");
        Assert.Equal(409, Assert.Throws<ClipException>(() => a.Give("popcorn", "ann", "bo", "clip:1")).Status);
        a.Give("cake", "ann", "bo", "clip:1");
        Assert.Equal(["popcorn", "cake"], a.Of("clip:1").Select(x => x.Kind));
        Assert.Equal(3, a.Left("ann"));   // refused ones cost nothing
        a.ForgetAccount("bo");
        Assert.Empty(a.Of("clip:1"));
    }

    [Fact]
    public void Names_after_an_at_sign_are_found_and_addresses_are_not()
    {
        var store = new AccountStore(File("accounts.json"));
        store.Add(Ann);
        store.Add(Bo);
        Assert.Equal(["ann", "bo.berg"], Talk.Mentions(store, "Hi @Ann, ask @bo.berg. Not x@ann or @nobody, and @ann again").Select(m => m.Who.Username));
    }

    [Fact]
    public void An_answer_points_at_its_comment_and_outlives_it()
    {
        var all = ClipComment.Add([], Ann, "First", null, "This");
        all = ClipComment.Add(all, Bo, "Yes", all[0].Id, "This");
        Assert.Equal(all[0].Id, all[1].To);
        Assert.Null(ClipComment.Add(all, Bo, "Hm", "gone", "This")[2].To);
    }

    [Fact]
    public void Episode_talk_follows_the_episode_to_another_server()
    {
        static MediaItem Show(string id, string title, string? tmdb) => new() { Id = id, Title = title, Kind = MediaKind.Show, Year = 2020, SourceId = "s", SourceName = "s", TmdbId = tmdb };
        static MediaItem Ep(string id, int n) => new() { Id = id, Title = "E", Kind = MediaKind.Episode, SourceId = "s", SourceName = "s", Season = 1, Index = n };
        var t = new Episodes(File("e.json"));
        t.Comment(Show("a", "Deep Field", "7"), Ep("a1", 1), Ann, "Wow", null);
        Assert.Single(new Episodes(File("e.json")).Of(Show("b", "Djupa fältet", "7"), Ep("b1", 1))!.Comments);
        Assert.NotNull(t.Of(Show("c", "deep field", null), Ep("c1", 1)));
        Assert.Null(t.Of(Show("a", "Deep Field", "7"), Ep("a2", 2)));
        Assert.Null(t.Of(Show("d", "Deep Field", "8"), Ep("d1", 1)));
    }

    [Fact]
    public void Taste_needs_three_titles_and_names_what_you_disagree_on()
    {
        static Rated R(string title, int stars) => new("movie", title, 2000, stars * 2, title, null);
        Assert.Null(Taste.Match([R("A", 5), R("B", 5)], [R("a", 5), R("B", 1)]).Percent);
        var t = Taste.Match([R("A", 5), R("B", 4), R("C", 1), R("D", 3), R("E", 0)], [R("A", 5), R("B", 4), R("C", 5), R("E", 5)]);
        Assert.Equal((3, 67), (t.Common, t.Percent));
        Assert.Equal("C", Assert.Single(t.Apart).Mine.Title);
        Assert.Equal(["A", "B"], t.Loved.Select(x => x.Mine.Title));
    }

    [Fact]
    public void Someone_who_took_themselves_off_a_clip_stays_off()
    {
        var c = new Clip { Id = "c", Root = "/", File = "f", AccountId = "ann", With = [new("bo", "off"), new("cy", "shown"), new("di", "asked")] };
        Assert.Equal((true, false, true, false), (c.IsOn("ann"), c.IsOn("bo"), c.IsOn("cy"), c.IsOn("di")));
    }

    [Fact]
    public void A_removed_account_takes_its_lists_and_leaves_the_others()
    {
        var l = new SharedLists(File("l.json"));
        l.Add(new SharedList { Id = "1", By = "ann", Name = "Heists" });
        l.Add(new SharedList { Id = "2", By = "bo", Name = "Rain", Helpers = ["ann"], Followers = ["ann", "cy"] });
        l.ForgetAccount("ann");
        var left = Assert.Single(l.All);
        Assert.Equal((0, 1), (left.Helpers.Count, left.Followers.Count));
    }
}
