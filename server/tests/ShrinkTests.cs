using System.Diagnostics;
using System.Text.Json;
using Lightcone.Web;
using Xunit;

public class ShrinkTests
{
    private static ShrinkFacts Film(int w = 1920, int h = 1080, double gb = 20, string codec = "h264", string container = "matroska,webm", int? dv = null, int? dvBase = null, double fps = 23.976, params ShrinkSound[] sound) =>
        new(container, (long)(gb * 1e9), 7200, codec, w, h, fps, false, null, false, dv, dvBase, sound);

    [Theory]
    [InlineData(1920, 1080, "same", 1920, 1080, 5_000_000)]
    [InlineData(1920, 800, "same", 1920, 800, 5_000_000)]      // a wide film is still 1080p
    [InlineData(3840, 2160, "same", 3840, 2160, 16_000_000)]
    [InlineData(3840, 1600, "1080", 1920, 800, 5_000_000)]
    [InlineData(1920, 1080, "720", 1280, 720, 2_500_000)]
    [InlineData(1280, 720, "1080", 1280, 720, 2_500_000)]      // never scaled up
    [InlineData(1440, 1080, "720", 960, 720, 2_500_000)]
    public void PicksSizeAndRate(int w, int h, string target, int toW, int toH, long rate)
    {
        var p = Shrinker.Plan(Film(w, h), target);
        Assert.Equal((null, toW, toH, rate), (p.Why, p.Width, p.Height, p.VideoBitrate));
    }

    [Fact]
    public void LeavesWhatIsNotWorthIt()
    {
        Assert.NotNull(Shrinker.Plan(Film(gb: 5), "same").Why);                                 // 4.5 GB out of 5
        Assert.Null(Shrinker.Plan(Film(gb: 5), "720").Why);
        Assert.NotNull(Shrinker.Plan(Film(dv: 5, dvBase: 0), "same").Why);
        Assert.Null(Shrinker.Plan(Film(dv: 8, dvBase: 1), "same").Why);
        Assert.NotNull(Shrinker.Plan(Film(container: "avi"), "same").Why);
        Assert.NotNull(Shrinker.Plan(Film(codec: ""), "same").Why);
    }

    [Theory]
    [InlineData("truehd", 8, 0, 640_000L)]
    [InlineData("dts", 6, 1_509_000, 640_000L)]
    [InlineData("flac", 2, 0, 224_000L)]
    [InlineData("ac3", 6, 640_000, null)]
    [InlineData("aac", 2, 0, null)]
    public void OnlyBigSoundIsConverted(string codec, int channels, long rate, long? to) => Assert.Equal(to, Shrinker.NewBitrate(new ShrinkSound(1, codec, channels, rate)));

    [Fact]
    public void ReadsHdr10()
    {
        const string json = """{"frames":[{"side_data_list":[{"side_data_type":"Mastering display metadata","red_x":"34000/50000","red_y":"16000/50000","green_x":"13250/50000","green_y":"34500/50000","blue_x":"7500/50000","blue_y":"3000/50000","white_point_x":"15635/50000","white_point_y":"16450/50000","min_luminance":"50/10000","max_luminance":"10000000/10000"},{"side_data_type":"Content light level metadata","max_content":1000,"max_average":400}]}]}""";
        Assert.Equal("hdr10=1:repeat-headers=1:master-display=G(13250,34500)B(7500,3000)R(34000,16000)WP(15635,16450)L(10000000,50):max-cll=1000,400", Shrinker.HdrOf(json));
    }

