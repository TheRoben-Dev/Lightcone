using System.Text.Json;
using System.Text.Json.Serialization;
using Lightcone.Core;
using Lightcone.Host.Library;
using Lightcone.Host.Updates;

namespace Lightcone.Host;

/// <summary>Lightcone's own app settings (settings.json).</summary>
public sealed record AppSettings
{
    /// <summary>UI theme id (see the app's theme list); unknown ids fall back to the default.</summary>
    public string Theme { get; init; } = "lightcone";

    /// <summary>Accent colour per theme id (a swatch id from the app's list); missing = the theme's own.</summary>
    public Dictionary<string, string> Accents { get; init; } = new();

    /// <summary>UI mode: "auto" (Controller in Game Mode / Big Picture, Desktop elsewhere), "controller" or "desktop".</summary>
    public string Layout { get; init; } = "auto";

    /// <summary>Desktop mode: Home's "use the site" card was dismissed.</summary>
    public bool SiteTipDismissed { get; init; }

    /// <summary>Desktop mode library view: "grid" or "list".</summary>
    public string DesktopView { get; init; } = "grid";

    /// <summary>Desktop mode: interface size in percent of the OS display scale; 0 = follow the OS (Automatic).</summary>
    public int UiScale { get; init; }

    /// <summary>Desktop mode: hide the mouse cursor after a few idle seconds while a video plays full screen.
    /// Off by default: Desktop mode never hides the cursor unless asked to.</summary>
    public bool HideCursorFullscreen { get; init; }

    /// <summary>Desktop mode: the sidebar shows icons only.</summary>
    public bool SidebarCollapsed { get; init; }

    /// <summary>Desktop mode: poster size in the grid, in percent (80 to 160).</summary>
    public int PosterSize { get; init; } = 100;

    /// <summary>Desktop mode: the window's last position and size (in screen pixels), maximized flag and screen.</summary>
    public DesktopWindowState? DesktopWindow { get; init; }

    /// <summary>Turns off UI animations.</summary>
    public bool ReduceMotion { get; init; }

    /// <summary>CRT scanlines over the UI in any theme.</summary>
    public bool Crt { get; init; }

    /// <summary>CRT effect strength when <see cref="Crt"/> is on: 1 subtle, 2 medium, 3 strong.</summary>
    public int CrtLevel { get; init; } = 2;

    /// <summary>The theme's slow animated background behind the menus.</summary>
    public bool AnimatedBackground { get; init; } = true;

    /// <summary>Menu sounds, 0 (off) to 100. Mapped to -36..-12 dB (Feedback.LevelDb), so even Full sits
    /// well under a movie's dialogue.</summary>
    public int SoundVolume { get; init; } = 50;

    /// <summary>Media volume: gain for movies, shows and music in dB (0 = as mixed, above 0 has a limiter).</summary>
    public int MediaGainDb { get; init; }

    /// <summary>Speaker layout mpv mixes to: "auto", "stereo", "5.1" or "7.1".</summary>
    public string Speakers { get; init; } = "auto";

    /// <summary>A light rumble on the pad for menu moves, presses and errors.</summary>
    public bool Haptics { get; init; } = true;

    /// <summary>The film-reel-into-projector animation (with its sounds) while a movie or episode loads.</summary>
    public bool ProjectorIntro { get; init; } = true;

    /// <summary>A behind-the-scenes fact on movie and show pages, looked up on Wikipedia (sends the title).</summary>
    public bool Trivia { get; init; } = true;

    /// <summary>Music in Lightcone (its tab, Home rows and search). Movies and TV are the main thing; this can go.</summary>
    public bool MusicTab { get; init; } = true;

    /// <summary>Automatic collections (by genre and decade) in Movies and Shows.</summary>
    public bool AutoCollections { get; init; } = true;

    /// <summary>Show the built-in sample library (until a real source is added, and for trying the app out).</summary>
    public bool DemoLibrary { get; init; } = true;

