using Lightcone.Host.Library;
using Lightcone.Web;
using Xunit;

public sealed class MoveTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("lc-move-").FullName;
    private readonly string _far = Directory.CreateDirectory($"/dev/shm/lc-move-{Guid.NewGuid():N}").FullName;   // another disk, so nothing is linked
    private readonly CancellationTokenSource _end = new();
    public void Dispose()
    {
        _end.Cancel();
        Directory.Delete(_root, true);
        if (Directory.Exists(_far))
        {
            Directory.Delete(_far, true);
        }
    }

    private sealed class World : IMoveWorld
    {
        public volatile bool Busy;
        public Func<MoveJob, Dictionary<string, string>> Carry = _ => new() { ["old"] = "new" };
        public Action<MoveJob>? Look;
        public List<string> Did = [];
        public Task<bool> BusyAsync(bool close, CancellationToken ct) => Task.FromResult(Busy);
        public Task<string?> OpenAsync(MoveTree tree, CancellationToken ct) => Task.FromResult<string?>(null);
        public void Own(string path, bool folder) { }
        public Task<Dictionary<string, string>> CarryAsync(MoveJob job, CancellationToken ct) { Did.Add("carry"); return Task.FromResult(Carry(job)); }
        public Task LastLookAsync(MoveJob job, CancellationToken ct) { Did.Add("look"); Look?.Invoke(job); return Task.CompletedTask; }
        public Task GoneAsync(MoveJob job, CancellationToken ct) { Did.Add("gone " + string.Join(",", job.Ids.Select(i => i.Key + ">" + i.Value))); return Task.CompletedTask; }
    }

    private string Title(string name = "Film (2001)", int size = 9_000_000)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, "Movies", name)).FullName;
        var bytes = new byte[size];
        new Random(7).NextBytes(bytes);
        File.WriteAllBytes(Path.Combine(dir, "film.mkv"), bytes);
        File.SetLastWriteTimeUtc(Path.Combine(dir, "film.mkv"), new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        Directory.CreateDirectory(Path.Combine(dir, "Subs", "empty"));
        File.WriteAllText(Path.Combine(dir, "Subs", "en.srt"), "hi");
        File.WriteAllText(Path.Combine(dir, "nothing.txt"), "");
        return dir;
    }

    private static MoveJob Job(string from, string root, string id = "a") =>
        new(id, "old", "Film", false, [new(from, Path.Combine(root, Path.GetFileName(from)))], root, "me", DateTime.UtcNow, "queued", 0, 0)
        {
            Drives = Mover.DrivesOf([Path.GetDirectoryName(from)!, root]),
        };

    private Mover Start(World w, string file = "moves.json", double patience = 30)
    {
        var m = new Mover(Path.Combine(_root, file), w) { Beat = TimeSpan.FromMilliseconds(20), Patience = TimeSpan.FromSeconds(patience) };
        _ = Task.Run(() => m.RunAsync(_end.Token));
        return m;
    }

    private static async Task<MoveJob> Until(Mover m, Func<MoveJob, bool> what, string id = "a")
    {
        for (var i = 0; i < 500; i++)
        {
            if (m.Jobs.FirstOrDefault(j => j.Id == id) is { } j && what(j))
            {
                return j;
            }
            await Task.Delay(20);
        }
        throw new TimeoutException(m.Jobs.FirstOrDefault(j => j.Id == id)?.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_title_moves_whole_and_the_original_goes_last(bool far)
    {
        var from = Title();
        var was = File.ReadAllBytes(Path.Combine(from, "film.mkv"));
        var root = far ? _far : Directory.CreateDirectory(Path.Combine(_root, "Other")).FullName;
        var w = new World { Look = j => Assert.True(File.Exists(Path.Combine(from, "film.mkv")) && File.Exists(Path.Combine(j.Trees[0].To, "film.mkv"))) };
        var m = Start(w);
        m.Add([Job(from, root)]);
        Assert.True(m.Touches(from));
        var j = await Until(m, x => !x.Open);
        Assert.Equal(("done", null, 3), (j.State, j.Note, j.Files));
        var to = Path.Combine(root, "Film (2001)");
        Assert.Equal(was, File.ReadAllBytes(Path.Combine(to, "film.mkv")));
        Assert.Equal(2020, File.GetLastWriteTimeUtc(Path.Combine(to, "film.mkv")).Year);
        Assert.True(Directory.Exists(Path.Combine(to, "Subs", "empty")) && File.Exists(Path.Combine(to, "nothing.txt")));
        Assert.False(Directory.Exists(from));
        Assert.Equal(["Film (2001)"], Directory.EnumerateFileSystemEntries(root).Select(Path.GetFileName));
        Assert.Equal(["carry", "look", "gone old>new"], w.Did);
        Assert.Equal("new", m.Now("old"));
        Assert.Equal("new", new Mover(Path.Combine(_root, "moves.json"), w).Now("old"));
    }

    [Fact]
    public async Task Something_with_that_name_is_never_written_over()
    {
        var from = Title();
        var there = Directory.CreateDirectory(Path.Combine(_far, "Film (2001)")).FullName;
        File.WriteAllText(Path.Combine(there, "film.mkv"), "mine");
        var m = Start(new World());
        m.Add([Job(from, _far)]);
        var j = await Until(m, x => !x.Open);
        Assert.Equal("failed", j.State);
        Assert.Contains("already something called Film (2001)", j.Error);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(there, "film.mkv")));
        Assert.True(File.Exists(Path.Combine(from, "film.mkv")));
    }

    [Fact]
    public async Task When_Jellyfin_does_not_see_it_the_copy_goes_and_the_original_stays()
    {
        var from = Title();
        var m = Start(new World { Carry = _ => throw new MoveFailed("not seen") });
        m.Add([Job(from, _far)]);
        var j = await Until(m, x => !x.Open);
        Assert.Equal(("failed", "not seen"), (j.State, j.Error));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_far));
        Assert.Equal(3, Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Count());
        Assert.Null(m.Now("old"));
    }

    [Fact]
    public async Task When_Jellyfin_keeps_refusing_it_ends_and_the_original_stays()
    {
        var from = Title();
        var times = 0;
        var m = Start(new World { Carry = _ => { times++; throw new HttpRequestException("Jellyfin answered 500", null, System.Net.HttpStatusCode.InternalServerError); } });
        m.Add([Job(from, _far)]);
        var j = await Until(m, x => !x.Open);
        Assert.Equal(("failed", 3), (j.State, times));
        Assert.Contains("Jellyfin answered 500", j.Error);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_far));
        Assert.True(File.Exists(Path.Combine(from, "film.mkv")));
    }

    [Fact]
    public async Task While_Jellyfin_is_away_it_waits()
    {
        var from = Title();
        var times = 0;
        var m = Start(new World { Carry = _ => ++times < 6 ? throw new HttpRequestException("connection refused") : [] });
        m.Add([Job(from, _far)]);
        Assert.Equal("done", (await Until(m, x => !x.Open)).State);
    }

    [Fact]
    public void What_Jellyfin_cannot_read_back_is_left_out()
    {
        var item = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse("""{"Name":"Film","People":[{"Name":"A"}],"Trickplay":{"a":{"320":{"Width":320}}},"MediaSources":[]}""")!;
        Assert.Equal("""{"Name":"Film","People":[{"Name":"A"}]}""", JellyfinAdmin.Writable(item));
        Assert.True(item.ContainsKey("Trickplay"));
    }

    [Fact]
    public async Task It_waits_while_someone_watches_and_can_be_cancelled()
    {
        var from = Title();
        var w = new World { Busy = true };
        var m = Start(w);
        m.Add([Job(from, _far)]);
        await Until(m, x => x.State == "copying" && m.SteppedAside);
        m.Cancel(["a"]);
        await Until(m, x => x.State == "cancelled");
        for (var i = 0; i < 100 && Directory.EnumerateFileSystemEntries(_far).Any(); i++)
        {
            await Task.Delay(20);
        }
        Assert.Empty(Directory.EnumerateFileSystemEntries(_far));
        Assert.True(File.Exists(Path.Combine(from, "film.mkv")));
        w.Busy = false;
        m.Retry("a");
        Assert.Equal("done", (await Until(m, x => !x.Open)).State);
    }

    [Fact]
    public async Task A_drive_that_drops_out_gets_time_to_come_back()
    {
        var from = Title();
        Directory.Move(_far, _far + "-off");
        var m = Start(new World());
        m.Add([Job(from, _far)]);
        await Until(m, x => x.State == "away");
        Assert.False(Directory.Exists(_far));   // nothing is made where the drive should be
        Directory.Move(_far + "-off", _far);
        Assert.Equal("done", (await Until(m, x => !x.Open)).State);
    }

    [Fact]
    public async Task A_drive_that_drops_out_during_the_clean_up_loses_nothing()
    {
        var from = Title();
        var w = new World { Look = _ => Directory.Move(_far, _far + "-off") };
        var m = Start(w);
        m.Add([Job(from, _far)]);
        await Until(m, x => x.State == "removing");
        await Task.Delay(200);
        Assert.Equal(3, Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Count());
        Directory.Move(_far + "-off", _far);
        Assert.Equal(("done", null), ((await Until(m, x => !x.Open)).State, m.Jobs[0].Note));
        Assert.False(Directory.Exists(from));
    }

    [Fact]
    public async Task A_drive_that_stays_away_ends_it_with_the_original_untouched()
    {
        var from = Title();
        var job = Job(from, Path.Combine(_far, "gone"));
        var m = Start(new World(), patience: 0.2);
        m.Add([job]);
        var j = await Until(m, x => !x.Open);
        Assert.Equal("failed", j.State);
        Assert.StartsWith("The original is untouched.", j.Error);
        Assert.True(File.Exists(Path.Combine(from, "film.mkv")));
    }

    [Fact]
    public async Task What_changes_at_the_last_moment_stays()
    {
        var from = Title();
        var w = new World { Look = _ => { File.WriteAllText(Path.Combine(from, "Subs", "en.srt"), "better"); File.WriteAllText(Path.Combine(from, "new.srt"), "new"); } };
        var m = Start(w);
        m.Add([Job(from, _far)]);
        var j = await Until(m, x => !x.Open);
        Assert.Equal("done", j.State);
        Assert.NotNull(j.Note);
        Assert.Equal(["en.srt", "new.srt"], Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Select(Path.GetFileName).Order());
    }

    [Fact]
    public async Task After_a_restart_it_goes_on_with_what_was_copied()
    {
        var from = Title();
        var w = new World { Busy = true };
        using var first = new CancellationTokenSource();
        var m1 = new Mover(Path.Combine(_root, "moves.json"), w) { Beat = TimeSpan.FromMilliseconds(20) };
        var run = Task.Run(() => m1.RunAsync(first.Token));
        m1.Add([Job(from, _far)]);
        await Until(m1, x => x.State == "copying");
        first.Cancel();
        await run;
        Assert.Equal("copying", m1.Jobs[0].State);
        w.Busy = false;
        // Cut off in every later state too: each step can be done again.
        foreach (var at in new[] { "settling", "removing" })
        {
            using var stop = new CancellationTokenSource();
            var m2 = new Mover(Path.Combine(_root, "moves.json"), new World
            {
                Carry = _ => at == "settling" ? Stop() : new() { ["old"] = "new" },
            }) { Beat = TimeSpan.FromMilliseconds(20) };
            Dictionary<string, string> Stop() { stop.Cancel(); throw new OperationCanceledException(); }
            var go = Task.Run(() => m2.RunAsync(stop.Token));
            if (at == "settling")
            {
                await go;
                Assert.Equal("settling", m2.Jobs[0].State);
                Assert.Equal(3, Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Count());
                continue;
            }
            Assert.Equal("done", (await Until(m2, x => !x.Open)).State);
            stop.Cancel();
        }
        Assert.Equal(3, Directory.EnumerateFiles(Path.Combine(_far, "Film (2001)"), "*", SearchOption.AllDirectories).Count());
        Assert.False(Directory.Exists(from));
    }

    [Fact]
    public async Task Links_are_not_moved()
    {
        var from = Title();
        File.CreateSymbolicLink(Path.Combine(from, "link.mkv"), "/etc/hostname");
        var m = Start(new World());
        m.Add([Job(from, _far)]);
        Assert.Contains("link", (await Until(m, x => !x.Open)).Error);
    }

    [Fact]
    public void Ids_follow_more_than_one_move_and_back_again()
    {
        var all = new Dictionary<string, string>();
        Mover.Remember(all, new Dictionary<string, string> { ["a"] = "b" });
        Mover.Remember(all, new Dictionary<string, string> { ["b"] = "c" });
        Assert.Equal(("c", "c"), (all["a"], all["b"]));
        Mover.Remember(all, new Dictionary<string, string> { ["c"] = "a" });
        Assert.False(all.ContainsKey("a"));
        Assert.Equal(("a", "a"), (all["b"], all["c"]));
    }

    [Fact]
    public void What_belongs_to_a_title_goes_along()
    {
        string F(string rel) { var p = Path.Combine(_root, "lib", rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, ""); return p; }
        var lib = Path.Combine(_root, "lib");
        var own = F("Own (2001)/own.mkv"); F("Own (2001)/poster.jpg");
        var loose = F("Loose (2002).mkv"); var srt = F("Loose (2002).en.srt"); var other = F("Loose (2002) 2.mkv");
        var a = F("Box/One.mkv"); var b = F("Box/Two.mkv"); F("Box/Two.srt");
        string[] movies = [own, loose, other, a, b];
        Assert.Equal([(Path.Combine(lib, "Own (2001)"), lib)], MoveApi.Parts([own], false, [lib], movies).Parts);
        Assert.Equal([srt, loose], MoveApi.Parts([loose], false, [lib], movies).Parts.Select(p => p.From).Order());
        Assert.Equal([a], MoveApi.Parts([a], false, [lib], movies).Parts.Select(p => p.From));
        // A library inside another one: the deepest counts, and a folder with one in it isn't the title's own.
        Assert.Equal([(a, Path.Combine(lib, "Box"))], MoveApi.Parts([a], false, [lib, Path.Combine(lib, "Box")], movies).Parts);
        Assert.NotNull(MoveApi.Parts(["/elsewhere/x.mkv"], false, [lib], movies).Why);
        Assert.NotNull(MoveApi.Parts([lib], true, [lib], movies).Why);
    }

    [Fact]
    public void A_show_in_several_folders_is_one_title_with_all_of_its_size()
    {
        static List<System.Text.Json.JsonElement> J(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement.EnumerateArray().ToList();
        const string a = """{"Id":"a","Type":"Series","Name":"Adventure Time","ProviderIds":{"Tvdb":"152831"}}""", b = """{"Id":"b","Type":"Series","Name":"Adventure Time","ProviderIds":{"Tvdb":"152831"}}""",
            other = """{"Id":"c","Type":"Series","Name":"Else","ProviderIds":{"Tvdb":"1"}}""";
        static string Ep(string id, string of, string path, string size) => $$"""{"Id":"{{id}}","Type":"Episode","Name":"E","SeriesId":"{{of}}","MediaSources":[{"Path":"{{path}}"{{size}}}]}""";
        var all = J($"[{a},{b},{other},{Ep("1", "a", "/nas/tv/AT S01/1.mkv", ",\"Size\":10")},{Ep("2", "b", "/srv/tv/AT S02/1.mkv", "")}]");
        var same = Space.Same(all, J($"[{a},{other}]"));
        Assert.Equal("a", Assert.Single(same).Value);
        var t = Space.Count(all, [], null, ["/nas/tv", "/srv/tv"], new Dictionary<string, FileLook> { ["/srv/tv/AT S02/1.mkv"] = new(true, "k", 5) }, same);
        Assert.Equal(["a", "c"], t.Keys.Order());
        Assert.Equal((15L, 2), (t["a"].Size, t["a"].Episodes));
        Assert.Equal(["/nas/tv", "/srv/tv"], t["a"].Folders);
        Assert.Equal(["b"], t["a"].Also);

        // Two entries for the same file: one row, one episode, one time its size. The one that was watched stays.
        all = J($"[{a},{other},{Ep("1", "a", "/nas/tv/AT/1.mkv", "")},{Ep("2", "c", "/srv/tv/AT/1.mkv", "")}]");
        var one = new FileLook(true, "k", 5);
        var looked = new Dictionary<string, FileLook> { ["/nas/tv/AT/1.mkv"] = one, ["/srv/tv/AT/1.mkv"] = one };
        t = Space.Count(all, [("me", true, J($"[{Ep("2", "c", "", "")}]")[0])], null, null, looked);
        Assert.Equal((5L, 1), (Assert.Single(t).Value.Size, t["c"].Episodes));
        t = Space.Count(all, [], null, null, looked, new Dictionary<string, string> { ["c"] = "a" });
        Assert.Equal((5L, 1), (Assert.Single(t).Value.Size, t["a"].Episodes));
        // What was in a folder that is empty now doesn't count beside what is there.
        looked["/srv/tv/AT/1.mkv"] = new FileLook(false);
        t = Space.Count(J($"[{a},{b},{Ep("1", "a", "/nas/tv/AT/1.mkv", "")},{Ep("2", "b", "/srv/tv/AT/1.mkv", ",\"Size\":5")}]"), [], null, null, looked, new Dictionary<string, string> { ["b"] = "a" });
        Assert.Equal((5L, 1), (Assert.Single(t).Value.Size, t["a"].Episodes));
    }

    [Fact]
    public void No_file_is_taken_twice()
    {
        string F(string n) { var p = Path.Combine(_root, n); File.WriteAllText(p, n); return p; }
        var (a, b) = (F("a"), F("b"));
        File.CreateSymbolicLink(Path.Combine(_root, "again"), a);   // stands in for a folder shared twice
        Assert.Equal([a, b], FileLook.Once([a, Path.Combine(_root, "again"), b, Path.Combine(_root, "gone")]));
        Assert.Equal(1, FileLook.At(a)!.Size);
        Assert.Equal(["/gone/1"], FileLook.Once(["/gone/1"]));
        Assert.Single(FileLook.Once([_root, _root + "/."]));
    }

    [Fact]
    public void Kept_things_get_the_new_id()
    {
        const string was = "94867febba5290a9a99b488fc2744c34", now = "877c84ee9775100db97c8d1a9fda03f7";
        var ids = new Dictionary<string, string> { [was] = now };
        Assert.Equal($"jellyfin:s:{now}|{now}", Renamed.Text($"jellyfin:s:{was}|{was}", ids));
    }
}