    [Fact]
    public void FilesOfATitleFromJellyfin()
    {
        const string json = """[{"Id":"e1","Name":"Pilot","ParentIndexNumber":1,"IndexNumber":1,"MediaSources":[{"Id":"e1","Protocol":"File","Path":"/tv/a.mkv","Container":"mkv","Size":9000000000,"RunTimeTicks":36000000000,"MediaStreams":[{"Type":"Video","Codec":"hevc","Width":3840,"Height":2160,"BitDepth":10,"DvProfile":8,"DvBlSignalCompatibilityId":1,"RealFrameRate":23.976},{"Type":"Audio","Index":1,"Codec":"truehd","Channels":8}]}]},{"Id":"e2","Name":"Two","MediaSources":[{"Id":"e2","Protocol":"File","Path":"/tv/a.mkv"}]},{"Id":"e3","Name":"Missing"}]""";
        using var doc = JsonDocument.Parse(json);
        var f = Assert.Single(ShrinkApi.Files(doc.RootElement.EnumerateArray()));
        Assert.Equal(("e1", 1, 3840, true, 8), (f.ItemId, f.Season, f.Facts.Width, f.Facts.TenBit, f.Facts.DvProfile));
        Assert.Null(Shrinker.Plan(f.Facts, "1080").Why);
    }

    // ------------------------------------------------------------------ real conversions

    private sealed class World : IShrinkWorld
    {
        public bool Watched, Live;
        public string? Locked;
        public List<string> Swapped { get; } = [];
        public Task<bool> WatchedAsync(ShrinkJob job, CancellationToken ct) => Task.FromResult(Watched);
        public Task<bool> LiveAsync(CancellationToken ct) => Task.FromResult(Live);
        public Task<string?> OpenFolderAsync(string dir, CancellationToken ct) => Task.FromResult(Locked);
        public void Own(string file) { }
        public Task SwappedAsync(ShrinkJob job)
        {
            lock (Swapped) Swapped.Add(job.ItemId);
            return Task.CompletedTask;
        }
    }

    private static string Dir() => Directory.CreateTempSubdirectory("shrink").FullName;

