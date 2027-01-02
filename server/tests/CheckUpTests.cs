using System.Diagnostics;
using System.Text.Json;
using Lightcone.Web;
using Xunit;

public class CheckUpTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("checkup").FullName;
    private string Root => Path.Combine(_dir, "media");

    public CheckUpTests() => Directory.CreateDirectory(Root);
    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class World(string root) : ICheckWorld
    {
        public bool Busy;
        public int News;
        public List<CheckFile> Files = [];
        public Task<bool> BusyAsync(CancellationToken ct) => Task.FromResult(Busy);
        public Task<List<CheckFile>> ListAsync(string? titleId, CancellationToken ct) => Task.FromResult(Files.Where(f => titleId == null || f.TitleId == titleId).ToList());
        public Task<List<string>> RootsAsync(CancellationToken ct) => Task.FromResult(new List<string> { root });
        public Task<string?> OriginalAsync(string tmdb, CancellationToken ct) => Task.FromResult<string?>("en");
        public void Found() => Interlocked.Increment(ref News);
    }

    private static CheckFile File_(string path, string?[]? sound = null, string?[]? subs = null) => new(path, path, "t:" + path, Path.GetFileName(path), 2000, false, null, path, "movie/1", sound ?? ["en"], subs ?? ["en"]);

    private string Make(string name, string extra = "", int seconds = 60)
    {
        var path = Path.Combine(Root, name);
        var psi = new ProcessStartInfo("ffmpeg", $"-v error -y -f lavfi -i testsrc2=s=320x180:r=24:d={seconds} -f lavfi -i sine=d={seconds} -f lavfi -i anullsrc=d={seconds} -map 0 {(extra == "" ? "-map 1" : extra)} -c:v libx264 -preset ultrafast -g 48 -c:a aac -t {seconds} \"{path}\"") { RedirectStandardError = true };
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, err);
        return path;
    }

    private string Cut(string from, string name, double part)
    {
        var b = File.ReadAllBytes(from);
        var to = Path.Combine(Root, name);
        File.WriteAllBytes(to, b[..(int)(b.Length * part)]);
        return to;
    }

    private CheckUp New(World w) => new(Path.Combine(_dir, "checkup.json"), w) { Beat = TimeSpan.FromMilliseconds(50), Settle = TimeSpan.Zero };

    private static async Task Until(Func<bool> ok)
    {
        for (var i = 0; i < 600; i++)
        {
            if (ok()) return;
            await Task.Delay(50);
        }
        throw new TimeoutException();
    }

    private async Task<string[]> Kinds(string path, bool full = false) => (await New(new World(Root)).CheckAsync(File_(path), full, default))!.Faults.Select(f => f.Kind).ToArray();

    [Fact]
    public async Task HealthyFilesPass()
    {
        Assert.Empty(await Kinds(Make("It's [ok].mkv"), full: true));
        Assert.Empty(await Kinds(Make("ok.mp4"), full: true));
        Assert.Empty(await Kinds(Make("ok.avi"), full: true));
        Assert.Empty(await Kinds(Make("short.mkv", seconds: 4)));
        Assert.Empty(await Kinds(Make("half.mkv", seconds: 30)));
    }

    [Theory]
    [InlineData("cut.mkv", "", "stops")]
    [InlineData("cut.mp4", "", "unreadable")]                                    // its index was at the end
    [InlineData("fast.mp4", "-map 1 -movflags +faststart", "stops")]
    public async Task HalfAFileIsFound(string name, string how, string kind) => Assert.Contains(kind, await Kinds(Cut(Make("whole-" + name, how), name, 0.5)));

    [Fact]
    public async Task OtherBrokenFiles()
    {
        var junk = Path.Combine(Root, "junk.mkv");
        File.WriteAllBytes(junk, Enumerable.Range(0, 100_000).Select(i => (byte)(i * 31 % 251)).ToArray());
        Assert.Equal(["unreadable"], await Kinds(junk));
        File.WriteAllText(junk, "");
        Assert.Equal(["empty"], await Kinds(junk));
        Assert.Equal(["gone"], await Kinds(Path.Combine(Root, "nothing.mkv")));
        Assert.Equal(["nopicture"], await Kinds(Make("sound.mka", "-map -0 -map 1")));
        Assert.Equal(["nosound"], await Kinds(Make("mute.mkv", "-an")));
    }

    [Fact]
    public async Task ASilentTrackIsFoundByItsPlace()
    {
        var r = await New(new World(Root)).CheckAsync(File_(Make("two.mkv", "-map 1 -map 2")), false, default);
        Assert.Equal(new CheckFault("silent", Count: 1), Assert.Single(r!.Faults));
    }

    [Fact]
    public async Task DamageInBetweenTakesAFullPlayAndStaysKnown()
    {
        var path = Make("film.mkv");
        var b = File.ReadAllBytes(path);
        new Random(1).NextBytes(b.AsSpan((int)(b.Length * 0.62), b.Length / 50));
        File.WriteAllBytes(path, b);
        var c = New(new World(Root));
        var f = File_(path);
        Assert.Empty((await c.CheckAsync(f, false, default))!.Faults);
        var d = Assert.Single((await c.CheckAsync(f, true, default))!.Faults);
        Assert.Equal("damaged", d.Kind);
        Assert.InRange(d.At!.Value, 15, 58);   // a minute of film goes by in a second here, so it can't tell closer
        Assert.Equal("damaged", Assert.Single((await c.CheckAsync(f, false, default))!.Faults).Kind);   // a quick look doesn't clear it
        Assert.True(c.Ask([f], false)!.Full);                                                            // and asking again plays all of it
        Make("film.mkv");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-1));
        Assert.Empty((await c.CheckAsync(f, false, default))!.Faults);                                   // another file is a new start
    }

    [Fact]
    public async Task ADriveThatIsAwayBreaksNothing()
    {
        var w = new World(Root);
        var c = New(w);
        w.Files = [File_(Path.Combine(Root, "a.mkv"))];   // the folder is there and empty, as an unmounted share is
        using var stop = new CancellationTokenSource();
        var run = c.RunAsync(stop.Token);
        await Until(() => c.Away.Count == 1);
        Assert.Null(c.Of(w.Files[0]));
        Assert.Equal(0, w.News);
        stop.Cancel();
        await run;
    }

    [Fact]
    public async Task ARoundWaitsForViewersAndRemembers()
    {
        var ok = Make("ok.mkv");
        var w = new World(Root) { Busy = true, Files = [File_(ok), File_(Cut(ok, "cut.mkv", 0.5))] };
        var c = New(w);
        using (var stop = new CancellationTokenSource())
        {
            var run = c.RunAsync(stop.Token);
            await Until(() => c.Waiting == "watching");
            Assert.Null(c.Of(w.Files[0]));
            // What an admin asks for doesn't wait.
            c.Ask([w.Files[0]], false);
            await Until(() => c.Asks.Single().State == "done");
            Assert.NotNull(c.Of(w.Files[0]));
            Assert.Null(c.Of(w.Files[1]));
            w.Busy = false;
            await Until(() => c.Of(w.Files[1]) != null && w.News == 1);
            stop.Cancel();
            await run;
        }
        var at = c.Of(w.Files[1])!.At;
        var later = New(w);
        using (var stop = new CancellationTokenSource())
        {
            var run = later.RunAsync(stop.Token);
            await Until(() => later.Files != null);
            await Task.Delay(500);
            Assert.Equal(at, later.Of(w.Files[1])!.At);   // not looked at twice
            Assert.Equal(1, w.News);
            later.Hide([w.Files[1]], "file", true);
            Assert.True(later.Hidden(w.Files[1], "file"));
            stop.Cancel();
            await run;
        }
    }

    [Theory]
    [InlineData("pt", "en", "", "dub")]        // made in English, only Portuguese
    [InlineData("sv", "en", "sv", "")]         // a dub in a language people here picked
    [InlineData("ja", "ja", "en", "")]
    [InlineData("pt", "", "en", "")]           // nobody knows what it was made in
    [InlineData("?", "en", "?", "")]           // no labels: nothing to say
    [InlineData("en", "en", "de", "nosubs")]
    public void SoundAndSubtitles(string sound, string original, string subs, string kinds)
    {
        static string?[] L(string s) => s == "" ? [] : s.Split(' ').Select(x => x == "?" ? null : x).ToArray();
        var p = CheckUpApi.Problems(File_("/a.mkv", L(sound), L(subs)), null, original == "" ? null : original, ["en", "sv"]).Select(x => x.Kind).ToList();
        if (kinds == "dub") p.Remove("nosubs");
        Assert.Equal(kinds == "" ? [] : [kinds], p);
    }

    [Fact]
    public void WordsForPeople()
    {
        var f = File_("/a.mkv", ["pt"], []);
        var p = CheckUpApi.Problems(f, new CheckResult(1, default, default, [new("stops", 1800, 3600, 7200)]), "en", ["en", "sv"]);
        Assert.Equal(["It stops somewhere between 30:00 and 1:00:00, of 2:00:00.", "The only sound is Portuguese, and it was made in English.", "No subtitles in English or Swedish."], p.Select(x => x.Text));
        Assert.Single(CheckUpApi.Problems(f, new CheckResult(1, default, default, [new("unreadable")]), "en", ["en"]));
    }

    [Fact]
    public void ReadsJellyfinsList()
    {
        const string json = """[{"Id":"s","Type":"Series","Name":"Show","ProductionYear":2011,"ProviderIds":{"Tmdb":"1399"}},{"Id":"e1","Type":"Episode","SeriesId":"s","SeriesName":"Show","Name":"Pilot","ParentIndexNumber":1,"IndexNumber":1,"MediaSources":[{"Id":"e1","Protocol":"File","Path":"/tv/a.mkv","MediaStreams":[{"Type":"Video"},{"Type":"Audio","Language":"eng"},{"Type":"Audio","Language":"und"},{"Type":"Subtitle","Language":"swe","IsForced":true},{"Type":"Subtitle","Language":"nob"}]}]},{"Id":"e2","Type":"Episode","SeriesId":"s","MediaSources":[{"Id":"e2","Path":"/tv/a.mkv"}]},{"Id":"e3","Type":"Episode","SeriesId":"s","LocationType":"Virtual"}]""";
        using var doc = JsonDocument.Parse(json);
        var f = Assert.Single(CheckWorld.Files(doc.RootElement.EnumerateArray().ToList()));
        Assert.Equal(("s", "Show", 2011, "S01E01 · Pilot", "tv/1399"), (f.TitleId, f.Title, f.Year, f.Part, f.Tmdb));
        Assert.Equal(["en", null], f.Sound);
        Assert.Equal(["no"], f.Subs);
    }

    [Theory]
    [InlineData("[h264 @ 0x1] error while decoding MB 15 22", true)]
    [InlineData("[matroska,webm @ 0x1] File ended prematurely", true)]
    [InlineData("[null @ 0x1] Application provided invalid, non monotonically increasing dts to muxer in stream 1: 5 >= 5", false)]
    [InlineData("[hevc @ 0x1] Could not find ref with POC 12", false)]
    public void KnowsDamageFromGrumbling(string line, bool damage) => Assert.Equal(damage, CheckUp.IsDamage(line));
}
