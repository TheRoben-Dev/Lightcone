using Lightcone.Web;
using Xunit;

/// <summary>Tests that look at the clock run by themselves: next to the others, a busy build machine makes them late.</summary>
[CollectionDefinition("clock", DisableParallelization = true)]
public sealed class ByTheClock;

[Collection("clock")]
public sealed class GroupPicksTests
{
    private static PickTitle T(string name, string genres, int year = 2015, string? series = null, double? score = 7, string? by = null) =>
        new(name, false, name, year, genres.Split(','), by == null ? [] : [by], series == null ? [] : [series], Score: score);

    private static readonly List<PickTitle> Library =
    [
        T("Alien", "Horror,Sci-Fi", 1979), T("Dune", "Sci-Fi,Adventure", 2021), T("Arrival", "Sci-Fi,Drama", 2016), T("Interstellar", "Sci-Fi,Adventure", 2014), T("Gravity", "Sci-Fi,Thriller", 2013),
        T("Saw", "Horror,Mystery", 2004), T("Hostel", "Horror,Mystery", 2005), T("The Ring", "Horror,Mystery", 2002),
        T("Notting Hill", "Romance,Comedy", 1999), T("Love Actually", "Romance,Comedy", 2003), T("About Time", "Romance,Comedy", 2013),
    ];

    private static PickPerson P(string id, params (string Title, int Points)[] rated) => Rated(id, true, rated);

    private static PickPerson Rated(string id, bool open, params (string Title, int Points)[] rated)
    {
        var p = new PickPerson(id);
        foreach (var (title, points) in rated)
        {
            p.Ratings[title] = points;
            p.Seen.Add(title);
            if (open)
            {
                p.Open.Add(title);
            }
        }
        return p;
    }

    private static List<string> Names(GroupPicks.Result r) => r.Picks.Select(p => p.Title.Name).ToList();

    [Fact]
    public void What_both_like_comes_before_what_only_one_does()
    {
        var names = Names(GroupPicks.For(Library, [P("me", ("Dune", 9), ("Saw", 9), ("Love Actually", 2)), P("bo", ("Dune", 9), ("Saw", 1), ("Love Actually", 9))]));
        Assert.Equal("Interstellar", names[0]);
        // One can't stand horror, the other romance.
        Assert.True(names.IndexOf("Gravity") < names.IndexOf("The Ring"));
        Assert.True(names.IndexOf("Gravity") < names.IndexOf("About Time"));
    }

    [Fact]
    public void Nothing_everybody_saw_or_somebody_disliked()
    {
        var names = Names(GroupPicks.For(Library, [P("me", ("Dune", 9), ("Alien", 9)), P("bo", ("Dune", 9), ("Arrival", 4))]));
        Assert.DoesNotContain("Dune", names);
        Assert.DoesNotContain("Arrival", names);
        // One saw and loved it: still fine.
        Assert.Contains("Alien", names);
    }

    [Fact]
    public void Three_people_count_alike()
    {
        var names = Names(GroupPicks.For(Library, [P("me", ("Dune", 9)), P("bo", ("Arrival", 9)), P("cy", ("Gravity", 9), ("Saw", 1))]));
        Assert.Equal("Interstellar", names[0]);
        Assert.True(names.IndexOf("Hostel") > names.IndexOf("About Time"));
    }

    [Fact]
    public void Without_ratings_it_goes_by_what_is_well_rated()
    {
        var r = GroupPicks.For([.. Library, T("Spirited Away", "Fantasy", 2001, score: 8.6)], [P("me"), P("bo")]);
        Assert.Equal("Spirited Away", r.Picks[0].Title.Name);
        Assert.Equal("rated", r.Picks[0].Why!.Kind);
        Assert.Empty(r.Again);
    }

    [Fact]
    public void A_series_starts_where_somebody_has_something_left()
    {
        List<PickTitle> films = [T("Pirates 1", "Adventure", 2003, "Pirates"), T("Pirates 2", "Adventure", 2006, "Pirates"), T("Pirates 4", "Adventure", 2011, "Pirates", 9), T("Up", "Animation", 2009)];
        Assert.Equal(["Pirates 1"], Names(GroupPicks.For(films, [P("me"), P("bo")])).Where(n => n.StartsWith("Pirates")));
        Assert.Equal(["Pirates 2"], Names(GroupPicks.For(films, [P("me", ("Pirates 1", 8)), P("bo", ("Pirates 1", 8))])).Where(n => n.StartsWith("Pirates")));
    }

    [Fact]
    public void Reasons_name_only_what_is_shared()
    {
        PickPerson[] Group(bool open) => [P("me", ("Dune", 9)), Rated("bo", open, ("Dune", 9), ("Arrival", 9))];
        var shared = GroupPicks.For(Library, Group(true));
        Assert.Equal(["Dune"], shared.Again.Select(a => a.Title.Name));
        Assert.Equal(("all", "Dune"), (shared.Picks.First(p => p.Title.Name == "Interstellar").Why!.Kind, shared.Picks.First(p => p.Title.Name == "Interstellar").Why!.Titles[0]));
        Assert.Equal(["bo"], shared.Picks.First(p => p.Title.Name == "Arrival").Why!.Who);

        // The same ratings kept to themselves: the order may be the same, but nothing points to them.
        var quiet = GroupPicks.For(Library, Group(false));
        Assert.Empty(quiet.Again);
        Assert.Equal(Names(shared), Names(quiet));
        Assert.All(quiet.Picks, p => Assert.False(p.Why is { } w && (w.Kind is "all" or "each" || w.Who.Contains("bo"))));
    }

    [Fact]
    public void More_picks_leave_out_the_ones_before_and_their_series()
    {
        List<PickTitle> films = [T("Pirates 1", "Adventure", 2003, "Pirates"), T("Pirates 2", "Adventure", 2006, "Pirates"), T("Up", "Animation", 2009), T("Dune", "Sci-Fi", 2021)];
        Assert.Equal(["Dune"], GroupPicks.For(films, [P("me"), P("bo")], skip: new HashSet<string> { "Pirates 1", "Up" }).Picks.Select(x => x.Title.Name));
    }

    [Fact]
    public void A_big_library_and_a_full_party_stay_quick()
    {
        var rng = new Random(1);
        string[] genres = ["Action", "Drama", "Comedy", "Horror", "Sci-Fi", "Romance", "Crime", "Family", "Fantasy", "War"];
        var many = Enumerable.Range(0, 3000).Select(i => T($"Film {i}", string.Join(',', genres.OrderBy(_ => rng.Next()).Take(3)), 1960 + rng.Next(66), score: rng.NextDouble() * 10)).ToList();
        var people = Enumerable.Range(0, Parties.Most).Select(n => P($"p{n}", [.. many.OrderBy(_ => rng.Next()).Take(200).Select(t => (t.Name, rng.Next(1, 11)))])).ToList();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.NotEmpty(GroupPicks.For(many, people).Picks);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(8), clock.Elapsed.ToString());
    }
}
