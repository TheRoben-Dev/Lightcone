using Lightcone.Host.Library;
using Lightcone.Web;
using Xunit;

public sealed class MarksTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lc-marks-").FullName;
    private static readonly MediaItem Film = new() { Id = "a1", Title = "Up", Kind = MediaKind.Movie, SourceId = "x", SourceName = "X", Year = 2009, Duration = 5760 };
    private static readonly MediaItem Show = new() { Id = "s1", Title = "Dark", Kind = MediaKind.Show, SourceId = "x", SourceName = "X", Year = 2017, TmdbId = "70523" };
    private static readonly MediaItem Episode = new() { Id = "e1", Title = "Secrets", Kind = MediaKind.Episode, SourceId = "x", SourceName = "X", ParentId = "s1", Season = 1, Index = 1, Duration = 3000 };

    public void Dispose() => Directory.Delete(_dir, true);

    private Marks Make() => new(Path.Combine(_dir, "marks.json"));
    private static bool Anyone(string _) => true;

    [Fact]
    public void They_stay_in_the_film_in_its_order_and_what_is_far_ahead_isnt_told()
    {
        var m = Make();
        m.Leave(Film, null, "ann", 2480, "tomato", "never mind this");
        m.Leave(Film, null, "bo", 60, Marks.Say, "  Oh\nno ");
        m = Make();
        Assert.Equal([("say", "Oh no"), ("tomato", null)], m.Of(Film, null, 9999, Anyone).Select(x => (x.Kind, x.Text)));
        Assert.Equal(["bo"], m.Of(Film, null, 2480, Anyone).Select(x => x.AccountId));
        Assert.Equal(["ann"], m.Of(Film, null, 9999, x => x == "ann").Select(x => x.AccountId));
    }

    [Fact]
    public void The_same_title_elsewhere_has_them_too_but_not_another_cut_or_film()
    {
        var m = Make();
        m.Leave(Film, null, "ann", 100, "laugh", null);
        m.Leave(Episode, Show, "ann", 100, "gasp", null);
        int Count(MediaItem i, MediaItem? show = null) => m.Of(i, show, 9999, Anyone).Count;
        Assert.Equal(1, Count(Film with { Id = "b1", Title = "UP", Duration = 5765 }));
        Assert.Equal(0, Count(Film with { Id = "b1", Duration = 6500 }));
        Assert.Equal(0, Count(Film with { Id = "b1", Year = 2012 }));
        Assert.Equal(1, Count(Episode with { Id = "f1" }, Show with { Id = "t1", Title = "Dark (2017)" }));
        Assert.Equal(0, Count(Episode with { Id = "f2", Index = 2 }, Show));
        // A movie and a show can have the same number in the movie database.
        Assert.Equal(0, Count(Film with { Id = "b2", Title = "Dark", TmdbId = "70523" }));
    }

    [Fact]
    public void Nobody_buries_a_scene_and_nonsense_is_refused()
    {
        var m = Make();
        for (var i = 0; i < Marks.MostAtOnce; i++)
        {
            m.Leave(Film, null, "ann", 100 + i * 0.5, "tomato", null);
        }
        Assert.Equal(429, Assert.Throws<ClipException>(() => m.Leave(Film, null, "ann", 103, "tomato", null)).Status);
        m.Leave(Film, null, "bo", 103, "tomato", null);
        m.Leave(Film, null, "ann", 200, "tomato", null);
        Assert.Throws<ClipException>(() => m.Leave(Film, null, "bo", 500, "roses", null));
        Assert.Throws<ClipException>(() => m.Leave(Film, null, "bo", 500, Marks.Say, " "));
        Assert.Throws<ClipException>(() => m.Leave(Film, null, "bo", 99999, "boom", null));
        Assert.Throws<ClipException>(() => m.Leave(Film, null, "bo", double.NaN, "boom", null));
    }

    [Fact]
    public void Taken_out_they_are_gone_and_so_are_those_of_a_removed_account()
    {
        var m = Make();
        var one = m.Leave(Film, null, "ann", 1, "boom", null);
        m.Leave(Film, null, "ann", 2, "laugh", null);
        m.Leave(Film, null, "bo", 3, "laugh", null);
        m.Remove(one.Id);
        Assert.Null(m.Get(one.Id));
        m.ForgetAccount("ann");
        Assert.Equal(["bo"], Make().Of(Film, null, 9999, Anyone).Select(x => x.AccountId));
    }

    [Fact]
    public void Only_people_you_follow_and_a_private_page_only_after_a_yes()
    {
        var s = new Social(_dir);
        Assert.True(MarksApi.MaySee(s, "ann", "ann"));
        Assert.False(MarksApi.MaySee(s, "ann", "bo"));
        s.Change("bo", p => p with { Private = true });
        s.Follow("ann", "bo", true);
        Assert.False(MarksApi.MaySee(s, "ann", "bo"));
        s.Answer("bo", "ann", true);
        Assert.True(MarksApi.MaySee(s, "ann", "bo"));
        Assert.False(MarksApi.MaySee(s, "bo", "ann"));
    }
}
