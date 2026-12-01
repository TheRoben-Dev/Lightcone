using Godot;
using Lightcone.App.Screens;
using Lightcone.Core;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.App.Playback;

/// <summary>
/// Files and URLs opened from the command line (`lightcone movie.mkv`, a file manager's "Open
/// with", a second launch forwarded to this one). They play straight away, skipping the library,
/// as a queue in the order given; video in the player, audio in the music player. They are never
/// added to the library and never reported to Jellyfin / Plex or the watch history (source "file"):
/// only the local resume position is kept. When the queue ends or the viewer backs out, Lightcone
/// stays on Home, or quits with --quit-on-end. Started only for files that all fail, the app shows
/// the error and then exits non-zero.
/// </summary>
public partial class OpenFiles : Node
{
    public const string SourceId = "file";
    private const string QueueName = "Opened files";

    public static OpenFiles Instance { get; private set; } = null!;

    private bool _session;
    private bool _quitOnEnd;
    private bool _launchedForFiles;
    private bool _anyPlayed;
    private bool _sawPlayer;
    private int _exitCode = -1;
    private bool _selfTest;
    private double _selfTestClock;
    private readonly HashSet<string> _selfTestNeed = new();

    private static PlayerService Svc => PlayerService.Instance;

    public override void _EnterTree() => Instance = this;

    public override void _Ready()
    {
        Svc.LoadFailed += OnLoadFailed;
        Svc.FirstFrame += OnFirstFrame;
    }

    public override void _ExitTree()
    {
        Svc.LoadFailed -= OnLoadFailed;
        Svc.FirstFrame -= OnFirstFrame;
    }

    /// <summary>What this process was started with (Godot's positional arguments and the user arguments after "--").</summary>
    /// <remarks>Windows keeps its old behaviour: only the legacy <c>-- --play=&lt;url&gt;</c>.</remarks>
    public static OpenRequest FromCommandLine() => OperatingSystem.IsWindows()
        ? OpenArgs.FromApp([], OS.GetCmdlineUserArgs().Where(a => a.StartsWith("--play=", StringComparison.Ordinal)).ToArray(), LaunchDir(), File.Exists)
        : OpenArgs.FromApp(OS.GetCmdlineArgs(), OS.GetCmdlineUserArgs(), LaunchDir(), File.Exists);

    /// <summary>
    /// The folder relative paths were typed in. Godot's editor changes into the project folder
    /// (--path), so the shell's $PWD wins when the process's own folder is the app's.
    /// </summary>
    public static string LaunchDir()
    {
        var cwd = System.Environment.CurrentDirectory;
        var pwd = System.Environment.GetEnvironmentVariable("PWD");
        var exeDir = Path.GetDirectoryName(OS.GetExecutablePath()) ?? "";
        var projectDir = ProjectSettings.GlobalizePath("res://").TrimEnd('/');
        if (!string.IsNullOrEmpty(pwd) && Directory.Exists(pwd) && pwd != cwd &&
            (cwd.TrimEnd('/') == exeDir.TrimEnd('/') || cwd.TrimEnd('/') == projectDir))
        {
            return pwd;
        }
        return cwd;
    }

    /// <summary>Hands the request to a Lightcone that is already running. True when it took it (this process should exit 0).</summary>
    public static bool ForwardToRunning(OpenRequest request, AppPaths paths)
    {
        if (!AppInstance.Supported || System.Environment.GetEnvironmentVariable("LIGHTCONE_NO_FORWARD") == "1")
        {
            return false;
        }
        var ok = AppInstance.TryForward(AppInstance.SocketPath(paths), new InstanceMessage([.. request.Items], request.Enqueue));
        if (ok)
        {
            AppLog.Info($"handed {request.Items.Count} item(s) to the running Lightcone{(request.Enqueue ? " (enqueue)" : "")}");
        }
        return ok;
    }

    /// <summary>A second launch sent items (main thread): play or queue them and bring the window to the front.</summary>
    public void Handle(InstanceMessage msg)
    {
        AppLog.Info($"second launch: {msg.Items.Count} item(s){(msg.Enqueue ? ", enqueue" : "")}");
        Main.Instance.Raise();
        if (msg.Items.Count > 0)
        {
            Start(new OpenRequest(msg.Items, msg.Enqueue), launchedForFiles: false);
        }
    }

