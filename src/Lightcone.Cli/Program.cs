using Lightcone.Host;
using Lightcone.Host.Updates;
using System.Runtime.InteropServices;
using Lightcone.Playback;

// Headless entry point (`lightcone`): used by the installers (Steam shortcut) and for support
// (version, settings, whether libmpv loads on this machine).

return Cli.Run(args);

internal static class Cli
{
    private const string Usage = """
        Lightcone command line

          lightcone                         start Lightcone (or bring the running one to the front)
          lightcone [options] <item>...     play files, folders or URLs straight away, as a queue in
                                            the order given (Linux and macOS)
          lightcone search [--json] <text>  find movies, shows, episodes, music and clips in the library
                                            saved on this device (Linux; no network, doesn't start the app)
          lightcone play <id>               play a library item (an id from search) in the running
                                            Lightcone, or start one (Linux)
          lightcone version                 show the installed version
          lightcone settings                print the settings file path and contents
          lightcone probe                   check that libmpv loads, and print its version and decoders
          lightcone steam-add [--restart]   add Lightcone to Steam with its art (--restart closes and
                                            restarts Steam around it)
          lightcone --help                  this help

        Items: local paths (relative or absolute), file:// URIs, http(s):// URLs and library items
        as lightcone://play/<id> (what search --json gives as "uri"). A folder plays
        its video and audio files in natural sort order. Audio opens in the music player. Opened
        items are not added to the library or synced to Jellyfin / Plex; only the resume position
        is kept on this device. When playback ends or you back out, Lightcone stays on Home.

        Options for items:
          --enqueue         add to what's playing in the running Lightcone instead of replacing it
          --quit-on-end     quit Lightcone when this playback ends or you leave the player
          --                end of options (for a file whose name starts with "-")

        If Lightcone is already running, the items go to it and this command exits 0. The app
        binary takes the same arguments: Lightcone.x86_64 [--enqueue] [--quit-on-end] <item>...

        Environment:
          LIGHTCONE_LIBMPV=<path>   use another libmpv (e.g. /usr/lib/libmpv.so.2); falls back to the
                                    bundled one if it doesn't load or its client API is older than 2.0
          LIGHTCONE_PACKAGED=1      behave as a package-manager install: no in-app updates
        """;

    private static readonly string[] Commands = ["version", "settings", "probe", "steam-add", "search", "play", "help"];

    /// <summary>The install folder: the folder of this binary, or on macOS the .app bundle around it.</summary>
    private static string InstallDir()
    {
        var dir = AppContext.BaseDirectory.TrimEnd('/', '\\');
        if (OperatingSystem.IsMacOS() && dir.EndsWith("/Contents/MacOS", StringComparison.Ordinal))
        {
            dir = dir[..^"/Contents/MacOS".Length];
        }
        return dir;
    }