    private static string Run(string tool, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(tool, args) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var err = p.StandardError.ReadToEndAsync();
        var o = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, err.Result);
        return o;
    }

    /// <summary>Big for its length, with two languages, one of them lossless, subtitles and chapters.</summary>
    private static string Make(string dir, string name, string video = "-c:v libx264 -preset ultrafast -b:v 30M -minrate 30M -maxrate 30M -bufsize 30M -x264-params nal-hrd=cbr", string more = "", int seconds = 12)
    {
        var mp4 = name.EndsWith("mp4");
        var (srt, meta, path) = (Path.Combine(dir, "s.srt"), Path.Combine(dir, "m.txt"), Path.Combine(dir, name));
        File.WriteAllText(srt, "1\n00:00:01,000 --> 00:00:02,000\nHello\n");
        File.WriteAllText(meta, ";FFMETADATA1\n[CHAPTER]\nTIMEBASE=1/1\nSTART=0\nEND=6\ntitle=One\n[CHAPTER]\nTIMEBASE=1/1\nSTART=6\nEND=12\ntitle=Two\n");
        Run("ffmpeg", $"-v error -y -f lavfi -i testsrc2=s=1920x1080:r=24:d={seconds} -f lavfi -i sine=300:d={seconds} -f lavfi -i sine=900:d={seconds} -i {srt} -i {meta} -map 0 -map 1 -map 2 -map 3 -map_metadata 4 -map_chapters 4 {video} " +
            $"-c:a:0 {(mp4 ? "aac" : "flac")} -c:a:1 ac3 -c:s {(mp4 ? "mov_text" : "srt")} -metadata:s:a:0 language=jpn -metadata:s:a:0 \"title=FLAC 2.0\" -metadata:s:a:1 language=eng -metadata:s:a:1 title=Commentary -metadata:s:v:0 BPS=30000000 {more} \"{path}\"");
        return path;
    }

    private static ShrinkJob Job(string path, string target = "720", string id = "a") => new(id, "t", "item", "item", "Film", null, path, target, "me", DateTime.UtcNow, "queued", new FileInfo(path).Length, 0, 12);

    private static async Task<ShrinkJob> Until(Shrinker s, Func<ShrinkJob, bool> ok, string id = "a")
    {
        for (var i = 0; i < 1200; i++)
        {
            if (s.Jobs.First(j => j.Id == id) is var j && ok(j))
            {
                return j;
            }
            await Task.Delay(50);
        }
        throw new TimeoutException(s.Jobs.First(j => j.Id == id).ToString());
    }

    [Theory]
    [InlineData("Film (2010).mkv")]
    [InlineData("Film's [cut].mp4")]
    public async Task ReplacesTheFileAndKeepsItsTracks(string name)
    {
        var dir = Dir();
        var path = Make(dir, name);
        var before = new FileInfo(path).Length;
        var world = new World();
        var s = new Shrinker(Path.Combine(dir, "shrink.json"), "none", world) { Beat = TimeSpan.FromMilliseconds(50) };
        using var stop = new CancellationTokenSource();
        var run = s.RunAsync(stop.Token);
        Assert.Equal(1, s.Add([Job(path)]));
        Assert.Equal(0, s.Add([Job(path, id: "b")]));   // it's in the queue already
        var j = await Until(s, j => !j.Open);
        Assert.True(j.State == "done", j.Error);
        Assert.Equal(new FileInfo(path).Length, j.After);
        Assert.Equal(before - j.After, s.Freed);
        Assert.Equal(["item"], world.Swapped);
        Assert.Empty(Directory.GetFiles(dir, ".lightcone-*"));
        Assert.Equal(3, Directory.GetFiles(dir).Length - 1);   // s.srt, m.txt, shrink.json and the film

        var f = (await Shrinker.ProbeAsync(path, default))!;
        Assert.Equal(("hevc", 1280, 720), (f.VideoCodec, f.Width, f.Height));
        var probe = Run("ffprobe", $"-v error -show_entries stream=codec_name:stream_tags:chapter_tags -of json -show_chapters \"{path}\"");
        Assert.Contains("jpn", probe);
        Assert.Contains("eng", probe);
        Assert.Contains("\"Two\"", probe);
        Assert.Contains(name.EndsWith("mp4") ? "mov_text" : "subrip", probe);
        Assert.DoesNotContain("30000000", probe);
        if (name.EndsWith("mkv"))
        {
            Assert.Equal(["eac3", "ac3"], f.Sound.Select(x => x.Codec));
            Assert.Contains("Commentary", probe);
            Assert.DoesNotContain("FLAC 2.0", probe);
        }
        stop.Cancel();
        await run;
    }

    [Fact]
    public async Task KeepsHdr()
    {
        var dir = Dir();
        var path = Make(dir, "hdr.mkv", "-c:v libx265 -preset ultrafast -b:v 30M -pix_fmt yuv420p10le -color_primaries bt2020 -color_trc smpte2084 -colorspace bt2020nc -x265-params log-level=error:hdr10=1:repeat-headers=1:strict-cbr=1:vbv-maxrate=30000:vbv-bufsize=30000:master-display=G(13250,34500)B(7500,3000)R(34000,16000)WP(15635,16450)L(10000000,50):max-cll=1000,400");
        var s = new Shrinker(Path.Combine(dir, "shrink.json"), "none", new World()) { Beat = TimeSpan.FromMilliseconds(50) };
        using var stop = new CancellationTokenSource();
        var run = s.RunAsync(stop.Token);
        s.Add([Job(path)]);
        var j = await Until(s, j => !j.Open);
        Assert.True(j.State == "done", j.Error);
        var probe = Run("ffprobe", $"-v error -select_streams v:0 -read_intervals %+#1 -show_frames -show_streams -of json \"{path}\"");
        Assert.Contains("smpte2084", probe);
        Assert.Contains("yuv420p10le", probe);
        Assert.Contains("\"max_content\": 1000", probe);
        stop.Cancel();
        await run;
    }

    [Fact]
    public async Task WaitsWhileWatchedAndStepsAside()
    {
        var dir = Dir();
        var path = Make(dir, "a.mkv");
        var before = new FileInfo(path).Length;
        var world = new World { Watched = true, Live = true };
        var s = new Shrinker(Path.Combine(dir, "shrink.json"), "none", world) { Beat = TimeSpan.FromMilliseconds(20) };
        using var stop = new CancellationTokenSource();
        var run = s.RunAsync(stop.Token);
        s.Add([Job(path)]);
        await Until(s, j => j.State == "converting");
        await Task.Delay(1500);
        Assert.True(s.SteppedAside);
        var at = s.Current!.Value.Progress;
        await Task.Delay(1500);
        Assert.Equal(at, s.Current!.Value.Progress);
        world.Live = false;
        await Until(s, j => j.State == "waiting");
        await Task.Delay(300);
        Assert.Equal(before, new FileInfo(path).Length);
        world.Watched = false;
        Assert.Equal("done", (await Until(s, j => !j.Open)).State);
        Assert.True(new FileInfo(path).Length < before);
        stop.Cancel();
        await run;
    }

    [Fact]
    public async Task ABrokenFileOrALockedFolderKeepsTheOriginal()
    {
        var dir = Dir();
        var path = Make(dir, "a.mkv");
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]);   // half a download; its header still says 12 seconds
        var cut = new FileInfo(path).Length;
        var other = Make(Directory.CreateDirectory(Path.Combine(dir, "b")).FullName, "b.mkv");
        var world = new World();
        var s = new Shrinker(Path.Combine(dir, "shrink.json"), "none", world) { Beat = TimeSpan.FromMilliseconds(50) };
        using var stop = new CancellationTokenSource();
        var run = s.RunAsync(stop.Token);
        s.Add([Job(path)]);
        Assert.Equal("failed", (await Until(s, j => !j.Open)).State);
        Assert.Equal(cut, new FileInfo(path).Length);
        world.Locked = "No.";
        s.Add([Job(other, id: "b")]);
        Assert.Equal("No.", (await Until(s, j => !j.Open, "b")).Error);
        Assert.Empty(world.Swapped);
        Assert.Empty(Directory.GetFiles(dir, ".lightcone-*", SearchOption.AllDirectories));
        stop.Cancel();
        await run;
    }

    [Fact]
    public async Task CancelRestartAndPause()
    {
        var dir = Dir();
        var path = Make(dir, "a.mkv");
        var before = new FileInfo(path).Length;
        var file = Path.Combine(dir, "shrink.json");
        var world = new World { Live = true };   // holds the conversion still
        var s = new Shrinker(file, "none", world) { Beat = TimeSpan.FromMilliseconds(20) };
        using (var stop = new CancellationTokenSource())
        {
            var run = s.RunAsync(stop.Token);
            s.Add([Job(path)]);
            await Until(s, j => j.State == "converting");
            s.Cancel(null);
            Assert.Equal("cancelled", (await Until(s, j => !j.Open)).State);
            s.Add([Job(path, id: "b")]);
            await Until(s, j => j.State == "converting", "b");
            stop.Cancel();   // the server goes down in the middle
            await run;
        }
        Assert.Equal(before, new FileInfo(path).Length);
        Assert.Empty(Directory.GetFiles(dir, ".lightcone-*"));

        world.Live = false;
        s = new Shrinker(file, "none", world) { Beat = TimeSpan.FromMilliseconds(20) };
        s.SetPaused(true);
        using var again = new CancellationTokenSource();
        var second = s.RunAsync(again.Token);
        await Task.Delay(300);
        Assert.Equal("queued", s.Jobs.First(j => j.Id == "b").State);
        s.SetPaused(false);
        Assert.Equal("done", (await Until(s, j => !j.Open, "b")).State);
        again.Cancel();
        await second;
    }

    [Fact]
    public async Task ARestartRightAfterTheSwapIsNotAFailure()
    {
        var dir = Dir();
        var path = Path.Combine(dir, "a.mkv");
        File.WriteAllBytes(path, new byte[100]);
        var file = Path.Combine(dir, "shrink.json");
        File.WriteAllText(file, JsonSerializer.Serialize(new { paused = false, freed = 0, jobs = new[] { Job(path) with { State = "swapping", Before = 1000, After = 100 } } }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var world = new World();
        var s = new Shrinker(file, "none", world);
        using var stop = new CancellationTokenSource();
        var run = s.RunAsync(stop.Token);
        Assert.Equal("done", (await Until(s, j => !j.Open)).State);
        Assert.Equal(900, s.Freed);
        Assert.Single(world.Swapped);
        stop.Cancel();
        await run;
    }
}
