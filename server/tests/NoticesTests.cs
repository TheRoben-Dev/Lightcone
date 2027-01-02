using System.Text.Json;
using Lightcone.Web;
using Xunit;

public sealed class NoticesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lc-notices-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private Notices Make() => new(Path.Combine(_dir, "n.json"));
    private Polls MakePolls() => new(Path.Combine(_dir, "p.json"));
    private static SpaceTitle Title(string id, long size = 10) => new(id, id, 2020, "movie", size, 0, 0, 0, 0, null, null);

    [Fact]
    public void The_same_thing_is_one_line_with_more_people_and_survives_a_restart()
    {
        var n = Make();
        Assert.True(n.Add("ann", "like", "clip:1", "bo", once: true));
        Assert.True(n.Add("ann", "like", "clip:1", "cy", once: true));
        Assert.False(n.Add("ann", "like", "clip:1", "bo", once: true));   // liked, took it back, liked again
        Assert.True(n.Add("ann", "comment", "clip:1", "bo"));
        Assert.Empty(n.Of("bo"));

        var l = Make().Of("ann");
        Assert.Equal(["comment", "like"], l.Select(x => x.Kind));
        Assert.Equal(["cy", "bo"], l[1].People);
    }

    [Fact]
    public void Seeing_leaves_what_came_in_since()
    {
        var n = Make();
        n.Add("ann", "follow", "bo", "bo");
        var until = n.Of("ann")[0].At;
        Thread.Sleep(5);
        n.Add("ann", "follow", "cy", "cy");
        n.See("ann", until);
        Assert.Equal([false, true], n.Of("ann").Select(x => x.Seen));
        n.Add("ann", "follow", "bo", "bo");      // news again
        Assert.Equal([false, false], n.Of("ann").Select(x => x.Seen));
    }

    [Fact]
    public void Someone_who_leaves_takes_their_lines_along()
    {
        var n = Make();
        n.Add("ann", "like", "clip:1", "bo");
        n.Add("ann", "like", "clip:2", "bo");
        n.Add("ann", "like", "clip:2", "cy");
        n.Add("ann", "ready", "tmdb:movie:1", title: "Dune");
        n.Add("bo", "follow", "cy", "cy");
        n.ForgetAccount("bo");
        Assert.Empty(n.Of("bo"));
        Assert.Equal(["ready", "like"], n.Of("ann").Select(x => x.Kind));
        Assert.Equal(["cy"], n.Of("ann")[1].People);
    }

    [Fact]
    public void A_poll_takes_one_changeable_vote_each_until_it_closes()
    {
        var p = MakePolls();
        var poll = p.Ask("ann", "Room!", null, [Title("a"), Title("b")])!;
        Assert.Null(p.Ask("ann", null, null, [Title("c")]));       // one at a time
        p.Vote(poll.Id, "bo", ["a", "nonsense"]);
        p.Vote(poll.Id, "bo", ["b"]);
        p.Vote(poll.Id, "cy", []);                                  // keep everything is an answer too
        Assert.Equal(["b"], MakePolls().All[0].Votes["bo"]);
        Assert.Empty(p.All[0].Votes["cy"]);

        p.Removed("b");
        Assert.Equal([false, true], p.All[0].Options.Select(o => o.Removed));
        Assert.Empty(p.Vote(poll.Id, "dee", ["b"])!.Votes["dee"]);  // already gone

        Assert.NotNull(p.Close(poll.Id));
        Assert.Null(p.Close(poll.Id));
        Assert.Null(p.Vote(poll.Id, "bo", ["a"]));
        Assert.NotNull(p.Ask("ann", null, DateTime.UtcNow.AddSeconds(-1), [Title("c")]));
        Assert.Null(p.Vote(p.All[0].Id, "bo", ["c"]));              // its time is up
    }

    [Fact]
    public void Every_poll_has_an_end_and_one_reminder_a_day_before()
    {
        var p = MakePolls();
        var id = p.Ask("ann", null, null, [Title("a")])!.Id;
        var end = p.All[0].Ends!.Value;
        Assert.InRange((end - DateTime.UtcNow).TotalDays, 6.9, 7.1);
        Assert.Null(p.LastDay(end.AddHours(-25)));
        Assert.NotNull(p.LastDay(end.AddHours(-23)));
        Assert.Null(p.LastDay(end.AddHours(-22)));
        Assert.Null(MakePolls().LastDay(end.AddHours(-22)));         // nor after a restart

        Assert.Equal(end.AddDays(1), p.Extend(id, 1)!.Ends);         // more time, and the reminder moves along
        Assert.Null(p.LastDay(end.AddHours(-1)));
        Assert.NotNull(p.LastDay(end.AddHours(1)));
        p.Close(id);
        Assert.Null(p.Extend(id, 1));

        p.Ask("ann", null, DateTime.UtcNow.AddDays(1), [Title("b")]);
        Assert.Null(p.LastDay(DateTime.UtcNow.AddHours(2)));         // a day or less: no second alert
    }

    [Fact]
    public void A_poll_from_before_ends_were_needed_gets_a_week()
    {
        File.WriteAllText(Path.Combine(_dir, "p.json"), JsonSerializer.Serialize(new[] { new Poll("x", "ann", null, DateTime.UtcNow.AddDays(-30), null, null, [Title("a")], []) }, Json.Options));
        Assert.InRange((MakePolls().All[0].Ends!.Value - DateTime.UtcNow).TotalDays, 6.9, 7.1);
        Assert.True(MakePolls().All[0].IsOpen);
    }

    [Fact]
    public void Space_adds_up_files_and_views()
    {
        static JsonElement J(string s) => JsonDocument.Parse(s).RootElement.Clone();
        var items = new[]
        {
            J("""{"Id":"m","Type":"Movie","Name":"Film","ProductionYear":2001,"MediaSources":[{"Path":"/a","Size":100},{"Path":"/b","Size":50}]}"""),
            J("""{"Id":"s","Type":"Series","Name":"Show"}"""),
            J("""{"Id":"e1","Type":"Episode","Name":"1","SeriesId":"s","MediaSources":[{"Path":"/s1","Size":10}]}"""),
            J("""{"Id":"e2","Type":"Episode","Name":"2","SeriesId":"s","MediaSources":[{"Path":"/s1","Size":10}]}"""),   // a double episode in one file
            J("""{"Id":"x","Type":"Movie","Name":"No files"}"""),
        };
        var seen = new[]
        {
            ("ann", true, J("""{"Id":"m","Type":"Movie","UserData":{"PlayCount":3,"LastPlayedDate":"2026-05-01T10:00:00Z"}}""")),
            ("bo", false, J("""{"Id":"m","Type":"Movie","UserData":{"PlayCount":0}}""")),
            ("bo", true, J("""{"Id":"e1","Type":"Episode","SeriesId":"s","UserData":{"PlayCount":1}}""")),
            ("bo", true, J("""{"Id":"e2","Type":"Episode","SeriesId":"s","UserData":{"PlayCount":1}}""")),
        };
        var t = Space.Count(items, seen);
        Assert.Equal(3, t.Count);
        Assert.Equal((150L, 2, 1, 4), (t["m"].Size, t["m"].People, t["m"].Midway, t["m"].Plays));
        Assert.Equal(new DateTime(2026, 5, 1, 10, 0, 0, DateTimeKind.Utc), t["m"].Last);
        Assert.Equal((10L, 2, 1, 2), (t["s"].Size, t["s"].Episodes, t["s"].People, t["s"].Plays));
        Assert.Equal(0, t["x"].Size);
    }
}