    /// <summary>Hardware decoding: "auto", "copy" or "off" (see Lightcone.Playback.HwdecPolicy).</summary>
    public string Hwdec { get; init; } = "auto";

    /// <summary>Preferred audio languages, in order (ISO 639 codes).</summary>
    public List<string> AudioLanguages { get; init; } = ["en"];

    /// <summary>Preferred subtitle languages, in order; empty = subtitles off unless forced.</summary>
    public List<string> SubtitleLanguages { get; init; } = ["en"];

    /// <summary>Subtitle size relative to the default, in percent.</summary>
    public int SubtitleScale { get; init; } = 100;

    /// <summary>Seconds a back press (left trigger, Left, J) jumps. Held presses go faster.</summary>
    public int SeekBack { get; init; } = 10;

    /// <summary>Seconds a forward press (right trigger, Right, L) jumps. Held presses go faster.</summary>
    public int SeekForward { get; init; } = 30;

    /// <summary>Jump past marked intros without a press.</summary>
    public bool AutoSkipIntro { get; init; }

    /// <summary>What anime is called on the site: "english" (as in the library), "romaji" or "japanese".</summary>
    public string AnimeTitles { get; init; } = "english";

    /// <summary>How anime plays on the site when a title has no choice of its own: "sub", "dub", or empty for the usual languages.</summary>
    public string AnimeAudio { get; init; } = "";

    /// <summary>Seconds the Up next card counts down before the next episode plays; 0 = no autoplay.</summary>
    public int UpNextSeconds { get; init; } = 10;

    /// <summary>Ask "Still watching?" after this many episodes play by themselves in a row; 0 = never.</summary>
    public int StillWatchingAfter { get; init; } = 3;

    /// <summary>Night mode: evens out loud action against quiet dialogue (a compressor on the sound).</summary>
    public bool NightMode { get; init; }

    /// <summary>Clear voices: dialogue lifted above music and effects.</summary>
    public bool ClearVoices { get; init; }

    /// <summary>Hide unwatched episodes' thumbnails and summaries.</summary>
    public bool HideSpoilers { get; init; }

    /// <summary>Resume a few seconds early (more after a long break) to catch the last line again.</summary>
    public bool SmartResume { get; init; } = true;

    /// <summary>Home row sections in the order picked in Settings → Home (see MediaLibrary.HomeSections).</summary>
    public List<string> HomeOrder { get; init; } = [];

    /// <summary>Home row sections turned off.</summary>
    public List<string> HomeHidden { get; init; } = [];

    /// <summary>Streaming quality at home (the server on this network): "original" plays the file as is, else a QualityPolicy id.</summary>
    public string Quality { get; init; } = "original";

    /// <summary>Streaming quality away from home (a remote or relayed server).</summary>
    public string QualityAway { get; init; } = "8000";

    /// <summary>Subtitle text colour: white, yellow, cyan.</summary>
    public string SubtitleColor { get; init; } = "white";

    /// <summary>Subtitle look: "outline" (text with a dark edge) or "box" (on a dark background).</summary>
    public string SubtitleStyle { get; init; } = "outline";

    /// <summary>How high subtitles sit: 100 = the bottom edge, smaller = higher.</summary>
    public int SubtitlePosition { get; init; } = 100;

    public bool SubtitleBold { get; init; }

    /// <summary>Phone remote: a small web page on this network (with a PIN) that controls Lightcone.</summary>
    public bool RemoteEnabled { get; init; }

    /// <summary>The phone remote's PIN (made when it's first turned on).</summary>
    public string? RemotePin { get; init; }

    /// <summary>Downloads: "original" (the file as is) or a QualityPolicy id to convert to.</summary>
    public string DownloadQuality { get; init; } = "original";

    /// <summary>Where downloads go; null = Lightcone's data folder.</summary>
    public string? DownloadFolder { get; init; }

    /// <summary>Ambient mode (artwork slideshow and clock) after this many idle minutes on the menus; 0 = never.</summary>
    public int AmbientMinutes { get; init; } = 5;

