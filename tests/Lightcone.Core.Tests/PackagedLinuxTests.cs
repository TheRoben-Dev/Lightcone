using System.Text;
using Lightcone.Core.Steam;
using Lightcone.Host;
using Lightcone.Host.Updates;
using Lightcone.Playback;
using Xunit;

namespace Lightcone.Core.Tests;

/// <summary>Command-line opening, packaged installs, Steam shortcuts and the hwdec order (none of it starts playback).</summary>
public class PackagedLinuxTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lightcone-pkg-" + Guid.NewGuid().ToString("N")[..8]);

    public PackagedLinuxTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static readonly Func<string, bool> NoFiles = _ => false;

    // ---- argument parsing ----

    // Opening from the command line is Linux/macOS only (Windows takes --play= alone).
    [UnixFact]
    public void RelativeAndAbsolutePathsBecomeAbsolute()
    {
        var r = OpenArgs.Parse(["movie.mkv", "../music/song.flac", "/srv/media/a.mp4", "./x/../y.webm"], "/home/me/Videos", out var bad, NoFiles);
        Assert.Empty(bad);
        Assert.Equal(["/home/me/Videos/movie.mkv", "/home/me/music/song.flac", "/srv/media/a.mp4", "/home/me/Videos/y.webm"], r.Items);
        Assert.False(r.Enqueue);
        Assert.False(r.QuitOnEnd);
    }

    [Theory]
    [InlineData("file:///home/me/My%20Movie%20(2019).mkv", "/home/me/My Movie (2019).mkv")]
    [InlineData("file:///home/me/F%C3%B6r%20alla%20%E6%98%A0%E7%94%BB.mp4", "/home/me/För alla 映画.mp4")]
    [InlineData("file://localhost/srv/a%2Bb.flac", "/srv/a+b.flac")]
    [InlineData("file:///tmp/100%.mkv", "/tmp/100%.mkv")]          // a stray % stays
    [InlineData("file:///tmp/a.mkv?x=1#t=5", "/tmp/a.mkv")]
    public void FileUrisArePercentDecoded(string uri, string expected) =>
        Assert.Equal(expected, OpenArgs.Normalize(uri, "/", NoFiles));

    // Opening from the command line is Linux/macOS only (Windows takes --play= alone).
    [UnixFact]
    public void AlreadyDecodedFileUriThatExistsIsKeptAsIs()
    {
        // Godot decodes file:// arguments itself; "a%41.mkv" on disk must not turn into "aA.mkv".
        var path = Path.Combine(_root, "a%41.mkv");
        File.WriteAllText(path, "");
        Assert.Equal(path, OpenArgs.Normalize("file://" + path, "/", File.Exists));
    }

    [Theory]
    [InlineData("https://example.com/films/Big%20Buck.mp4?token=abc")]
    [InlineData("http://192.168.1.5:8096/Videos/1/stream.mkv")]
    public void UrlsPassThrough(string url) => Assert.Equal(url, OpenArgs.Normalize(url, "/", NoFiles));

    [Theory]
    [InlineData("smb://nas/share/a.mkv")]
    [InlineData("file://otherhost/a.mkv")]
    [InlineData("")]
    public void OtherSchemesAreNotItems(string arg) => Assert.Null(OpenArgs.Normalize(arg, "/", NoFiles));

    // Opening from the command line is Linux/macOS only (Windows takes --play= alone).
    [UnixFact]
    public void SeveralItemsKeepTheirOrderAndFlagsGoAnywhere()
    {
        var r = OpenArgs.Parse(["b.mkv", "--enqueue", "https://x.test/a.mp3", "--quit-on-end", "file:///c%20d.flac"], "/m", out var bad, NoFiles);
        Assert.Empty(bad);
        Assert.Equal(["/m/b.mkv", "https://x.test/a.mp3", "/c d.flac"], r.Items);
        Assert.True(r.Enqueue);
        Assert.True(r.QuitOnEnd);
    }

    // Opening from the command line is Linux/macOS only (Windows takes --play= alone).
    [UnixFact]
    public void DoubleDashEndsOptionsAndUnknownOptionsAreReported()
    {
        var r = OpenArgs.Parse(["--fullscreen", "--", "--enqueue"], "/m", out var bad, NoFiles);
        Assert.Equal(["--fullscreen"], bad);
        Assert.Equal(["/m/--enqueue"], r.Items);
        Assert.False(r.Enqueue);
    }

    // Opening from the command line is Linux/macOS only (Windows takes --play= alone).
    [UnixFact]
    public void AppArgumentsSkipGodotOptionsAndTestFolders()
    {
        var r = OpenArgs.FromApp(
            ["--rendering-driver", "opengl3", "/v/a.mkv", "--windowed", "--enqueue"],
            ["--smoke", "/tmp/shots", "b.flac", "--play=https://x.test/c.mp4", "--quit-on-end", "--self-test"],
            "/home/me", NoFiles);
        Assert.Equal(["/v/a.mkv", "/home/me/b.flac", "https://x.test/c.mp4"], r.Items);
        Assert.True(r.Enqueue);
        Assert.True(r.QuitOnEnd);
    }

    [Fact]
    public void RestartArgumentsDropOpenedItems()
    {
        var kept = OpenArgs.WithoutItems(["--rendering-driver", "opengl3", "/v/a.mkv", "--windowed", "--enqueue", "b.mp3"], "/x");
        Assert.Equal(["--rendering-driver", "opengl3", "--windowed"], kept);
    }

    [Fact]
    public void FolderPlaysItsMediaInNaturalOrder()
    {
        foreach (var f in new[] { "Episode 10.mkv", "episode 2.mkv", "Episode 1.mkv", "cover.jpg", ".hidden.mkv", "notes.txt", "Theme.flac" })
        {
            File.WriteAllText(Path.Combine(_root, f), "");
        }
        Directory.CreateDirectory(Path.Combine(_root, "Extras"));
        File.WriteAllText(Path.Combine(_root, "Extras", "x.mkv"), "");
        var list = OpenArgs.Expand([_root, "https://x.test/y.mp4"]).Select(p => OpenArgs.IsUrl(p) ? p : Path.GetFileName(p)).ToList();
        Assert.Equal(["Episode 1.mkv", "episode 2.mkv", "Episode 10.mkv", "Theme.flac", "https://x.test/y.mp4"], list);
    }

    [Fact]
    public void NaturalSortComparesNumbersAsNumbers()
    {
        var names = new List<string> { "track 10", "Track 9", "track 1", "track 01b", "a", "track 100" };
        names.Sort(NaturalComparer.Instance);
        Assert.Equal(["a", "track 1", "track 01b", "Track 9", "track 10", "track 100"], names);
    }

    [Theory]
    [InlineData("/m/song.FLAC", true)]
    [InlineData("https://x.test/a.opus?sig=1", true)]
    [InlineData("/m/film.mkv", false)]
    public void AudioOpensInTheMusicPlayer(string item, bool audio) => Assert.Equal(audio, OpenArgs.IsAudio(item));

    [Theory]
    [InlineData("/home/me/My Film (2019).mkv", "My Film (2019)")]
    [InlineData("https://cdn.test/media/Big%20Buck%20Bunny.mp4?x=1", "Big Buck Bunny")]
    [InlineData("https://radio.test/", "radio.test")]
    public void TitlesComeFromTheName(string item, string title) => Assert.Equal(title, OpenArgs.TitleOf(item));

    // ---- single instance ----

    [Fact]
    public async Task SecondLaunchHandsItsItemsToTheRunningApp()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var sock = Path.Combine(Path.GetTempPath(), "lc-" + Guid.NewGuid().ToString("N")[..6], "lightcone.sock");
        Assert.False(AppInstance.TryForward(sock, new InstanceMessage(["/a.mkv"])));  // nobody running
        var got = new TaskCompletionSource<InstanceMessage>();
        using (var app = AppInstance.Listen(sock, m => got.TrySetResult(m)))
        {
            Assert.NotNull(app);
            Assert.Null(AppInstance.Listen(sock, _ => { }));  // one per user
            Assert.True(AppInstance.TryForward(sock, new InstanceMessage(["/a b.mkv", "https://x.test/ü.mp3"], Enqueue: true)));
            var msg = await got.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(["/a b.mkv", "https://x.test/ü.mp3"], msg.Items);
            Assert.True(msg.Enqueue);
        }
        Assert.False(File.Exists(sock));
        Assert.False(AppInstance.TryForward(sock, new InstanceMessage(["/a.mkv"])));
    }

    [Fact]
    public void StaleSocketFromACrashIsReplaced()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var dir = Path.Combine(_root, "run");
        Directory.CreateDirectory(dir);
        var sock = Path.Combine(dir, "lightcone.sock");
        File.WriteAllText(sock, "");  // left behind, nobody listening
        Assert.False(AppInstance.TryForward(sock, new InstanceMessage(["/a.mkv"])));
        using var app = AppInstance.Listen(sock, _ => { });
        Assert.NotNull(app);
    }

    // ---- packaged installs ----

    [Theory]
    [InlineData(null, false, false, false)]
    [InlineData("1", false, false, true)]
    [InlineData("true", false, false, true)]
    [InlineData("0", false, false, false)]
    [InlineData(null, true, false, true)]
    [InlineData("1", true, true, false)]   // never on Windows
    public void DetectsPackagedInstalls(string? env, bool marker, bool windows, bool expected) =>
        Assert.Equal(expected, Packaging.Detect(n => n == Packaging.EnvVar ? env : null, f => marker && f == Packaging.MarkerFile, windows));

    [Fact]
    public async Task PackagedInstallNeverUpdatesRollsBackOrAsksGitHub()
    {
        // A writable install folder that would otherwise self-update, plus a rollback copy.
        var install = Path.Combine(_root, "Lightcone");
        Directory.CreateDirectory(install);
        File.WriteAllText(Path.Combine(install, "Lightcone.x86_64"), "");
        File.WriteAllText(Path.Combine(install, "lightcone"), "");
        Directory.CreateDirectory(install + ".previous");
        File.WriteAllText(Path.Combine(install + ".previous", "Lightcone.x86_64"), "");
        var handler = new CountingHandler();
        var normal = new AppUpdater(new HttpClient(handler), install, new Version(0, 1, 0), UpdatePackage.Linux, packaged: false);
        Assert.True(normal.CanSelfUpdate);
        Assert.True(normal.CanRollback);

        var packaged = new AppUpdater(new HttpClient(handler), install, new Version(0, 1, 0), UpdatePackage.Linux, packaged: true) { TestChannel = true };
        Assert.True(packaged.Packaged);
        Assert.False(packaged.CanSelfUpdate);
        Assert.False(packaged.CanRollback);
        Assert.Null(await packaged.CheckAsync());
        Assert.Equal(0, handler.Calls);
        await Assert.ThrowsAsync<InvalidOperationException>(() => packaged.InstallAsync(new AppRelease(new Version(9, 0, 0), "v9.0.0", "https://x/t.tar.gz", "https://x/S", 1, "")));
        Assert.Throws<InvalidOperationException>(() => packaged.Rollback());
        Assert.Equal(["Lightcone.x86_64", "lightcone"], Directory.GetFiles(install).Select(Path.GetFileName).Order().Reverse());
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        }
    }

    // ---- steam-add ----

    private static void WriteShortcuts(string config, params (string Name, string Exe)[] entries)
    {
        var b = new List<byte>();
        void Str(string s) { b.AddRange(Encoding.UTF8.GetBytes(s)); b.Add(0); }
        b.Add(0); Str("shortcuts");
        for (var i = 0; i < entries.Length; i++)
        {
            b.Add(0); Str(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            b.Add(1); Str("AppName"); Str(entries[i].Name);
            b.Add(1); Str("Exe"); Str($"\"{entries[i].Exe}\"");
            b.Add(8);
        }
        b.Add(8);
        b.Add(8);
        File.WriteAllBytes(Path.Combine(config, "shortcuts.vdf"), [.. b]);
    }

    [Fact]
    public void SteamAddTwiceKeepsOneShortcutAndDropsStaleOnes()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }
        var home = Path.Combine(_root, "home");
        var config = Path.Combine(home, ".local", "share", "Steam", "userdata", "42", "config");
        Directory.CreateDirectory(config);
        var opt = Path.Combine(_root, "opt", "lightcone");
        Directory.CreateDirectory(opt);
        File.WriteAllText(Path.Combine(opt, "Lightcone.x86_64"), "");
        File.WriteAllText(Path.Combine(opt, "lightcone"), "");
        var bin = Path.Combine(_root, "usr", "bin");
        Directory.CreateDirectory(bin);
        File.CreateSymbolicLink(Path.Combine(bin, "lightcone"), Path.Combine(opt, "lightcone"));
        WriteShortcuts(config,
            ("Other Game", "/usr/bin/other"),
            ("Lightcone", Path.Combine(home, "Applications", "Lightcone", "Lightcone.x86_64")),  // removed tarball install
            ("Lightcone", Path.Combine(opt, "Lightcone.x86_64")));                             // same install, other path

        var launcher = Path.Combine(bin, "lightcone");
        Assert.Equal(1, SteamSetup.Add(home, opt, launcher));
        Assert.Equal(1, SteamSetup.Add(home, opt, launcher));  // safe to run again

        var file = SteamShortcuts.Load(config);
        var names = file.Entries.Select(e => (e.Str("AppName"), e.Str("Exe"))).ToList();
        Assert.Equal([("Other Game", "\"/usr/bin/other\""), ("Lightcone", $"\"{launcher}\"")], names);
        Assert.True(SteamSetup.IsAdded(home, opt) || file.Find(SteamSetup.Shortcut(opt, launcher).AppId) != null);
    }

    // ---- hwdec ----

    [Theory]
    [InlineData("NVIDIA Corporation", "NVIDIA GeForce RTX 4070 SUPER/PCIe/SSE2", true, GpuVendor.Nvidia)]
    [InlineData("AMD", "AMD Custom GPU 0405 (radeonsi, vangogh, LLVM 17.0.6, DRM 3.57)", false, GpuVendor.Amd)]
    [InlineData("Intel", "Mesa Intel(R) UHD Graphics 630 (CFL GT2)", false, GpuVendor.Intel)]
    [InlineData("Intel", "Mesa Intel(R) Iris(R) Xe Graphics", true, GpuVendor.Intel)]          // hybrid laptop on the iGPU
    [InlineData("Mesa", "zink Vulkan 1.3(NVIDIA GeForce RTX 3060 (NVK GA106))", false, GpuVendor.Other)]  // NVK: no NVDEC
    [InlineData("nouveau", "NV176", false, GpuVendor.Other)]
    [InlineData("Mesa", "llvmpipe (LLVM 17.0.6, 256 bits)", true, GpuVendor.Nvidia)]
    [InlineData("", "", false, GpuVendor.Unknown)]
    public void DetectsTheDrawingGpu(string vendor, string renderer, bool nvidiaDriver, GpuVendor expected) =>
        Assert.Equal(expected, HwdecPolicy.DetectVendor(vendor, renderer, nvidiaDriver));

    [Theory]
    [InlineData(GpuVendor.Nvidia, false, "nvdec,vulkan-copy,vaapi-copy,auto-copy-safe")]
    [InlineData(GpuVendor.Nvidia, true, "nvdec,vulkan-copy,vaapi,auto-copy-safe")]
    [InlineData(GpuVendor.Amd, true, "vaapi,auto-copy-safe")]
    [InlineData(GpuVendor.Amd, false, "vaapi-copy,auto-copy-safe")]
    [InlineData(GpuVendor.Intel, true, "vaapi,auto-copy-safe")]
    [InlineData(GpuVendor.Other, true, "vaapi,auto-copy-safe")]
    [InlineData(GpuVendor.Unknown, false, "vaapi-copy,auto-copy-safe")]
    public void HwdecOrderFollowsTheGpuVendor(GpuVendor vendor, bool egl, string expected) =>
        Assert.Equal(expected, HwdecPolicy.Resolve("auto", "linux", egl, vendor));

    [Fact]
    public void VendorOnlyMattersOnLinuxAndForAuto()
    {
        Assert.Equal("auto-copy-safe", HwdecPolicy.Resolve("auto", "windows", false, GpuVendor.Nvidia));
        Assert.Equal("videotoolbox,auto-copy-safe", HwdecPolicy.Resolve(null, "macos", false, GpuVendor.Nvidia));
        Assert.Equal("nvdec-copy,auto-copy-safe", HwdecPolicy.Resolve("copy", "linux", true, GpuVendor.Nvidia));
        Assert.Equal("no", HwdecPolicy.Resolve("off", "linux", true, GpuVendor.Nvidia));
    }

    [Fact]
    public void NamesTheLibraryLacksAreDroppedAndSoftwareIsTheFloor()
    {
        var bundledBefore = new HashSet<string> { "vaapi", "vaapi-copy", "auto-copy-safe" };  // no NVDEC, no Vulkan
        var order = HwdecPolicy.Order("auto", "linux", false, GpuVendor.Nvidia);
        Assert.Equal(["vaapi-copy", "auto-copy-safe"], HwdecPolicy.Supported(order, bundledBefore.Contains));
        Assert.Equal(["no"], HwdecPolicy.Supported(order, _ => false));
    }

    [Theory]
    [InlineData("vaapi", "zero-copy")]
    [InlineData("nvdec", "GPU copy, no CPU")]
    [InlineData("nvdec-copy", "CPU copy")]
    [InlineData("vaapi-copy", "CPU copy")]
    [InlineData("vulkan-copy", "CPU copy")]
    [InlineData("no", "software decode")]
    public void ReportsHowFramesTravel(string hwdec, string path) => Assert.Equal(path, HwdecPolicy.FramePath(hwdec));
}