    /// <summary>Plays <paramref name="request"/>: replaces what's playing, or with Enqueue adds to the queue.</summary>
    /// <param name="launchedForFiles">This process was started for these items (an error then ends it non-zero).</param>
    public void Start(OpenRequest request, bool launchedForFiles, bool selfTest = false)
    {
        // Library items (`lightcone play <id>`, a search result, MPRIS OpenUri) play from the library,
        // with resume and server sync like a press on their tile. Files after them join the queue.
        if (request.Items.FirstOrDefault(ItemUri.Is) is { } libraryUri)
        {
            var played = PlayFromLibrary(libraryUri);
            if (!played && launchedForFiles)
            {
                _launchedForFiles = true;
                FailedAll();
            }
            var rest = request.Items.Where(i => !ItemUri.Is(i)).ToList();
            if (rest.Count == 0)
            {
                return;
            }
            request = request with { Items = rest, Enqueue = played || request.Enqueue };
        }
        var host = Main.Instance.Host!;
        _launchedForFiles = launchedForFiles;
        _selfTest = selfTest;
        if (launchedForFiles)
        {
            _quitOnEnd = request.QuitOnEnd;
        }
        var expanded = OpenArgs.Expand(request.Items);
        var missing = expanded.Where(i => !OpenArgs.IsUrl(i) && !File.Exists(i)).ToList();
        var items = expanded.Except(missing).Select(Item).ToList();
        AppLog.Info($"open: {string.Join(", ", expanded)}{(missing.Count > 0 ? $" (not found: {string.Join(", ", missing)})" : "")}");
        if (missing.Count > 0)
        {
            Main.Instance.Error(missing.Count == 1
                ? $"Can't open {Path.GetFileName(missing[0].TrimEnd('/'))}: there's no such file."
                : $"Can't open {missing.Count} items: {string.Join(", ", missing.Take(3).Select(m => Path.GetFileName(m.TrimEnd('/'))))}{(missing.Count > 3 ? "…" : "")} don't exist.");
        }
        if (items.Count == 0)
        {
            if (expanded.Count == 0 && request.Items.Count > 0)
            {
                Main.Instance.Error("Nothing to play there: no video or audio files in that folder.");
            }
            FailedAll();
            return;
        }
        if (!PlayerService.EngineAvailable(out var why))
        {
            Main.Instance.Error("Can't play: the playback engine (libmpv) isn't available. " + why);
            FailedAll();
            return;
        }
        if (selfTest)
        {
            foreach (var i in items)
            {
                _selfTestNeed.Add(i.Id);
            }
        }
        if (request.Enqueue && Svc.Active && Svc.Current is { } cur)
        {
            var queue = Svc.Programme?.ToList() ?? [cur];
            queue.AddRange(items.Where(i => queue.All(q => q.Id != i.Id)));
            Svc.SetProgramme(Svc.ProgrammeName ?? QueueName, queue);
            Main.Instance.Toast(items.Count == 1 ? $"Added to the queue: {items[0].Title}" : $"Added {items.Count} items to the queue");
            _session = true;
            return;
        }
        // Replace: back to Home underneath, so leaving the player lands there.
        PreShow.Cancel();
        Svc.Stop();
        Main.Instance.SwitchTab("Home");
        Svc.Play(items[0]);
        Svc.SetProgramme(QueueName, items);
        Main.Instance.ShowPlayer();
        _session = true;
        _sawPlayer = false;
        _anyPlayed = false;
    }

    /// <summary>Plays the library item a lightcone://play/ URI names: a show or album plays its next episode or track. False when it isn't there.</summary>
    private static bool PlayFromLibrary(string uri)
    {
        var lib = Main.Instance.Host!.Library;
        var id = ItemUri.IdOf(uri);
        AppLog.Info($"play from library: {id}");
        if (id == null || lib.Find(id) is not { } item)
        {
            Main.Instance.Error("That title isn't in your library any more. Search again to find it.");
            return false;
        }
        if (item.Playable)
        {
            MediaActions.Play(item, recap: false);
        }
        else if (item.Kind is MediaKind.Show or MediaKind.Album && lib.Children(item.Id).Any(c => c.Playable))
        {
            MediaActions.PlayContainer(item);
        }
        else
        {
            MediaActions.Open(item);  // nothing to play right away: its page
        }
        return true;
    }