    /// <summary>Button glyphs: "auto" (detect the controller, through Steam Input too), "xbox", "playstation", "nintendo", "deck".</summary>
    public string GlyphStyle { get; init; } = "auto";

    /// <summary>The native app's interface language: "auto" (the system's), "en" or "sv". The site is in English only and ignores it.</summary>
    public string Language { get; init; } = "auto";

    /// <summary>Recap the last episode before playing a show after this many days away; -1 = never, 0 = every time.</summary>
    public int RecapAfterDays { get; init; } = 7;

    /// <summary>Update channel: "stable" (releases) or "test" (test builds too); null = test for a test build, else stable.</summary>
    public string? UpdateChannel { get; init; }

    /// <summary>Check GitHub Releases for a new Lightcone version at startup.</summary>
    public bool CheckForUpdates { get; init; } = true;

    /// <summary>Last app version whose "What's new" was shown; null on a fresh install.</summary>
    public string? LastSeenVersion { get; init; }

    // ---- Cinema (0.12) ----

    /// <summary>Trailers of unwatched films before a movie starts from the beginning (0 = no pre-show).</summary>
    public int PreShowTrailers { get; init; }

    /// <summary>A "Feature presentation" card between the pre-show and the film.</summary>
    public bool FeatureCard { get; init; } = true;

    /// <summary>The film fades in from black and menu sounds glide down as a movie starts.</summary>
    public bool LightsDown { get; init; } = true;

    /// <summary>How long Lights down takes (screen, sounds and room lights), seconds.</summary>
    public int LightsDownSeconds { get; init; } = 4;

    /// <summary>Linked room lights dim with Lights down (systems are linked in lights.json).</summary>
    public bool RoomLights { get; init; } = true;

    /// <summary>How far room lights dim, percent of full (0 = off).</summary>
    public int RoomDimLevel { get; init; } = 10;

    /// <summary>Room lights also dim for episodes, not only movies.</summary>
    public bool RoomLightsEpisodes { get; init; }

    /// <summary>Room lights come back up over the end credits.</summary>
    public bool CreditsLightsUp { get; init; } = true;

    /// <summary>"Stay seated" when the credits markers show a scene after the credits.</summary>
    public bool PostCreditsHint { get; init; } = true;

    /// <summary>A ticket stub for every finished movie (the Ticket box).</summary>
    public bool TicketStubs { get; init; } = true;

    /// <summary>Rate a movie 1–5 stars when it ends (synced to Plex / Jellyfin, printed on the stub).</summary>
    public bool ReviewCard { get; init; } = true;

    /// <summary>Usher's pick on Home: one film that ends before <see cref="UsherEndBy"/>.</summary>
    public bool UsherPick { get; init; } = true;

    /// <summary>When an evening is usually over, "HH:mm" on the viewer's clock: Usher's default from 17:00.</summary>
    public string UsherEndBy { get; init; } = "23:00";

    /// <summary>Festival nights: themed programmes on Home.</summary>
    public bool Festivals { get; init; } = true;

    /// <summary>A soft projector hum in the menus and on pause (never during playback).</summary>
    public bool ProjectorHum { get; init; }

    /// <summary>Film grain over video: "off", "subtle" or "film".</summary>
    public string FilmGrain { get; init; } = "off";

    /// <summary>What fills the bars around scope films: "black", "curtain" or "vignette".</summary>
    public string ScopeMatte { get; init; } = "black";

    // ---- Linux desktop (0.12.2) ----

    /// <summary>Folders on this device in the library (from the system's defaults.json on first run).</summary>
    public List<LocalFolder> LocalFolders { get; init; } = [];
}