    public static int Run(string[] args)
    {
        if (args.Length > 0 && args[0] is "-h" or "--help" or "help")
        {
            Console.WriteLine(Usage);
            return 0;
        }
        // Search answers from the saved library only: no app, no single-instance socket, no network.
        if (args.Length > 0 && args[0] == "search" && OperatingSystem.IsLinux())
        {
            return Search(args[1..]);
        }
        if (args.Length > 0 && args[0] == "play" && OperatingSystem.IsLinux())
        {
            if (args.Length != 2 || args[1].Length == 0)
            {
                Console.Error.WriteLine("usage: lightcone play <id>   (ids come from `lightcone search --json`)");
                return 2;
            }
            var uri = Lightcone.Core.ItemUri.Is(args[1]) ? args[1] : Lightcone.Core.ItemUri.For(args[1]);
            return Open(["--", uri]);
        }
        if (OperatingSystem.IsWindows() && args.Length == 0)
        {
            Console.WriteLine(Usage);  // Windows: unchanged (Start menu entries start Lightcone.exe)
            return 2;
        }
        if (!OperatingSystem.IsWindows() && (args.Length == 0 || !Commands.Contains(args[0])))
        {
            return Open(args);
        }
        try
        {
            switch (args[0])
            {
                case "version":
                    Console.WriteLine(AppUpdater.DisplayVersion(AppUpdater.CurrentAppVersion(), AppUpdater.CurrentAppTestBuild()));
                    return 0;
                case "settings":
                {
                    var host = new AppHost();
                    Console.WriteLine(host.Paths.SettingsFile);
                    Console.WriteLine(File.Exists(host.Paths.SettingsFile) ? File.ReadAllText(host.Paths.SettingsFile) : "(defaults)");
                    return 0;
                }
                case "probe":
                {
                    var loaded = MpvLibrary.TryLoad(out var error);
                    if (MpvLibrary.OverrideProblem is { } why)
                    {
                        Console.Error.WriteLine("note: " + why);
                    }
                    if (!loaded)
                    {
                        Console.Error.WriteLine($"libmpv: not available ({error})");
                        return 1;
                    }
                    Console.WriteLine($"libmpv: {MpvLibrary.LoadedFrom} (client API {MpvLibrary.ApiVersion}){(MpvLibrary.FromOverride ? " via LIGHTCONE_LIBMPV" : "")}");
                    using var probe = new MpvPlayer(new Dictionary<string, string> { ["vo"] = "null", ["ao"] = "null" });
                    Console.WriteLine($"mpv:    {probe.GetString("mpv-version")}");
                    Console.WriteLine($"ffmpeg: {probe.GetString("ffmpeg-version")}");
                    Console.WriteLine($"hwdec:  {(MpvLibrary.BuiltInHwaccels() is { } hw ? string.Join(' ', hw) : "(FFmpeg is a separate library here: see the log's decoder: line when a video plays)")}");
                    var missing = Codecs.Missing(probe.GetString("decoder-list"));
                    foreach (var (group, codecs) in Codecs.Required)
                    {
                        Console.WriteLine($"{group + ":",-11}{string.Join(' ', codecs.Select(c => missing.Contains(c) ? "-" + c : c))}");
                    }
                    if (missing.Count > 0)
                    {
                        Console.Error.WriteLine($"missing decoders: {string.Join(", ", missing)}");
                        return 1;
                    }
                    return 0;
                }
                case "steam-add":
                {
                    var host = new AppHost();
                    if (Lightcone.Core.Steam.SteamShortcuts.AccountConfigDirs(host.Paths.Home).Count == 0)
                    {
                        Console.WriteLine("Steam has no user config yet, so there's nothing to add Lightcone to. Sign in to Steam once, then run `lightcone steam-add` again.");
                        return 0;
                    }
                    var restart = args.Contains("--restart") && Lightcone.Core.Steam.SteamShortcuts.SteamRunning(host.Paths.Home);
                    if (restart && !SteamSetup.CloseSteam(host.Paths.Home, TimeSpan.FromSeconds(30)))
                    {
                        Console.Error.WriteLine("error: Steam didn't close. Exit it yourself, then run this again.");
                        return 1;
                    }
                    var launcher = Launcher();
                    var n = SteamSetup.Add(host.Paths.Home, InstallDir(), launcher);
                    Console.WriteLine($"Steam shortcut: {launcher ?? Path.Combine(InstallDir(), Lightcone.Core.Platform.AppBinary)}");
                    Console.WriteLine($"Lightcone added to Steam ({n} account{(n == 1 ? "" : "s")}).");
                    if (restart)
                    {
                        SteamSetup.StartSteam();
                    }
                    return 0;
                }
                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or ArgumentException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Console.Error.WriteLine($"error: {e.Message}");
            return 1;
        }
    }

    /// <summary>
    /// `lightcone [--enqueue] [--quit-on-end] [item...]`: hands the items to the running app, or
    /// becomes the app (exec, same process, so Steam and desktops track it). No items: just start it.
    /// </summary>
    private static int Open(string[] args)
    {
        var request = Lightcone.Core.OpenArgs.Parse(args, Environment.CurrentDirectory, out var unknown, File.Exists);
        if (unknown.Count > 0)
        {
            Console.Error.WriteLine($"lightcone: unknown option {unknown[0]} (see lightcone --help)");
            return 2;
        }
        var paths = new Lightcone.Core.AppPaths();
        var socket = Lightcone.Core.AppInstance.SocketPath(paths);
        if (request.HasItems && Lightcone.Core.AppInstance.TryForward(socket, new Lightcone.Core.InstanceMessage([.. request.Items], request.Enqueue,
                Environment.GetEnvironmentVariable("XDG_ACTIVATION_TOKEN") ?? Environment.GetEnvironmentVariable("DESKTOP_STARTUP_ID"))))
        {
            Console.WriteLine($"Sent {request.Items.Count} item{(request.Items.Count == 1 ? "" : "s")} to the running Lightcone.");
            return 0;
        }
        var exe = AppExecutable();
        if (!File.Exists(exe))
        {
            Console.Error.WriteLine($"lightcone: the app isn't next to this command ({exe} is missing)");
            return 1;
        }
        var argv = new List<string> { exe };
        // The GL driver the app picked for this GPU last time, when it couldn't save it next to itself.
        if (Environment.GetEnvironmentVariable("LIGHTCONE_GL")?.ToLowerInvariant() != "es" && ReadDriver(paths) is { } driver)
        {
            argv.Add("--rendering-driver");
            argv.Add(driver);
            Environment.SetEnvironmentVariable("LIGHTCONE_GL_RELAUNCHED", "1");
        }
        // Native Wayland is the default on Linux desktops; Steam's Game Mode (gamescope) and the
        // LIGHTCONE_DISPLAY=x11 opt out stay on X11 (the app checks too, but this saves a restart).
        Func<string, string?> env = Environment.GetEnvironmentVariable;
        if (env("LIGHTCONE_DISPLAY")?.Trim().ToLowerInvariant() == "x11" || env("SteamGamepadUI") == "1"
            || env("XDG_CURRENT_DESKTOP")?.Contains("gamescope", StringComparison.OrdinalIgnoreCase) == true
            || !string.IsNullOrEmpty(env("GAMESCOPE_WAYLAND_DISPLAY")))
        {
            argv.Add("--display-driver");
            argv.Add("x11");
        }
        if (request.HasItems || request.Enqueue || request.QuitOnEnd)
        {
            argv.Add("--");
            argv.AddRange(request.Items);
            if (request.Enqueue)
            {
                argv.Add(Lightcone.Core.OpenArgs.EnqueueFlag);
            }
            if (request.QuitOnEnd)
            {
                argv.Add(Lightcone.Core.OpenArgs.QuitOnEndFlag);
            }
        }
        // Items were already offered to a running app above; the app must not offer them again.
        Environment.SetEnvironmentVariable("LIGHTCONE_NO_FORWARD", request.HasItems ? "1" : null);
        Console.Out.Flush();
        Exec(exe, argv);
        Console.Error.WriteLine($"lightcone: couldn't start {exe} (errno {Marshal.GetLastSystemError()})");
        return 1;
    }

    /// <summary>`lightcone search [--json] &lt;text&gt;`: up to 20 library items, as JSON or one per line.</summary>
    private static int Search(string[] args)
    {
        var json = args.Contains("--json");
        var text = string.Join(' ', args.Where(a => a != "--json"));
        var paths = new Lightcone.Core.AppPaths();
        IReadOnlyList<Lightcone.Host.Desktop.SearchHit> hits = [];
        if (text.Trim().Length > 0)
        {
            // The index the app keeps (fast); before Lightcone has ever run, the saved library itself.
            IEnumerable<Lightcone.Host.Desktop.SearchEntry> entries;
            if (Lightcone.Host.Desktop.SearchIndex.Read(paths.SearchIndexFile) is { } index)
            {
                entries = index;
            }
            else
            {
                var host = new AppHost(paths);
                // A folder never indexed (first run): a quick look, at most half a second.
                using (var budget = new CancellationTokenSource(TimeSpan.FromMilliseconds(500)))
                {
                    foreach (var f in host.Folders.Where(f => !f.Indexed && f.Exists))
                    {
                        f.ScanNow(budget.Token);
                    }
                }
                var lib = host.Library;
                var types = lib.Sources.ToDictionary(s => s.Id, s => s.Type);
                entries = Lightcone.Host.Desktop.DesktopSearch.Entries(lib.All.Where(i => lib.Music || !i.IsMusic), id => types.GetValueOrDefault(id), lib.Find, paths.ArtCacheDir).ToList();
            }
            hits = Lightcone.Host.Desktop.DesktopSearch.Search(entries, text);
        }
        if (json)
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(hits, SearchJson));
            return 0;
        }
        foreach (var h in hits)
        {
            Console.WriteLine($"{h.Id}\t{h.Kind}\t{h.Title}{(h.Subtitle is { } st ? "  ·  " + st : "")}{(h.Year is { } y ? $" ({y})" : "")}");
        }
        return 0;
    }

    private static readonly System.Text.Json.JsonSerializerOptions SearchJson = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static string? ReadDriver(Lightcone.Core.AppPaths paths)
    {
        try
        {
            var f = Path.Combine(paths.Config, "gl-driver");
            var d = File.Exists(f) ? File.ReadAllText(f).Trim() : null;
            return d is "opengl3" or "opengl3_es" ? d : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>The Godot app in this install: Lightcone.x86_64 next to this binary (inside the .app on macOS).</summary>
    private static string AppExecutable() =>
        OperatingSystem.IsMacOS() && InstallDir().EndsWith(".app", StringComparison.Ordinal)
            ? Path.Combine(InstallDir(), "Contents", "MacOS", "Lightcone")
            : Path.Combine(InstallDir(), Lightcone.Core.Platform.AppBinary);

    /// <summary>Replaces this process with <paramref name="path"/> (execv): only returns on failure.</summary>
    private static unsafe void Exec(string path, IReadOnlyList<string> argv)
    {
        nint libc = 0;
        foreach (var name in new[] { "libc.so.6", "libc.so", "/usr/lib/libSystem.B.dylib", "libc" })
        {
            if (NativeLibrary.TryLoad(name, out libc))
            {
                break;
            }
        }
        if (libc == 0 || !NativeLibrary.TryGetExport(libc, "execv", out var fn))
        {
            return;
        }
        var ptrs = new nint[argv.Count + 1];
        for (var i = 0; i < argv.Count; i++)
        {
            ptrs[i] = Marshal.StringToCoTaskMemUTF8(argv[i]);
        }
        var file = Marshal.StringToCoTaskMemUTF8(path);
        fixed (nint* p = ptrs)
        {
            ((delegate* unmanaged<nint, nint*, int>)fn)(file, p);
        }
    }

    /// <summary>
    /// What Steam should start: the command this was run as when that is a link to it from outside
    /// the install (a package's /usr/bin/lightcone), else null (the app binary in the install folder).
    /// </summary>
    private static string? Launcher()
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }
        try
        {
            var argv0 = File.ReadAllText("/proc/self/cmdline").Split('\0')[0];
            if (!argv0.Contains('/'))
            {
                argv0 = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries)
                    .Select(d => Path.Combine(d, argv0)).FirstOrDefault(File.Exists) ?? argv0;
            }
            argv0 = Path.GetFullPath(argv0);
            var self = Environment.ProcessPath;
            var install = InstallDir();
            if (self == null || !File.Exists(argv0) || argv0.StartsWith(install + "/", StringComparison.Ordinal))
            {
                return null;
            }
            var target = new FileInfo(argv0).ResolveLinkTarget(returnFinalTarget: true)?.FullName;
            return target == self ? argv0 : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