    /// <summary>An opened file as a playable item: audio as a track (music player), anything else as a movie.</summary>
    public static MediaItem Item(string pathOrUrl)
    {
        var audio = OpenArgs.IsAudio(pathOrUrl);
        var folder = OpenArgs.IsUrl(pathOrUrl) ? null : Path.GetFileName(Path.GetDirectoryName(pathOrUrl));
        return new MediaItem
        {
            Id = "file:" + pathOrUrl,
            Title = OpenArgs.TitleOf(pathOrUrl),
            // A track shows "<album> · …" above its title in the music player: the folder stands in for the album.
            Subtitle = audio && !string.IsNullOrEmpty(folder) ? folder : null,
            Kind = audio ? MediaKind.Track : MediaKind.Movie,
            SourceId = SourceId,
            SourceName = "File",
            PlayUrl = pathOrUrl,
        };
    }

    private void OnFirstFrame(MediaItem item)
    {
        if (item.SourceId != SourceId)
        {
            return;
        }
        _anyPlayed = true;
        if (_selfTest && _selfTestNeed.Remove(item.Id))
        {
            AppLog.Info($"self-test: playing {item.Title} ({(Svc.HasVideo ? $"first frame, decoder {(Svc.HwdecCurrent is "" or "no" ? "software" : Svc.HwdecCurrent)}" : "audio")})");
            GD.Print($"self-test: playing {item.Title}");
            if (_selfTestNeed.Count == 0)
            {
                AppLog.Info("self-test: passed");
                GD.Print("self-test: passed");
                Quit(0);
            }
            else if (Svc.UpNextFor(item) != null)
            {
                Svc.PlayNext(auto: false);  // no need to sit through the clip
            }
        }
    }

    private void OnLoadFailed(MediaItem item, string why)
    {
        if (item.SourceId != SourceId || !_session)
        {
            return;
        }
        Main.Instance.Error($"Can't play {item.Title}: {why}.");
        if (Svc.UpNextFor(item) != null)
        {
            Svc.PlayNext(auto: false);
            return;
        }
        Svc.Stop();
        if (Main.Instance.TopOrNull is PlayerScreen)
        {
            Main.Instance.Pop();
        }
        if (!_anyPlayed)
        {
            FailedAll();
        }
    }

    /// <summary>Nothing opened could play. Started only for these items: quit non-zero once the error has gone.</summary>
    private void FailedAll()
    {
        _session = false;
        if (_launchedForFiles || _selfTest)
        {
            _exitCode = 1;
        }
    }

    private void Quit(int code)
    {
        AppLog.Info($"quit ({code}) after opened files");
        _session = false;
        _exitCode = -1;
        Svc.Stop();
        GetTree().Quit(code);
    }

    public override void _Process(double delta)
    {
        if (_selfTest)
        {
            _selfTestClock += delta;
            if (_selfTestClock > 90)
            {
                AppLog.Error("self-test: no frame within 90 s");
                GD.PrintErr("self-test: failed (timeout)");
                Quit(1);
                return;
            }
        }
        if (_exitCode >= 0)
        {
            // The error stays up for its time (or until dismissed), then the app ends.
            if (!Main.Instance.ToastActive)
            {
                Quit(_exitCode);
            }
            return;
        }
        if (!_session)
        {
            return;
        }
        var playerUp = Main.Instance.PlayerOpen;
        _sawPlayer |= playerUp;
        var ours = Svc.Current is { SourceId: SourceId } || Svc.Programme?.Any(p => p.SourceId == SourceId) == true && Svc.Current != null;
        // Over when the queue stops (end, Stop, Back on video) or the viewer leaves the player page.
        if (_sawPlayer && (!ours || !playerUp))
        {
            _session = false;
            AppLog.Info($"opened files: playback over ({(ours ? "left the player" : "stopped")})");
            if (_quitOnEnd)
            {
                Quit(0);
            }
        }
    }
}