/// <summary>
/// Composition root shared by the Godot UI and the headless CLI (`lightcone`). Everything that
/// isn't drawing lives behind this so it can be unit tested without Godot.
/// </summary>
public sealed class AppHost
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public AppPaths Paths { get; }
    public AppSettings Settings { get; private set; }
    public AppUpdater Updater { get; }
    public MediaLibrary Library { get; }

    /// <summary>Offline downloads (downloads.json; files in Settings.DownloadFolder or the data folder).</summary>
    public Downloads Downloads { get; }

    /// <summary>"Did you know?" facts for detail pages (Wikipedia, cached in trivia.json).</summary>
    public Trivia Trivia { get; }

    /// <summary>The Plex account and its servers (sources in <see cref="Library"/>).</summary>
    public Plex.PlexService Plex { get; }

    /// <summary>Jellyfin servers (sources in <see cref="Library"/>).</summary>
    public Jellyfin.JellyfinService Jellyfin { get; }

    /// <summary>This device's Lightcone Server (pairing and who is watching; its library is a Jellyfin source).</summary>
    public Server.LightconeServerLink LightconeServer { get; }

    /// <summary>Raised after settings are saved (the app re-applies what changed).</summary>
    public event Action<AppSettings>? SettingsChanged;

    /// <summary>Linked smart-home lights for Lights down.</summary>
    public Lightcone.Host.Lights.RoomLights Lights { get; }

    /// <summary>Ticket stubs of finished movies, with their star ratings.</summary>
    public Cinema.TicketBox Tickets { get; }

    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <param name="systemDefaults">Reads the system's defaults.json (tests pass their own; null = <see cref="SystemDefaults.FilePath"/>).</param>
    public AppHost(AppPaths? paths = null, HttpClient? http = null, Func<string, string?>? systemDefaults = null)
    {
        Paths = paths ?? new AppPaths();
        Directory.CreateDirectory(Paths.Config);
        Directory.CreateDirectory(Paths.Data);
        Settings = LoadJson<AppSettings>(Paths.SettingsFile) ?? FirstSettings(systemDefaults);
        Updater = new AppUpdater(http);
        if (Settings.UpdateChannel is { } channel)
        {
            Updater.TestChannel = channel == "test";
        }
        Library = new MediaLibrary(new ProgressStore(Paths.ProgressFile), new UserLists(Path.Combine(Paths.Data, "lists.json")), new WatchHistory(Path.Combine(Paths.Data, "history.json")))
        {
            Music = Settings.MusicTab,
            AutoCollections = Settings.AutoCollections,
            Festivals = Settings.Festivals,
        };
        ApplyDemo(Settings.DemoLibrary);
        ApplyFolders(Settings.LocalFolders);
        Plex = new Plex.PlexService(Library, Paths.Config, Paths.Data, http);
        Jellyfin = new Jellyfin.JellyfinService(Library, Paths.Config, Paths.Data, http);
        LightconeServer = new Server.LightconeServerLink(Paths.Config, Jellyfin, http);
        Downloads = new Downloads(Path.Combine(Paths.Data, "downloads.json"), () => Settings.DownloadFolder ?? Path.Combine(Paths.Data, "downloads"));
        Trivia = new Trivia(Path.Combine(Paths.Data, "trivia-v2.json"));  // v2: stricter sentence picking
        Lights = new Lightcone.Host.Lights.RoomLights(Path.Combine(Paths.Config, "lights.json"), http ?? SharedHttp);
        Tickets = new Cinema.TicketBox(Path.Combine(Paths.Data, "tickets.json"));
        Tickets.Changed += Library.Touch;  // the Tickets row on Home
        Library.TicketFilms = () => Settings.TicketStubs
            ? Tickets.All.Select(t => Library.Find(t.ItemId)).OfType<MediaItem>().DistinctBy(i => i.Id)
            : [];
    }

    /// <summary>Adds or removes the sample library.</summary>
    public void ApplyDemo(bool on)
    {
        if (on)
        {
            Library.Add(new DemoSource());
        }
        else
        {
            Library.Remove(DemoSource.SourceId);
        }
    }

    /// <summary>
    /// Settings for a user who has none yet: the defaults, plus the system's defaults.json when there
    /// is one. Saved straight away in that case, so the system file is never read again.
    /// </summary>
    private AppSettings FirstSettings(Func<string, string?>? systemDefaults)
    {
        if (File.Exists(Paths.SettingsFile))
        {
            return new AppSettings();  // there, but unreadable: not a first run
        }
        var settings = SystemDefaults.Apply(new AppSettings(), Paths.Home, out var found, systemDefaults);
        if (found)
        {
            try
            {
                SaveJson(Paths.SettingsFile, settings);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn($"settings: couldn't save first-run settings ({e.Message})");
            }
        }
        return settings;
    }

    private readonly List<LocalFolderSource> _folders = [];

    /// <summary>The local folders in the library (one source each).</summary>
    public IReadOnlyList<LocalFolderSource> Folders => _folders;

    /// <summary>Where each folder's index of files is kept.</summary>
    public string FolderIndexDir => Path.Combine(Paths.Data, "folders");

    /// <summary>Makes the library's folder sources match <paramref name="folders"/> (indexes load at once; scans are up to the caller).</summary>
    public void ApplyFolders(IReadOnlyList<LocalFolder> folders)
    {
        foreach (var gone in _folders.Where(s => folders.All(f => f != s.Folder)).ToList())
        {
            Library.Remove(gone.Id);
            gone.Dispose();
            _folders.Remove(gone);
        }
        foreach (var f in folders.Where(f => _folders.All(s => s.Folder != f)))
        {
            var source = new LocalFolderSource(f, FolderIndexDir);
            _folders.Add(source);
            Library.Add(source);
            if (_watchFolders)
            {
                source.Watch();
                _ = source.RefreshAsync();
            }
        }
    }

    private bool _watchFolders;

    /// <summary>
    /// The app (not the CLI): every folder is scanned now and watched from then on, and so is each
    /// folder added or changed later on the Sources page.
    /// </summary>
    public void WatchFolders()
    {
        _watchFolders = true;
        foreach (var folder in _folders)
        {
            folder.Watch();
            _ = folder.RefreshAsync();
        }
    }

    /// <summary>Adds a folder to the library, or replaces <paramref name="replacing"/> (same folder, new name, kind or path).</summary>
    public void SaveFolder(LocalFolder folder, LocalFolder? replacing = null)
    {
        var list = Settings.LocalFolders.ToList();
        var at = replacing == null ? -1 : list.IndexOf(replacing);
        list.RemoveAll(f => f == replacing || SamePath(f.Path, folder.Path));
        list.Insert(at < 0 ? list.Count : Math.Min(at, list.Count), folder);
        SaveSettings(Settings with { LocalFolders = list });
    }

    /// <summary>Takes a folder out of the library (its files stay where they are).</summary>
    public void RemoveFolder(LocalFolder folder) =>
        SaveSettings(Settings with { LocalFolders = Settings.LocalFolders.Where(f => f != folder).ToList() });

    /// <summary>The folder already in the library at <paramref name="path"/>, if there is one.</summary>
    public LocalFolder? FolderAt(string path) => Settings.LocalFolders.FirstOrDefault(f => SamePath(f.Path, path));

    private static bool SamePath(string a, string b) =>
        string.Equals(a.TrimEnd('/', '\\'), b.TrimEnd('/', '\\'), OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    /// <summary>The app's pid file (one running instance).</summary>
    public string PidFile => Path.Combine(Paths.Runtime, "lightcone-app.pid");

    public void SaveSettings(AppSettings settings)
    {
        Settings = settings;
        SaveJson(Paths.SettingsFile, settings);
        Library.Music = settings.MusicTab;
        Library.AutoCollections = settings.AutoCollections;
        Library.Festivals = settings.Festivals;
        ApplyFolders(settings.LocalFolders);
        SettingsChanged?.Invoke(settings);
    }

    internal static T? LoadJson<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static void SaveJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>Where the Desktop mode window was when Lightcone last closed.</summary>
public sealed record DesktopWindowState(int X, int Y, int Width, int Height, bool Maximized, int Screen);
