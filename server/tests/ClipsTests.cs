using Lightcone.Web;
using Xunit;

public sealed class ClipsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lc-clips-").FullName;
    private string Folder => Path.Combine(_dir, "Clips");
    private static readonly Account Ann = new() { Id = "ann", Username = "ann", DisplayName = "Ann" };
    private static readonly Account Bo = new() { Id = "bo", Username = "bo" };

    public void Dispose() => Directory.Delete(_dir, true);

    private Clips Make()
    {
        var c = new Clips(Path.Combine(_dir, "data"));
        c.Configure(true, Folder, 8L << 30);
        return c;
    }

    private static ClipUploadBody Body(string clientId = "c1", long size = 10, string file = "a.mp4", string? title = "Triple kill", string? game = "destiny 2") =>
        new(clientId, file, size, title, new ClipGame(game, null), null, null, null);

    private static async Task<Clip> Send(Clips c, ClipUploadBody b, Account who, ClipKey? key = null)
    {
        var (u, _) = c.StartUpload(b, who, key);
        var (_, clip) = await c.AppendAsync(u!, 0, new MemoryStream(new byte[b.Size]), default);
        return clip!;
    }

    [Theory]
    [InlineData("PdzRiPSzrx3QGkBwkOhD19c", true)]
    [InlineData("0c9d1f7e-3b1a-4a52-9f0e-5d1f3c2b7a66", true)]
    [InlineData("9f86d081884c7d659a2feaa0c55ad015", true)]
    [InlineData("MyCoolFortniteClip2026", false)]
    [InlineData("Replay_2026-12-31_14-20-11", false)]
    [InlineData("Warframe_2026_12_31_14_20", false)]
    [InlineData("counterstrike2highlights", false)]
    [InlineData("Triple kill on the bridge", false)]
    [InlineData("2026-12-31 14-20-11", false)]
    [InlineData("ACE", false)]
    [InlineData(null, false)]
    public void Random_file_names_are_no_titles(string? title, bool random) => Assert.Equal(random, Clips.IsMadeUp(title));

    [Fact]
    public async Task UploadResumesAfterARestartAndNeverDuplicates()
    {
        var c = Make();
        var (u, _) = c.StartUpload(Body(), Ann, null);
        Assert.Equal((4, null), await c.AppendAsync(u!, 0, new MemoryStream([1, 2, 3, 4]), default));

        c = new Clips(Path.Combine(_dir, "data"));   // the server restarted
        var (again, _) = c.StartUpload(Body(), Ann, null);
        Assert.Equal(u!.Id, again!.Id);
        Assert.Equal(0, c.Offset(again));   // whether the last piece got to the disk isn't known any more, so it's sent again
        Assert.Equal((4, null), await c.AppendAsync(again, 0, new MemoryStream([1, 2, 3, 4]), default));
        Assert.Equal(4, c.Offset(again));
        // A piece for the wrong place is not written; the answer says where to go on.
        Assert.Equal((4, null), await c.AppendAsync(again, 0, new MemoryStream([9, 9]), default));
        var (at, clip) = await c.AppendAsync(again, 4, new MemoryStream([5, 6, 7, 8, 9, 10]), default);
        Assert.Equal(10, at);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, File.ReadAllBytes(c.PathOf(clip!)));
        Assert.Equal("Destiny 2", clip!.Game);

        Assert.Equal(clip.Id, c.StartUpload(Body(), Ann, null).Clip!.Id);
        Assert.NotNull(c.StartUpload(Body(), Bo, null).Upload);          // someone else's clip with the same id
        Assert.NotNull(c.StartUpload(Body(size: 11), Ann, null).Upload); // the file changed
        Assert.Single(c.All);
    }

    [Fact]
    public async Task TooManyBytesAreRefused()
    {
        var c = Make();
        var (u, _) = c.StartUpload(Body(size: 3), Ann, null);
        await Assert.ThrowsAsync<ClipException>(() => c.AppendAsync(u!, 0, new MemoryStream(new byte[4]), default));
        Assert.Empty(c.All);
    }

    [Fact]
    public void RefusalsHaveTheirOwnStatus()
    {
        var c = Make();
        int Status(ClipUploadBody b) => Assert.Throws<ClipException>(() => c.StartUpload(b, Ann, null)).Status;
        Assert.Equal(400, Status(Body(file: "notes.txt")));
        Assert.Equal(400, Status(Body(clientId: " ")));
        Assert.Equal(413, Status(Body(size: 9L << 30)));
        Directory.Delete(Path.Combine(Folder, Clips.MetaName), true);    // the NAS share went away
        Assert.Equal(503, Status(Body()));
        c.Configure(false, Folder, 8L << 30);
        Assert.Equal(403, Status(Body()));
    }

    [Fact]
    public async Task NamesCantLeaveTheFolder()
    {
        var c = Make();
        var clip = await Send(c, Body(title: "../../../etc/passwd", game: "..", file: "../x.MP4"), Ann);
        Assert.StartsWith(Folder + "/Other/", Path.GetFullPath(c.PathOf(clip)));
        Assert.True(File.Exists(c.PathOf(clip)));
        var emoji = await Send(c, Body("c2", title: string.Concat(Enumerable.Repeat("🎮", 70)), game: null), Ann);
        Assert.True(File.Exists(c.PathOf(emoji)));
    }

    [Fact]
    public async Task DeletedClipsComeBackForAWeek()
    {
        var c = Make();
        var clip = await Send(c, Body(), Ann);
        c.Delete(clip.Id);
        Assert.False(File.Exists(c.PathOf(clip)));
        c.Restore(clip.Id);
        Assert.True(File.Exists(c.PathOf(clip)));

        c.Delete(clip.Id);
        Assert.Null(c.StartUpload(Body(), Ann, null).Clip!.Deleted);     // sending it again restores it
        c.Delete(clip.Id);
        c.Sweep(DateTime.UtcNow.AddDays(6));
        Assert.Single(c.All);
        c.Sweep(DateTime.UtcNow.AddDays(8));
        Assert.Empty(c.All);
        Assert.Empty(Directory.GetFiles(Path.Combine(Folder, Clips.MetaName, "deleted")));
    }

    [Fact]
    public async Task GameNamesKeepOneSpelling()
    {
        var c = Make();
        Assert.Equal("ARK: Survival Ascended", (await Send(c, Body("a", game: "ARK: Survival Ascended"), Ann)).Game);
        Assert.Equal("ARK: Survival Ascended", (await Send(c, Body("b", game: "ark: survival ascended"), Bo)).Game);
    }

    private static ProbeInfo Info(string codec, string container, params string[] audio) =>
        new(container, 30, codec, 1920, 1080, false, false, audio.Select((a, i) => new AudioTrack(i + 1, a, 2, null, null, i == 0)).ToList(), []);

    [Theory]
    [InlineData("h264", "yuv420p", "mov,mp4", 1, "all", false, false)]
    [InlineData("h264", "yuv420p", "mov,mp4", 0, "all", false, false)]
    [InlineData("h264", "yuv420p", "mov,mp4", 2, "none", true, true)]       // game and mic apart: mixed, video untouched
    [InlineData("h264", "yuv420p", "matroska,webm", 1, "none", true, true)]
    [InlineData("h264", "yuv444p", "mov,mp4", 1, "none", true, false)]
    [InlineData("hevc", "yuv420p", "mov,mp4", 1, "some", true, false)]
    [InlineData("av1", "yuv420p", "mov,mp4", 2, "none", true, false)]
    public void PlaybackPlans(string codec, string pix, string container, int tracks, string original, bool copy, bool keepVideo) =>
        Assert.Equal(new Clips.PlaybackPlan(original, copy, keepVideo), Clips.Plan(Info(codec, container, Enumerable.Repeat("aac", tracks).ToArray()), pix));

    [Fact]
    public void CodesWorkOnceAndKeysCanBeRevoked()
    {
        var k = new ClipKeys(Path.Combine(_dir, "keys.json"));
        var code = k.NewCode("ann");
        Assert.Equal(Pairing.PairResult.Ok, k.Connect(code[..3] + " " + code[3..], "Savefile", "PC", out var secret, out var key));
        Assert.Equal("ann", key!.AccountId);
        Assert.Equal(Pairing.PairResult.Wrong, k.Connect(code, "Savefile", "PC", out _, out _));
        Assert.Equal(key.Id, new ClipKeys(Path.Combine(_dir, "keys.json")).Check(secret)!.Id);
        Assert.DoesNotContain(secret, File.ReadAllText(Path.Combine(_dir, "keys.json")));
        k.Revoke(key.Id);
        Assert.Null(k.Check(secret));

        code = k.NewCode("ann");
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(Pairing.PairResult.Wrong, k.Connect("", null, null, out _, out _));
        }
        Assert.Equal(Pairing.PairResult.Locked, k.Connect(code, null, null, out _, out _));
    }

    [Theory]
    [InlineData("GET", "/api/clips/connection", true)]
    [InlineData("POST", "/api/clips/uploads", true)]
    [InlineData("PATCH", "/api/clips/uploads/0123456789abcdef0123456789abcdef", true)]
    [InlineData("DELETE", "/api/clips/0123456789ab", true)]
    [InlineData("GET", "/api/clips", false)]
    [InlineData("GET", "/api/clips/0123456789ab", false)]
    [InlineData("GET", "/api/clips/0123456789ab/video", false)]
    [InlineData("POST", "/api/clips/code", false)]
    [InlineData("POST", "/api/clips/batch", false)]
    [InlineData("POST", "/api/clips/0123456789ab/like", false)]
    [InlineData("DELETE", "/api/clips/0123456789ab/comments/0123456789ab", false)]
    [InlineData("DELETE", "/api/clips/keys/0123456789ab", false)]
    [InlineData("GET", "/api/home", false)]
    [InlineData("PUT", "/api/admin/clips", false)]
    public void KeysOnlySendClips(string method, string path, bool allowed) => Assert.Equal(allowed, ClipKeys.Allows(method, path));

    [Fact]
    public async Task A_caption_can_change_while_the_file_is_on_its_way()
    {
        var c = Make();
        c.StartUpload(Body("cap") with { Description = "First" }, Ann, null);
        var (u, _) = c.StartUpload(Body("cap") with { Description = "  Line one\nLine two  " }, Ann, null);
        Assert.Equal("Line one\nLine two", u!.Body.Description);
        // Saying nothing leaves it; an empty one takes it away.
        Assert.Equal("Line one\nLine two", c.StartUpload(Body("cap"), Ann, null).Upload!.Body.Description);
        Assert.Null(c.StartUpload(Body("cap") with { Description = "" }, Ann, null).Upload!.Body.Description);
        var clip = await Send(c, Body("cap") with { Description = "Done" }, Ann);
        Assert.Equal("Done", clip.Description);
        c.Delete(clip.Id);
        Assert.Equal("Again", c.StartUpload(Body("cap") with { Description = "Again" }, Ann, null).Clip!.Description);
    }

    [Fact]
    public async Task PrivateFollowsTheSendersLastWord()
    {
        var c = Make();
        Assert.False((await Send(c, Body("open"), Ann)).Private);
        var hidden = await Send(c, Body("mine") with { Private = true }, Ann);
        Assert.True(hidden.Private);

        // Asked again while it was on its way.
        var (u, _) = c.StartUpload(Body("late"), Ann, null);
        c.StartUpload(Body("late") with { Private = true }, Ann, null);
        var (_, late) = await c.AppendAsync(u!, 0, new MemoryStream(new byte[10]), default);
        Assert.True(late!.Private);

        // Sending a clip again leaves it as it is; only a deleted one comes back the way it is sent now.
        Assert.True(c.StartUpload(Body("mine") with { Private = false }, Ann, null).Clip!.Private);
        c.Delete(hidden.Id);
        Assert.True(c.StartUpload(Body("mine"), Ann, null).Clip!.Private);
        c.Delete(hidden.Id);
        Assert.False(c.StartUpload(Body("mine") with { Private = false }, Ann, null).Clip!.Private);
        Assert.True(new Clips(Path.Combine(_dir, "data")).Get(late.Id)!.Private);
    }

    [Fact]
    public async Task LikesCountOnceAndCommentsCanGo()
    {
        var c = Make();
        var clip = await Send(c, Body(), Ann);
        c.Like(clip.Id, "bo", true);
        c.Like(clip.Id, "bo", true);
        Assert.Equal(["bo"], c.Get(clip.Id)!.Likes);
        Assert.Throws<ClipException>(() => c.Comment(clip.Id, Bo, "  "));
        c.Comment(clip.Id, Bo, " nice one ");
        c.Comment(clip.Id, Ann, "thanks");
        var kept = new Clips(Path.Combine(_dir, "data")).Get(clip.Id)!;
        Assert.Equal(["nice one", "thanks"], kept.Comments.Select(x => x.Text));
        c.Uncomment(clip.Id, kept.Comments[0].Id);
        c.ForgetAccount("bo");
        Assert.Equal(["thanks"], c.Get(clip.Id)!.Comments.Select(x => x.Text));
        Assert.Empty(c.Get(clip.Id)!.Likes);
    }

    [Fact]
    public async Task ARemovedAccountTakesItsPrivateClipsAlong()
    {
        var c = Make();
        var open = await Send(c, Body("a"), Ann);
        var hidden = await Send(c, Body("b") with { Private = true }, Ann);
        var other = await Send(c, Body("c") with { Private = true }, Bo);
        c.ForgetAccount("ann");
        Assert.Null(c.Get(open.Id)!.Deleted);
        Assert.NotNull(c.Get(hidden.Id)!.Deleted);
        Assert.Null(c.Get(other.Id)!.Deleted);
    }

    private static byte[] Picture(string ext, int w, int h)
    {
        var f = Path.Combine(Path.GetTempPath(), $"lc-pic-{Guid.NewGuid():N}{ext}");
        using (var p = System.Diagnostics.Process.Start("ffmpeg", ["-loglevel", "error", "-f", "lavfi", "-i", $"testsrc2=size={w}x{h}", "-frames:v", "1", f])!)
        {
            p.WaitForExit();
        }
        var b = File.ReadAllBytes(f);
        File.Delete(f);
        return b;
    }

    private byte[] Video(string ext, params string[] args)
    {
        var f = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ext);
        using (var p = System.Diagnostics.Process.Start("ffmpeg", ["-loglevel", "error", .. args, f])!)
        {
            p.WaitForExit();
            Assert.Equal(0, p.ExitCode);
        }
        return File.ReadAllBytes(f);
    }

    private static async Task<Clip> SendVideo(Clips c, string name, byte[] data)
    {
        var (u, _) = c.StartUpload(Body(name, data.Length, name), Ann, null);
        var (_, clip) = await c.AppendAsync(u!, 0, new MemoryStream(data), default);
        return clip!;
    }

    private static string[] Src(string size, int fps, int seconds = 3) => ["-f", "lavfi", "-i", $"testsrc2=size={size}:rate={fps}:duration={seconds}", "-f", "lavfi", "-i", $"sine=duration={seconds}"];
    private static readonly string[] Noise = ["-vf", "noise=alls=40:allf=t", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p"];

    public static TheoryData<string, string, string[], int, int, double> Large => new()
    {
        { "4k.mp4", "h264", [.. Src("3840x2160", 30), .. Noise, "-b:v", "60M", "-c:a", "aac"], 1920, 1080, 30 },
        { "upright.mp4", "h264", [.. Src("1440x2560", 30), .. Noise, "-b:v", "40M", "-c:a", "aac"], 1080, 1920, 30 },
        { "fast.mp4", "h264", [.. Src("1280x720", 120), .. Noise, "-b:v", "30M", "-c:a", "aac"], 1280, 720, 60 },
        { "data.mp4", "h264", [.. Src("1920x1080", 60), .. Noise, "-b:v", "60M", "-c:a", "aac"], 1920, 1080, 60 },
        // Small already, and still made into what every device plays.
        { "small.mp4", "av1", [.. Src("640x360", 30), "-c:v", "libsvtav1", "-preset", "12", "-pix_fmt", "yuv420p", "-c:a", "aac"], 640, 360, 30 },
        { "tracks.mkv", "h264", [.. Src("640x360", 30), "-map", "0:v", "-map", "1:a", "-map", "1:a", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac"], 640, 360, 30 },
        { "hdr.mp4", "hevc", [.. Src("2560x1440", 30), "-pix_fmt", "yuv420p10le", "-c:v", "libx265", "-preset", "ultrafast", "-x265-params", "log-level=error:colorprim=bt2020:transfer=smpte2084:colormatrix=bt2020nc", "-c:a", "aac"], 1920, 1080, 30 },
    };

    [Theory]
    [MemberData(nameof(Large))]
    public async Task A_clip_becomes_one_small_file_that_plays_everywhere(string name, string codec, string[] make, int w, int h, double fps)
    {
        var c = Make();
        var data = Video(Path.GetExtension(name), make);
        var sent = await SendVideo(c, name, data);
        var was = c.PathOf(sent);
        await c.ProcessAsync(sent.Id);
        var clip = c.Get(sent.Id)!;
        Assert.Equal(("ready", "h264", "all", false, true), (clip.State, clip.Codec, clip.Original, clip.Copy, clip.Fitted));
        Assert.Equal((w, h, fps), (clip.Width, clip.Height, clip.Fps));
        Assert.EndsWith(".mp4", c.PathOf(clip));
        Assert.Equal(new FileInfo(c.PathOf(clip)).Length, clip.Size);
        Assert.True(clip.Size * 8 / clip.Duration < Clips.MostBitrate(w, h, fps) * 1.5, $"{codec}: {clip.Size}");
        // Only the one file is left, and sending the clip again still finds it.
        Assert.Equal([c.PathOf(clip)], Directory.GetFiles(Path.GetDirectoryName(was)!));
        Assert.Empty(Directory.GetFiles(Path.Combine(Folder, Clips.MetaName, "play")));
        Assert.Equal(clip.Id, c.StartUpload(Body(name, data.Length, name), Ann, null).Clip!.Id);
    }

    [Fact]
    public async Task A_clip_that_is_fine_stays_untouched()
    {
        var c = Make();
        var data = Video(".mp4", [.. Src("1920x1080", 30), "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac"]);
        var sent = await SendVideo(c, "ok.mp4", data);
        await c.ProcessAsync(sent.Id);
        Assert.Equal(("ready", "all", true, (long?)null), (c.Get(sent.Id)!.State, c.Get(sent.Id)!.Original, c.Get(sent.Id)!.Fitted, c.Get(sent.Id)!.SentSize));
        Assert.Equal(data, File.ReadAllBytes(c.PathOf(sent)));
    }

    [Fact]
    public async Task Older_clips_are_made_smaller_too_and_lose_their_extra_copy()
    {
        var c = Make();
        var sent = await SendVideo(c, "old.mp4", Video(".mp4", [.. Src("640x360", 30), "-c:v", "libsvtav1", "-preset", "12", "-pix_fmt", "yuv420p", "-c:a", "aac"]));
        c.Update(sent.Id, x => x with { State = "ready", Codec = "av1", Original = "some", Copy = true, CopySize = 5, Likes = ["bo"] });
        File.WriteAllText(c.CopyPath(sent), "12345");
        Assert.True(Clips.IsOlder(c.Get(sent.Id)!));
        await c.OlderAsync(sent.Id);
        var clip = c.Get(sent.Id)!;
        Assert.Equal(("h264", "all", false, 0L, true), (clip.Codec, clip.Original, clip.Copy, clip.CopySize, clip.Fitted));
        Assert.Equal(["bo"], clip.Likes);
        Assert.False(File.Exists(c.CopyPath(clip)));
        Assert.False(Clips.IsOlder(clip));
    }

    [Fact]
    public async Task The_original_stays_when_the_smaller_version_is_not_whole()
    {
        var c = Make();
        var whole = Video(".mp4", [.. Src("1920x1080", 60), .. Noise, "-b:v", "60M", "-c:a", "aac", "-movflags", "+faststart"]);
        var cut = whole[..(whole.Length / 2)];
        var sent = await SendVideo(c, "cut.mp4", cut);
        await c.ProcessAsync(sent.Id);
        var clip = c.Get(sent.Id)!;
        Assert.Equal(("ready", "all", true), (clip.State, clip.Original, clip.Fitted));
        Assert.Equal(cut, File.ReadAllBytes(c.PathOf(clip)));

        // Deleted while it was being converted: it comes back as it was sent and is done again.
        var gone = await SendVideo(c, "gone.mp4", whole);
        var work = c.ProcessAsync(gone.Id);
        c.Delete(gone.Id);
        await work;
        c.Restore(gone.Id);
        Assert.True(File.Exists(c.PathOf(c.Get(gone.Id)!)));
    }

    private static async Task<Clip> SendPicture(Clips c, string name, byte[] data)
    {
        var (u, _) = c.StartUpload(new(name, name, data.Length, "100%d done", new ClipGame("Warframe", null), null, "Found it. 🎉", null), Ann, null);
        var (_, shot) = await c.AppendAsync(u!, 0, new MemoryStream(data), default);
        await c.ProcessAsync(shot!.Id);
        return c.Get(shot.Id)!;
    }

    [Theory]
    [InlineData("a.png", 3840, 2160, true, "all")]
    [InlineData("b.jpg", 640, 360, false, "all")]
    [InlineData("c.BMP", 320, 180, true, "none")]
    public async Task A_screenshot_gets_a_small_picture_and_one_every_browser_shows(string name, int w, int h, bool copy, string original)
    {
        var c = Make();
        var shot = await SendPicture(c, name, Picture(Path.GetExtension(name).ToLowerInvariant(), w, h));
        Assert.Equal(("ready", w, h, copy, original, true), (shot.State, shot.Width, shot.Height, shot.Copy, shot.Original, shot.IsShot));
        Assert.Equal(("Found it. 🎉", "/social/shot/" + shot.Id), (shot.Description, shot.Url));
        Assert.True(shot.Thumb && File.Exists(c.ThumbPath(shot)) && File.Exists(c.CopyPath(shot)) == copy);
        c.Delete(shot.Id);
        Assert.Equal("ready", c.Restore(shot.Id)!.State);
        c.Delete(shot.Id);
        Assert.True(c.Purge(shot.Id));
        Assert.False(File.Exists(c.CopyPath(shot)) || File.Exists(c.ThumbPath(shot)));
    }

    [Fact]
    public async Task Something_else_named_like_a_picture_is_refused()
    {
        var c = Make();
        var bad = await SendPicture(c, "page.png", "<html><script>alert(1)</script></html>"u8.ToArray());
        Assert.Equal(("failed", false), (bad.State, bad.Thumb));
        Assert.Throws<ClipException>(() => c.StartUpload(Body(file: "a.svg"), Ann, null));
        Assert.Equal(413, Assert.Throws<ClipException>(() => c.StartUpload(Body(file: "a.png", size: Clips.MaxPictureBytes + 1), Ann, null)).Status);
    }
}
