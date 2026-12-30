using Lightcone.App.Playback;
using Lightcone.App.Ui;
using Godot;
using Lightcone.App.Screens;

namespace Lightcone.App;

/// <summary>
/// `Lightcone -- --smoke &lt;dir&gt;`: drives the UI with scripted input, saves a screenshot after
/// each step and quits. Used by CI (under Xvfb) to catch startup and navigation regressions,
/// and to publish screenshots of each build. Exit code 1 if any step throws.
/// </summary>
public partial class SmokeTest : Node
{
    private readonly string _outDir;
    private readonly Queue<(string Name, Action Act, double Wait, string? Expect, string? Tab)> _steps = new();
    private double _wait = 1.0;
    private int _shot;
    private int _failures;

    public SmokeTest(string outDir)
    {
        _outDir = outDir;
        Directory.CreateDirectory(outDir);
        // The animated background costs a lot under software rendering (CI); it would skew the
        // hold-to-repeat timing. It is switched on for the theme screenshots further down.
        // The run script starts the app with --demo: the sample library, played through libmpv's lavfi inputs.
        // Usher's pick (0.12) is a row of buttons above the shelves; the controller steps below are
        // about poster rows, so it's off until the v12 steps turn it on.
        Step("home", () =>
        {
            SetAnimatedBackground(false);
            Main.Instance.Host!.SaveSettings(Main.Instance.Host!.Settings with { UsherPick = false });
            if (Main.Instance.TopOrNull is HomeScreen home)
            {
                home.Rebuild();
                Callable.From(home.FocusDefault).CallDeferred();
            }
        }, wait: 2.0, tab: "Home");
        // Real joypad and keyboard events (not actions), through Pad's translation layer.
        Step("home-down", () => Tap(JoyButton.DpadDown), tab: "Home");
        Step("home-right", () => Tap(JoyButton.DpadRight), tab: "Home");
        Step("home-stick", () => { Stick(1f, 0f); Stick(0f, 0f); }, tab: "Home");
        // One controller seen as two joypads (Steam's virtual pad plus the raw device): every
        // button arrives twice, interleaved or back to back. Each press must still move once.
        Step("home-twin-pad", () =>
        {
            TwinTap(JoyButton.DpadRight, interleaved: true);
            TwinTap(JoyButton.DpadLeft, interleaved: false);
            TwinTap(JoyButton.DpadRight, interleaved: true);
        }, expect: "Afterglow", tab: "Home");
        // A controller that powers off (Bluetooth idle timeout) or is unplugged while its stick is
        // pushed: it's forgotten at once, nothing keeps repeating, and rumble aimed at it is dropped.
        Step("home-pad-power-off", () =>
        {
            Input.ParseInputEvent(new InputEventJoypadMotion { Device = 3, Axis = JoyAxis.LeftX, AxisValue = 1f });
            Input.FlushBufferedEvents();
            Input.Singleton.EmitSignal(Input.SignalName.JoyConnectionChanged, 3, false);
            Pad.Rumble(3, 0.5f, 0.5f, 0.1f);
            Feedback.Play(Cue.Confirm);
            if (Pad.LastDevice == 3)
            {
                throw new InvalidOperationException("pad 3 still the rumble target after it disconnected");
            }
        }, wait: 1.0, expect: "Afterglow", tab: "Home");
        Step("home-pad-reconnect", () =>
        {
            Input.Singleton.EmitSignal(Input.SignalName.JoyConnectionChanged, 3, true);
            Tap(JoyButton.DpadLeft);
            Tap(JoyButton.DpadRight);
        }, expect: "Afterglow", tab: "Home");
        // Another app (or Steam's overlay) has focus: controller presses must do nothing, and a
        // stick held as focus goes stops repeating. Focus coming back makes the pad work again.
        Step("home-unfocused", () =>
        {
            Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.LeftX, AxisValue = 1f });
            Input.FlushBufferedEvents();
            Main.Instance.Notification((int)NotificationApplicationFocusOut);
            Tap(JoyButton.DpadLeft);
            Tap(JoyButton.RightShoulder);
            Tap(JoyButton.A);
        }, wait: 1.0, expect: "Afterglow", tab: "Home");
        Step("home-refocused", () =>
        {
            Main.Instance.Notification((int)NotificationApplicationFocusIn);
            Tap(JoyButton.DpadLeft);
            Tap(JoyButton.DpadRight);
        }, expect: "Afterglow", tab: "Home");
        // Back up to the hero: the page scrolls all the way to the top again.
        Step("home-down-more", () => Tap(JoyButton.DpadDown, 2), wait: 0.8, tab: "Home");
        Step("home-up-top", () => Tap(JoyButton.DpadUp, 3), wait: 0.9, expect: "Play", tab: "Home");
        // Bumpers switch sections.
        Step("movies", () => Tap(JoyButton.RightShoulder), wait: 1.2, tab: "Movies");
        // Y: sort and filter on a card. Unwatched, back to everything, then sort by title.
        Step("movies-sort", () => Tap(JoyButton.Y), wait: 1.0, expect: "Sort: Title", tab: "Movies");
        Step("movies-filter-unwatched", () =>
        {
            Tap(JoyButton.DpadRight);
            Tap(JoyButton.DpadDown);
            Tap(JoyButton.A);
        }, wait: 1.0, expect: "Show: Unwatched", tab: "Movies");
        Step("movies-filter-all", () =>
        {
            Tap(JoyButton.DpadUp);
            Tap(JoyButton.A);
        }, wait: 1.0, expect: "Show: Everything", tab: "Movies");
        Step("movies-sort-pick", () =>
        {
            Tap(JoyButton.DpadLeft);
            Tap(JoyButton.A);
        }, wait: 1.0, expect: "Sort: Title", tab: "Movies");
        Step("movies-sort-title", () => Tap(JoyButton.B), wait: 1.0, expect: "A Field of Lanterns", tab: "Movies");
        Step("movie-detail", () => Tap(JoyButton.A), wait: 1.2, expect: "Play", tab: "Movies");
        // X: on the watchlist (Home gets a Watchlist row). Collections…: start one with this film.
        Step("movie-watchlist", () => Tap(JoyButton.X), wait: 1.0, expect: "Play", tab: "Movies");
        Step("movie-collections", () =>
        {
            FindFocusable(GetTree().Root, "A Field of Lanterns: collections")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.0, expect: "New collection");
        Step("collection-name", () => Tap(JoyButton.A), wait: 1.0);
        Step("collection-made", () =>
        {
            TypeText("Faves");
            Tap(JoyButton.Start);
        }, wait: 1.2, tab: "Movies");
        Step("movie-detail-again", () => FindFocusable(GetTree().Root, "A Field of Lanterns: play")?.GrabFocus(), wait: 0.6, expect: "Play", tab: "Movies");
        // A on Play: the player, full screen, playing a generated test pattern.
        Step("player", () => Tap(JoyButton.A), wait: 2.5, tab: "Movies");
        // Triggers seek (the generated sample streams can't actually jump; the OSD still shows).
        Step("player-seek-trigger", () => Trigger(JoyAxis.TriggerRight), wait: 1.2);
        Step("player-seek-back", () => Trigger(JoyAxis.TriggerLeft), wait: 1.2);
        Step("player-pause", () => Tap(JoyButton.A), wait: 1.0);
        Step("player-info", () => Tap(JoyButton.Y), wait: 1.0);
        Step("player-tracks", () => Tap(JoyButton.Start), wait: 1.0);
        // Options: speed (remembered for this movie) and the sleep timer.
        Step("player-options-speed", () =>
        {
            Tap(JoyButton.DpadDown, 2);
            Tap(JoyButton.DpadRight);
        }, wait: 1.0, expect: "Playback speed");
        Step("player-options-sleep", () =>
        {
            Tap(JoyButton.DpadDown, 3);
            Tap(JoyButton.DpadRight);
        }, wait: 1.0, expect: "Pauses playback");
        // Night mode and Clear voices: audio filters, kept in Settings.
        Step("player-options-night", () =>
        {
            Tap(JoyButton.DpadDown);
            Tap(JoyButton.DpadRight);
        }, wait: 1.0, expect: "Evens out the volume");
        Step("player-options-voices", () =>
        {
            Tap(JoyButton.DpadDown);
            Tap(JoyButton.DpadRight);
        }, wait: 1.0, expect: "Lifts dialogue");
        Step("player-options-media-volume", () =>
        {
            Tap(JoyButton.DpadDown);
            Tap(JoyButton.DpadRight);
        }, wait: 1.0, expect: "How loud everything plays");
        Step("player-tracks-back", () => Tap(JoyButton.B), wait: 1.0);
        // B stops video and goes back (position saving and Resume are covered by the unit tests:
        // the sample streams play in real time, and resume starts after 30 s).
        Step("player-back", () => Tap(JoyButton.B), wait: 1.2, expect: "Play", tab: "Movies");
        // Cast & crew below the actions; a person opens their other titles in the library.
        Step("movie-cast", () => Tap(JoyButton.DpadDown, 2), wait: 0.8, tab: "Movies");
        Step("movie-person", () => Tap(JoyButton.A), wait: 1.2, tab: "Movies");
        Step("movie-person-back", () => Tap(JoyButton.B), wait: 1.0, tab: "Movies");
        Step("movie-extras", () => Tap(JoyButton.DpadDown), wait: 0.8, expect: "Official trailer", tab: "Movies");
        Step("movie-trailer", () =>
        {
            FindFocusable(GetTree().Root, "A Field of Lanterns: trailer")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 2.0, tab: "Movies");
        Step("movie-trailer-back", () => Tap(JoyButton.B), wait: 1.2, expect: "Trailer", tab: "Movies");
        Step("movie-play-focus", () => FindFocusable(GetTree().Root, "A Field of Lanterns: play")?.GrabFocus(), wait: 0.5, expect: "Play", tab: "Movies");
        Step("detail-back", () => Tap(JoyButton.B), wait: 1.0, expect: "A Field of Lanterns", tab: "Movies");
        // X in Movies: collections (yours, the source's, automatic ones).
        Step("movies-collections", () => Tap(JoyButton.X), wait: 1.2, expect: "Faves", tab: "Movies");
        Step("collection-detail", () => Tap(JoyButton.A), wait: 1.2, expect: "Play", tab: "Movies");
        Step("collection-titles", () => Tap(JoyButton.DpadDown), wait: 0.8, expect: "A Field of Lanterns", tab: "Movies");
        Step("collection-back", () => Tap(JoyButton.B), wait: 1.0, expect: "Faves", tab: "Movies");
        Step("movies-all", () => Tap(JoyButton.X), wait: 1.2, tab: "Movies");
        Step("home-watchlist", () => Main.Instance.SwitchTab("Home"), wait: 1.2, tab: "Home");
        Step("back-to-movies", () => Main.Instance.SwitchTab("Movies"), wait: 1.0, tab: "Movies");
        Step("shows", () => Tap(JoyButton.RightShoulder), wait: 1.2, tab: "Shows");
        // Deep Field has three seasons and specials: a season strip above the episodes.
        Step("show-detail", () =>
        {
            FindFocusable(GetTree().Root, "Deep Field")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.2, expect: "Play S1 · E1", tab: "Shows");
        Step("show-seasons", () => Tap(JoyButton.DpadDown), wait: 0.8, expect: "Season 1", tab: "Shows");
        // Moving along the strip switches the season below.
        Step("show-season-2", () => Tap(JoyButton.DpadRight), wait: 0.8, expect: "Season 2", tab: "Shows");
        Step("show-episodes", () => Tap(JoyButton.DpadDown, 2), wait: 0.8, expect: "Episode 1: play", tab: "Shows");
        // RT / LT switch season from the episode list too.
        Step("show-season-trigger", () => Trigger(JoyAxis.TriggerRight), wait: 0.8, expect: "Episode 1: play", tab: "Shows");
        // Y on the season's mark button marks the whole season watched...
        Step("show-season-watched", () => { Tap(JoyButton.DpadUp); Tap(JoyButton.Y); }, wait: 1.0, expect: "Mark season unwatched", tab: "Shows");
        // ...and Y on an episode row marks just that episode (here: back to unwatched).
        Step("show-episode-unwatched", () => { Tap(JoyButton.DpadDown); Tap(JoyButton.Y); }, wait: 1.0, expect: "Episode 1: play", tab: "Shows");
        Step("show-episode-check", () =>
        {
            var lib = Main.Instance.Host!.Library;
            var id = GetViewport().GuiGetFocusOwner()?.GetMeta("lightcone_episode", "").AsString() ?? "";
            if (lib.Find(id) is not { } ep || lib.IsWatched(ep))
            {
                throw new InvalidOperationException($"episode {id} should be unwatched after Y");
            }
            var others = lib.Children(ep.ParentId ?? "").Where(e => e.Season == ep.Season && e.Id != ep.Id && e.Playable);
            if (others.Any(e => !lib.IsWatched(e)))
            {
                throw new InvalidOperationException("Y on one episode changed the others");
            }
        }, wait: 0.5, expect: "Episode 1: play", tab: "Shows");
        // "Previously": the recap card before an episode after a break.
        Step("show-recap", () =>
        {
            var lib = Main.Instance.Host!.Library;
            var show = lib.Section(Lightcone.Host.Library.MediaKind.Show).First(s => s.Title == "Deep Field");
            var eps = lib.Children(show.Id).Where(e => e.Season == 1).ToList();
            lib.SetWatched(eps[0], true);
            Main.Instance.Push(new RecapPage(eps[1], eps[0]));
        }, wait: 1.2, expect: "Play S1 · E2", tab: "Shows");
        Step("show-recap-back", () => Tap(JoyButton.B), wait: 1.0, tab: "Shows");
        // Up next: the card counts down (A plays now), and after a run with no press asks "Still watching?" (B stops).
        Step("episode-play", () =>
        {
            FindFocusable(GetTree().Root, "Episode 2: play")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 2.5, tab: "Shows");
        Step("player-up-next", () => (Main.Instance.Top as PlayerScreen)?.ForceUpNext(false), wait: 1.6, tab: "Shows");
        Step("player-up-next-play", () => Tap(JoyButton.A), wait: 2.0, tab: "Shows");
        Step("player-still-watching", () => (Main.Instance.Top as PlayerScreen)?.ForceUpNext(true), wait: 1.2, tab: "Shows");
        Step("player-still-stop", () => Tap(JoyButton.B), wait: 1.5, tab: "Shows");
        Step("show-back", () => Tap(JoyButton.B), wait: 1.0, tab: "Shows");
        // Spoiler-free: no thumbnails or summaries for episodes not watched yet.
        Step("show-spoilers", () =>
        {
            var host = Main.Instance.Host!;
            host.SaveSettings(host.Settings with { HideSpoilers = true });
            FindFocusable(GetTree().Root, "Deep Field")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.5, tab: "Shows");
        Step("show-spoilers-episodes", () => Tap(JoyButton.DpadDown, 3), wait: 1.0, tab: "Shows");
        Step("show-cast", () => Tap(JoyButton.DpadDown, 14), wait: 1.0, tab: "Shows");
        Step("show-spoilers-back", () =>
        {
            Tap(JoyButton.B);
            var host = Main.Instance.Host!;
            host.SaveSettings(host.Settings with { HideSpoilers = false });
        }, wait: 1.0, tab: "Shows");
        // Chapters (a generated file with chapters, when the script could make one): down / up step, the options list them.
        if (System.Environment.GetEnvironmentVariable("SMOKE_CHAPTERS") is { Length: > 0 } chapters && File.Exists(chapters))
        {
            Step("chapters-play", () =>
            {
                PlayerService.Instance.Play(new Lightcone.Host.Library.MediaItem
                {
                    Id = "file:" + chapters, Title = "Chapters", Kind = Lightcone.Host.Library.MediaKind.Movie, SourceId = "file", SourceName = "File", PlayUrl = chapters,
                });
                Main.Instance.ShowPlayer();
            }, wait: 2.5);
            Step("chapters-next", () => Tap(JoyButton.DpadDown), wait: 1.5);
            Step("chapters-options", () => Tap(JoyButton.Start), wait: 1.0);
            Step("chapters-list", () => Tap(JoyButton.DpadDown, 8), wait: 1.0, expect: "Chapter: ");  // past Media volume (0.11.2)
            Step("chapters-pick", () =>
            {
                Tap(JoyButton.DpadDown, 2);
                Tap(JoyButton.A);
            }, wait: 1.5);
            Step("chapters-stop", () => Tap(JoyButton.B), wait: 1.2, tab: "Shows");
        }
        // Music keeps playing in the background with a now-playing chip in the header.
        Step("music", () => Tap(JoyButton.RightShoulder), wait: 1.2, tab: "Music");
        Step("album", () => Tap(JoyButton.A), wait: 1.2, tab: "Music");
        Step("album-play", () => Tap(JoyButton.A), wait: 2.0, tab: "Music");
        Step("album-player-back", () => Tap(JoyButton.B), wait: 1.2, tab: "Music");
        Step("album-back", () => Tap(JoyButton.B), wait: 1.0, tab: "Music");
        Step("home-continue", () => Tap(JoyButton.LeftShoulder, 3), wait: 1.5, tab: "Home");
        // Y on Home: Surprise me (Y again: another pick). X: your stats.
        Step("home-surprise", () => Tap(JoyButton.Y), wait: 1.2, tab: "Home");
        Step("home-surprise-again", () => Tap(JoyButton.Y), wait: 1.0, tab: "Home");
        Step("home-surprise-back", () => Tap(JoyButton.B), wait: 1.0, tab: "Home");
        Step("home-stats", () => Tap(JoyButton.X), wait: 1.5, tab: "Home");
        Step("home-stats-back", () => Tap(JoyButton.B), wait: 1.0, tab: "Home");
        // Search: the View button (or /) opens it; typing filters across the library.
        // The built-in keyboard: A types the focused key, X deletes, Y adds a space; a real keyboard types too.
        Step("search", () => Tap(JoyButton.Back), wait: 1.0);
        Step("search-osk", () =>
        {
            Tap(JoyButton.A);  // "q"
            Tap(JoyButton.Y);  // space
            Tap(JoyButton.X, 2);  // delete both
        }, wait: 0.6);
        Step("search-type", () => TypeText("orbit"), wait: 1.2);
        Step("search-results", () =>
        {
            Tap(JoyButton.DpadLeft);  // wraps to the row's last key
            Tap(JoyButton.DpadRight);  // and on to the results
        }, wait: 0.8, expect: "Glass Orbit");
        Step("search-back", () => Tap(JoyButton.B), wait: 1.0, tab: "Home");
        Step("sources", () => Tap(JoyButton.LeftShoulder, 2), wait: 1.2, tab: "Sources");
        // Plex sign-in (no network in the smoke test: the page shows a stand-in code).
        Step("plex-sign-in", () =>
        {
            PlexSignInPage.Offline = true;
            FindFocusable(GetTree().Root, "Plex. Sign in")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.2, expect: "Open plex.tv/link", tab: "Sources");
        Step("plex-sign-in-back", () => Tap(JoyButton.B), wait: 1.0, tab: "Sources");
        // Jellyfin: servers on this network (none in the smoke test) or an address, then Quick Connect.
        Step("jellyfin-add", () =>
        {
            JellyfinAddPage.Offline = true;
            FindFocusable(GetTree().Root, "Jellyfin. Find a server")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.2, expect: "Enter the server's address", tab: "Sources");
        Step("jellyfin-sign-in", () =>
        {
            JellyfinSignInPage.Offline = true;
            Main.Instance.Push(new JellyfinSignInPage(new Lightcone.Host.Jellyfin.JellyfinServerInfo("http://192.168.1.30:8096", "demo", "Basement", "10.10.3")));
        }, wait: 1.2, expect: "Sign in with user name and password", tab: "Sources");
        Step("jellyfin-back", () => Tap(JoyButton.B, 2), wait: 1.2, tab: "Sources");
        Step("settings", () => Tap(JoyButton.RightShoulder), wait: 1.2, expect: "Playback", tab: "Settings");
        Step("playback-pane", () => Press(Pad.Accept), expect: "Decode video on the GPU");
        Step("playback-hwdec", () => Press("ui_right"), expect: "Decode video on the GPU");
        Step("playback-hwdec-back", () => Press("ui_left"), expect: "Decode video on the GPU");
        Step("playback-back", () => Press(Pad.Back), expect: "Playback");
        Step("settings-library-row", () => Press("ui_down"), expect: "Library");
        Step("settings-home", () => Press("ui_down"), expect: "Home");
        Step("settings-cinema", () => Press("ui_down"), expect: "Cinema");
        Step("settings-remote", () => Press("ui_down"), expect: "Phone remote");
        Step("settings-appearance", () => Press("ui_down"), expect: "Appearance");
        Step("settings-sound", () => Press("ui_down"), expect: "Sound & feel");
        Step("sound-pane", () => Press(Pad.Accept), expect: "How loud movies, shows and music play");
        Step("sound-back", () => Press(Pad.Back), expect: "Sound & feel");
        // Music is optional: off takes the tab away (and music out of Home and search).
        Step("settings-library", () => FindFocusable(GetTree().Root, "Music, collections")?.GrabFocus(), expect: "Library");
        Step("library-pane", () => Press(Pad.Accept), expect: "movies and TV first");
        Step("music-off", () => Press("ui_right"), wait: 1.0, expect: "movies and TV first", tab: "Settings");
        Step("music-off-home", () => Main.Instance.SwitchTab("Home"), wait: 1.2, tab: "Home");
        Step("music-on", () =>
        {
            Main.Instance.SwitchTab("Settings");
            FindFocusable(GetTree().Root, "Music, collections")?.GrabFocus();
            Press(Pad.Accept);
            Press("ui_left");
        }, wait: 1.2, expect: "movies and TV first", tab: "Settings");
        Step("library-back", () => Press(Pad.Back), expect: "Library");
        Step("about", () => FindFocusable(GetTree().Root, "Where Lightcone keeps its files")?.GrabFocus(), expect: "About");
        Step("about-pane", () => Press(Pad.Accept), expect: "Open the app log");
        Step("log-page", () => Press(Pad.Accept), expect: "Log lines");
        Step("log-back", () => Press(Pad.Back), expect: "Open the app log");
        Step("about-back", () => Press(Pad.Back), expect: "About");
        Step("changelog", () =>
        {
            FindFocusable(GetTree().Root, "Version, changelog")?.GrabFocus();
            Press(Pad.Accept);
            FindFocusable(GetTree().Root, "What changed in each version")?.GrabFocus();
            Press(Pad.Accept);
        }, wait: 1.0);
        Step("changelog-back", () =>
        {
            Press(Pad.Back);
            Press(Pad.Back);
        }, wait: 1.0, tab: "Settings");
        // Every theme, live: Home and Settings.
        foreach (var t in UiTheme.Themes)
        {
            var id = t.Id;
            Step($"theme-{id}-home", () =>
            {
                SetTheme(id);
                SetAnimatedBackground(true);
                Main.Instance.SwitchTab("Home");
            }, wait: 1.4, tab: "Home");
            Step($"theme-{id}-movies", () => Tap(JoyButton.RightShoulder), wait: 1.0, tab: "Movies");
        }
        Step("theme-restore", () =>
        {
            SetTheme("dark");
            SetAnimatedBackground(false);
        }, wait: 1.0);
        // Desktop mode: sidebar, toolbar, sortable table, mini player, keyboard shortcuts.
        Step("desktop-home", () =>
        {
            Main.Instance.ApplyLayout("desktop");
            Main.Instance.SwitchTab("Home");
        }, wait: 1.5, tab: "Home");
        Step("desktop-site-dismiss", () => Click(FindAny(GetTree().Root, "Hides this.")), wait: 1.0, tab: "Home");
        Step("desktop-site-gone", () =>
        {
            if (FindAny(GetTree().Root, "Hides this.") != null)
            {
                throw new InvalidOperationException("the site card is still on Home after Don't show again");
            }
        }, tab: "Home");
        Step("desktop-movies", () => Key(Godot.Key.Key2, ctrl: true), wait: 1.2, tab: "Movies");
        Step("desktop-list-view", () => Click(FindFocusable(GetTree().Root, "List")), wait: 1.2, tab: "Movies");
        Step("desktop-sort-year", () => SortColumn(1), wait: 1.0, tab: "Movies");
        Step("desktop-grid-view", () => Click(FindFocusable(GetTree().Root, "Grid")), wait: 1.2, tab: "Movies");
        Step("desktop-filter-watched", () => PickOption("Filter: which titles to show", 3), wait: 1.2, tab: "Movies");
        Step("desktop-filter-all", () => PickOption("Filter: which titles to show", 0), wait: 1.2, tab: "Movies");
        Step("desktop-collections", () => Click(FindFocusable(GetTree().Root, "Show collections")), wait: 1.2, tab: "Movies");
        Step("desktop-all-titles", () => Click(FindFocusable(GetTree().Root, "Show collections")), wait: 1.2, tab: "Movies");
        Step("desktop-shows", () => Key(Godot.Key.Key3, ctrl: true), wait: 1.2, tab: "Shows");
        Step("desktop-show-detail", () =>
        {
            FindFocusable(GetTree().Root, "Deep Field")?.GrabFocus();
            Key(Godot.Key.Enter);
        }, wait: 1.2, tab: "Shows");
        Step("desktop-show-season", () => Click(FindFocusable(GetTree().Root, "Specials")), wait: 1.0, expect: "Special 1: play", tab: "Shows");
        Step("desktop-show-back", () => Key(Godot.Key.Escape), wait: 1.0, tab: "Shows");
        Step("desktop-movies-again", () => Key(Godot.Key.Key2, ctrl: true), wait: 1.2, tab: "Movies");
        Step("desktop-detail", () =>
        {
            FindFocusable(GetTree().Root, "Glass Orbit")?.GrabFocus();
            Key(Godot.Key.Enter);
        }, wait: 1.2, tab: "Movies");
        Step("desktop-play", () => Key(Godot.Key.Enter), wait: 2.0, tab: "Movies");
        Step("desktop-seek-hover", () => HoverOver(FindType<SeekBar>(GetTree().Root), 0.4f), wait: 0.8, tab: "Movies");
        Step("desktop-player-mini", () => Click(FindAny(GetTree().Root, "Keep playing in the mini player")), wait: 1.5, tab: "Movies");
        Step("desktop-music-mini", () => Key(Godot.Key.Key4, ctrl: true), wait: 1.2, tab: "Music");
        Step("desktop-search", () =>
        {
            Key(Godot.Key.Slash);
            TypeText("lights");
            Key(Godot.Key.Enter);
        }, wait: 1.5);
        Step("desktop-settings", () => Key(Godot.Key.Key6, ctrl: true), wait: 1.2, tab: "Settings");
        Step("desktop-settings-playback", () => Press(Pad.Accept), expect: "Decode video on the GPU");
        Step("desktop-stop", () => PlayerService.Instance.Stop(), wait: 1.0);
        Step("controller-layout", () => Main.Instance.ApplyLayout("auto"), wait: 1.5, tab: "Settings");
        AddRelease09Steps();
        AddRelease10Steps();
        AddRelease11Steps();
        AddRelease12Steps();
        AddRelease13Steps();
        AddDossierSteps();
    }

    /// <summary>0.14: the Dossier theme across the app, controller then desktop.</summary>
    private void AddDossierSteps()
    {
        Lightcone.Host.AppHost H() => Main.Instance.Host!;
        Lightcone.Host.Library.MediaItem Movie(string title) => H().Library.Section(Lightcone.Host.Library.MediaKind.Movie).First(m => m.Title == title);
        void Category(string summary)
        {
            FindFocusable(GetTree().Root, summary)?.GrabFocus();
            Press(Pad.Accept);
        }
        Step("ngd-home", () =>
        {
            Main.Instance.ApplyLayout("auto");
            SetTheme("dossier");
            SetAnimatedBackground(true);
            H().SaveSettings(H().Settings with { ProjectorIntro = false, PreShowTrailers = 0 });
            Main.Instance.SwitchTab("Home");
        }, wait: 1.6, tab: "Home");
        Step("ngd-home-row", () => Tap(JoyButton.DpadDown), wait: 0.9, tab: "Home");
        Step("ngd-home-more", () => Tap(JoyButton.DpadDown, 2), wait: 0.9, tab: "Home");
        Step("ngd-movies", () => Main.Instance.SwitchTab("Movies"), wait: 1.2, tab: "Movies");
        Step("ngd-detail", () =>
        {
            FindFocusable(GetTree().Root, "Glass Orbit")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.3, tab: "Movies");
        Step("ngd-detail-down", () => Tap(JoyButton.DpadDown, 2), wait: 0.9, tab: "Movies");
        Step("ngd-shows", () => Main.Instance.SwitchTab("Shows"), wait: 1.2, tab: "Shows");
        Step("ngd-intro", () =>
        {
            ProjectorIntro.Hold = true;
            H().SaveSettings(H().Settings with { ProjectorIntro = true });
            PlayerService.Instance.Play(Movie("Projector Dreams"), fromStart: true);
            Main.Instance.ShowPlayer();
        }, wait: 2.4);
        Step("ngd-player", () =>
        {
            PlayerService.Instance.SeekTo(30);
            ProjectorIntro.Hold = false;
        }, wait: 4.0);
        Step("ngd-player-osd", () => Tap(JoyButton.A), wait: 1.0);
        Step("ngd-player-options", () => Tap(JoyButton.Start), wait: 1.0);
        Step("ngd-player-stop", () =>
        {
            Tap(JoyButton.B);
            PlayerService.Instance.Stop();
            Main.Instance.Pop();
        }, wait: 1.2);
        Step("ngd-feature-card", () =>
        {
            H().SaveSettings(H().Settings with { ProjectorIntro = false, PreShowTrailers = 1, FeatureCard = true });
            MediaActions.Play(Movie("Signal & Noise"), fromStart: true);
        }, wait: 2.5);
        Step("ngd-feature-leader", () => Tap(JoyButton.Start), wait: 1.4);
        Step("ngd-feature-stop", () =>
        {
            PreShow.Cancel();
            PlayerService.Instance.Stop();
            Main.Instance.Pop();
            H().SaveSettings(H().Settings with { PreShowTrailers = 0 });
        }, wait: 1.2);
        Step("ngd-review", () =>
        {
            var film = Movie("Harbor Lights");
            var ticket = H().Tickets.Add(film, DateTime.Now);
            Main.Instance.Push(new ReviewPage(film, ticket, true));
        }, wait: 2.2);
        Step("ngd-review-stars", () => Tap(JoyButton.DpadRight, 3), wait: 0.8);
        Step("ngd-review-stamp", () => Tap(JoyButton.A), wait: 0.35);
        Step("ngd-review-done", () => { }, wait: 2.0);
        Step("ngd-ticket-box", () => Main.Instance.Push(new TicketBoxPage()), wait: 1.5);
        Step("ngd-ticket-box-back", () => Tap(JoyButton.B), wait: 1.0);
        Step("ngd-settings", () => Main.Instance.SwitchTab("Settings"), wait: 1.2, tab: "Settings");
        Step("ngd-settings-appearance", () => Category("Theme, accent colour, CRT effect and animations."), wait: 1.2, tab: "Settings");
        Step("ngd-settings-back", () => Tap(JoyButton.B), wait: 0.8, tab: "Settings");
        Step("ngd-settings-updates", () => Category("Version, changelog and updates."), wait: 1.2, tab: "Settings");
        Step("ngd-toast", () =>
        {
            Tap(JoyButton.B);
            Main.Instance.Toast("Subtitles found and loaded.");
        }, wait: 0.8, tab: "Settings");
        Step("ngd-sources", () => Main.Instance.SwitchTab("Sources"), wait: 1.2, tab: "Sources");
        // Desktop parity.
        Step("ngd-desktop-home", () =>
        {
            Main.Instance.ApplyLayout("desktop");
            Main.Instance.SwitchTab("Home");
        }, wait: 1.6, tab: "Home");
        Step("ngd-desktop-movies", () => Key(Godot.Key.Key2, ctrl: true), wait: 1.2, tab: "Movies");
        Step("ngd-desktop-list", () => Click(FindFocusable(GetTree().Root, "List")), wait: 1.2, tab: "Movies");
        Step("ngd-desktop-grid", () => Click(FindFocusable(GetTree().Root, "Grid")), wait: 1.2, tab: "Movies");
        Step("ngd-desktop-detail", () =>
        {
            FindFocusable(GetTree().Root, "Glass Orbit")?.GrabFocus();
            Key(Godot.Key.Enter);
        }, wait: 1.3, tab: "Movies");
        Step("ngd-desktop-player", () => Key(Godot.Key.Enter), wait: 2.5, tab: "Movies");
        Step("ngd-desktop-player-controls", () => HoverOver(FindType<SeekBar>(GetTree().Root), 0.3f), wait: 0.7, tab: "Movies");
        Step("ngd-desktop-player-stop", () =>
        {
            PlayerService.Instance.Stop();
            Main.Instance.GoBack();
        }, wait: 1.2, tab: "Movies");
        Step("ngd-desktop-settings", () =>
        {
            Main.Instance.SwitchTab("Settings");
            Click(FindFocusable(GetTree().Root, "Theme, accent colour, CRT effect and animations."));
        }, wait: 1.4, tab: "Settings");
        Step("ngd-done", () =>
        {
            Main.Instance.ApplyLayout("auto");
            SetTheme("dark");
            SetAnimatedBackground(false);
        }, wait: 1.2);
    }

    /// <summary>0.13 Desktop mode: big window, hover, right-click menu, poster size, breadcrumb, shortcuts, narrow window.</summary>
    private void AddRelease13Steps()
    {
        PosterTile? Tile(string title) => FindFocusable(GetTree().Root, title) as PosterTile;
        void Mouse(Control? c, MouseButton button)
        {
            if (c == null)
            {
                throw new InvalidOperationException("nothing to click");
            }
            var at = c.GetGlobalRect().GetCenter();
            var vp = c.GetViewport();
            vp.PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at }, true);
            vp.PushInput(new InputEventMouseButton { ButtonIndex = button, Pressed = true, Position = at, GlobalPosition = at }, true);
            vp.PushInput(new InputEventMouseButton { ButtonIndex = button, Pressed = false, Position = at, GlobalPosition = at }, true);
        }
        void Wheel(bool up, bool ctrl)
        {
            var at = GetViewport().GetVisibleRect().GetCenter();
            var e = new InputEventMouseButton { ButtonIndex = up ? MouseButton.WheelUp : MouseButton.WheelDown, Pressed = true, CtrlPressed = ctrl, Position = at, GlobalPosition = at, Factor = 1 };
            GetViewport().PushInput(e, true);
        }
        Step("v13-desktop-wide", () =>
        {
            Main.Instance.ApplyLayout("desktop");
            var w = GetWindow();
            w.Size = DisplayServer.ScreenGetSize();
            w.Position = Vector2I.Zero;
            Main.Instance.SwitchTab("Movies");
            GD.Print($"smoke: desktop window {w.Size}, UI scale {Lightcone.App.Desktop.DesktopWindow.Applied}, cursor {Input.MouseMode}");
        }, wait: 1.5, tab: "Movies");
        Step("v13-desktop-measure", () =>
        {
            var top = Main.Instance.TopOrNull!;
            void Dump(Node n, int depth)
            {
                if (n is Control c && depth < 5)
                {
                    GD.Print($"smoke: sb {new string(' ', depth * 2)}{n.GetType().Name} min {c.GetCombinedMinimumSize()} '{(n as Button)?.Text}'");
                }
                foreach (var ch in n.GetChildren())
                {
                    Dump(ch, depth + 1);
                }
            }
            Dump(FindType<Lightcone.App.Desktop.Sidebar>(GetTree().Root)!, 0);
            GD.Print($"smoke: viewport {GetViewport().GetVisibleRect()}, window {GetWindow().Size}, scale {GetWindow().ContentScaleFactor}, page {top.GetGlobalRect()}, sidebar {FindType<Lightcone.App.Desktop.Sidebar>(GetTree().Root)?.GetGlobalRect()}");
        }, wait: 0.3, tab: "Movies");
        Step("v13-hover-tile", () => HoverOver(Tile("Glass Orbit"), 0.5f), wait: 0.8, tab: "Movies");
        Step("v13-cursor-visible", () =>
        {
            if (Input.MouseMode != Input.MouseModeEnum.Visible)
            {
                throw new InvalidOperationException($"cursor is {Input.MouseMode} in Desktop mode");
            }
        }, wait: 0.2, tab: "Movies");
        Step("v13-context-menu", () => Mouse(Tile("Glass Orbit"), MouseButton.Right), wait: 0.8, tab: "Movies");
        Step("v13-context-close", () => Key(Godot.Key.Escape), wait: 0.6, tab: "Movies");
        Step("v13-poster-bigger", () =>
        {
            Wheel(true, true);
            Wheel(true, true);
        }, wait: 1.0, tab: "Movies");
        Step("v13-poster-reset", () =>
        {
            Wheel(false, true);
            Wheel(false, true);
        }, wait: 1.0, tab: "Movies");
        Step("v13-detail", () =>
        {
            Tile("Glass Orbit")?.GrabFocus();
            Key(Godot.Key.Enter);
        }, wait: 1.2, tab: "Movies");
        Step("v13-player", () =>
        {
            Main.Instance.Host!.SaveSettings(Main.Instance.Host.Settings with { ProjectorIntro = false, PreShowTrailers = 0 });
            Key(Godot.Key.Enter);
        }, wait: 2.5, tab: "Movies");
        Step("v13-player-controls", () => HoverOver(FindType<SeekBar>(GetTree().Root), 0.3f), wait: 0.6, tab: "Movies");
        Step("v13-player-stop", () =>
        {
            PlayerService.Instance.Stop();
            Main.Instance.GoBack();
        }, wait: 1.2, tab: "Movies");
        Step("v13-breadcrumb-back", () => Main.Instance.GoBack(), wait: 1.0, tab: "Movies");
        Step("v13-home-wide", () => Key(Godot.Key.Key1, ctrl: true), wait: 1.2, tab: "Home");
        Step("v13-row-hover", () => HoverOver(FindType<MediaRow>(GetTree().Root), 0.5f), wait: 0.8, tab: "Home");
        Step("v13-shortcuts", Lightcone.App.Desktop.ShortcutSheet.Toggle, wait: 0.8, tab: "Home");
        Step("v13-shortcuts-close", () => Key(Godot.Key.Escape), wait: 0.6, tab: "Home");
        Step("v13-zoom-in", () => Key(Godot.Key.Equal, ctrl: true), wait: 1.0, tab: "Home");
        Step("v13-zoom-reset", () => Key(Godot.Key.Key0, ctrl: true), wait: 1.0, tab: "Home");
        Step("v13-narrow", () =>
        {
            var w = GetWindow();
            w.Size = new Vector2I(860, 640);
        }, wait: 1.2, tab: "Home");
        Step("v13-narrow-movies", () => Key(Godot.Key.Key2, ctrl: true), wait: 1.2, tab: "Movies");
        Step("v13-settings-layout", () =>
        {
            GetWindow().Size = DisplayServer.ScreenGetSize();
            Main.Instance.SwitchTab("Settings");
            FindFocusable(GetTree().Root, "Controller or desktop layout, and keyboard shortcuts.")?.GrabFocus();
            Press(Pad.Accept);
        }, wait: 1.2, tab: "Settings");
        Step("v13-done", () =>
        {
            GetWindow().Size = new Vector2I(1280, 800);
            Main.Instance.ApplyLayout("auto");
        }, wait: 1.2);

        // ---- 0.13.1: folders added on the Sources page (controller, then mouse) ----
        var practice = System.IO.Path.Combine(Main.Instance.Host!.Paths.Data, "practice-folder");
        Control? Find(string tip) => FindFocusable(GetTree().Root, tip) ?? throw new InvalidOperationException($"no control with tooltip '{tip}'");
        // Focus first so a row below the fold scrolls into view, then click it (smaller smoke screens).
        void Click(Control? c)
        {
            if (c == null)
            {
                throw new InvalidOperationException("nothing to click");
            }
            c.GrabFocus();
            GetTree().CreateTimer(0.45).Timeout += () => Mouse(c, MouseButton.Left);
        }
        Step("v131-sources", () => Main.Instance.SwitchTab("Sources"), wait: 1.0, tab: "Sources");
        Step("v131-browse", () =>
        {
            Find("Folder. ")!.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.0, tab: "Sources");
        Step("v131-practice", () =>
        {
            Find("Practice folder. ")!.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 4.0, tab: "Sources");
        Step("v131-tv-folder", () =>
        {
            Find(System.IO.Path.Combine(practice, "TV Shows"))!.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.5, expect: "Use this folder", tab: "Sources");
        Step("v131-season-folder", () =>
        {
            Find(System.IO.Path.Combine(practice, "TV Shows", "Lantern Street (2022)"))!.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.2, tab: "Sources");
        Step("v131-up", () => Tap(JoyButton.B), wait: 1.0, expect: "Lantern Street", tab: "Sources");
        Step("v131-setup", () => Tap(JoyButton.Y), wait: 1.2, expect: "The name shown", tab: "Sources");
        Step("v131-rename", () => Tap(JoyButton.A), wait: 1.0, tab: "Sources");
        Step("v131-rename-type", () =>
        {
            Press(Pad.Secondary);  // Y adds a space
            Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.Key2, Unicode = '2', Pressed = true });
            Input.ParseInputEvent(new InputEventKey { Keycode = Godot.Key.Key2, Unicode = '2', Pressed = false });
        }, wait: 0.8, tab: "Sources");
        Step("v131-rename-done", () => Find("Use this text")!.EmitSignal(BaseButton.SignalName.Pressed), wait: 1.0, tab: "Sources");
        Step("v131-add", () =>
        {
            Find("Adds the folder")!.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 3.0, tab: "Sources");
        Step("v131-shows", () => Main.Instance.SwitchTab("Shows"), wait: 1.5, tab: "Shows");
        Step("v131-show-detail", () =>
        {
            Tile("Lantern Street")!.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.5, tab: "Shows");
        Step("v131-play-episode", () =>
        {
            Main.Instance.Host!.SaveSettings(Main.Instance.Host.Settings with { ProjectorIntro = false, PreShowTrailers = 0 });
            Tap(JoyButton.A);
        }, wait: 2.0, tab: "Shows");
        Step("v131-play-stop", () =>
        {
            GD.Print($"smoke: v131 playing {PlayerService.Instance.Current?.PlayUrl}");
            PlayerService.Instance.Stop();
            Main.Instance.GoBack();
        }, wait: 1.2, tab: "Shows");
        Step("v131-desktop", () =>
        {
            Main.Instance.ApplyLayout("desktop");
            var w = GetWindow();
            w.Size = DisplayServer.ScreenGetSize();
            Main.Instance.SwitchTab("Sources");
        }, wait: 1.5, tab: "Sources");
        Step("v131-desktop-browse", () => Click(Find("Folder. ")), wait: 1.4, tab: "Sources");
        Step("v131-desktop-practice", () => Click(Find("Practice folder. ")), wait: 1.8, tab: "Sources");
        Step("v131-desktop-movies", () => Click(Find(System.IO.Path.Combine(practice, "Movies"))), wait: 1.8, tab: "Sources");
        Step("v131-desktop-use", () => Click(Find("Adds this folder")), wait: 1.6, tab: "Sources");
        Step("v131-desktop-add", () => Click(Find("Adds the folder")), wait: 3.0, tab: "Sources");
        Step("v131-desktop-edit", () => Click(Find("Movies (Folder)")), wait: 1.4, tab: "Sources");
        Step("v131-desktop-edit-page", () => Click(FindButton("Edit name, type or folder")), wait: 1.6, tab: "Sources");
        Step("v131-desktop-cancel", () => Click(Find("Goes back without")), wait: 1.4, tab: "Sources");
        Step("v131-desktop-movies-tab", () => Main.Instance.SwitchTab("Movies"), wait: 1.8, tab: "Movies");
        Step("v131-desktop-sources-again", () => Main.Instance.SwitchTab("Sources"), wait: 1.4, tab: "Sources");
        Step("v131-desktop-type-path", () => Click(Find("Folder. ")), wait: 1.4, tab: "Sources");
        Step("v131-desktop-type-path-keys", () => Click(Find("Type the folder")), wait: 1.4, tab: "Sources");
        Step("v131-done", () =>
        {
            Main.Instance.SwitchTab("Home");
            GetWindow().Size = new Vector2I(1280, 800);
            Main.Instance.ApplyLayout("auto");
        }, wait: 1.2);
    }

    /// <summary>Stands in for a signed-in Plex watchlist: two titles the sample library doesn't have.</summary>
    private sealed class SampleWatchlist : Lightcone.Host.Library.IOnlineWatchlist
    {
        public List<Lightcone.Host.Library.WatchlistEntry> List =
        [
            new("w1", "plex://movie/w1", "The Lighthouse Keeper's Daughter", Lightcone.Host.Library.MediaKind.Movie, 2026, "A keeper's daughter runs the lamp alone through the worst winter on record."),
            new("w2", "plex://show/w2", "Static Season", Lightcone.Host.Library.MediaKind.Show, 2025, "A pirate radio crew broadcasts from a decommissioned ferry."),
        ];

        public bool Active => true;
        public string Name => "Plex";
        public IReadOnlyList<Lightcone.Host.Library.WatchlistEntry> Entries => List;

        public void Set(string guid, bool on)
        {
            if (!on)
            {
                List.RemoveAll(e => e.Guid == guid);
            }
            Main.Instance.Host!.Library.NotifyChanged();
        }
    }

    /// <summary>0.12.0 Cinema night: Usher's pick, festival nights, pre-show and Feature presentation, grain and curtain, Review card, Ticket box, Settings > Cinema, linking lights.</summary>
    private void AddRelease12Steps()
    {
        Lightcone.Host.AppHost H() => Main.Instance.Host!;
        Lightcone.Host.Library.MediaItem Movie(string title) => H().Library.Section(Lightcone.Host.Library.MediaKind.Movie).First(m => m.Title == title);
        Step("v12-setup", () =>
        {
            Main.Instance.ApplyLayout("auto");
            // Far enough ahead that a film fits whenever this runs (a fixed time left too little of a late evening).
            var now = DateTime.Now;
            var endBy = now.Hour is >= 1 and < 6 ? "05:59" : now.AddHours(4).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            H().SaveSettings(H().Settings with { PreShowTrailers = 2, FilmGrain = "subtle", ScopeMatte = "curtain", ProjectorHum = true, UsherEndBy = endBy, UsherPick = true });
            Main.Instance.SwitchTab("Home");
            if (Main.Instance.TopOrNull is HomeScreen home)
            {
                home.Rebuild();
            }
        }, wait: 1.5, tab: "Home");
        Step("v12-home-usher", () => FindFocusable(GetTree().Root, "Another film that fits")?.GrabFocus(), wait: 1.0, expect: "Another pick", tab: "Home");
        Step("v12-home-festivals", () => FindFocusable(GetTree().Root, "Swedish cinema")?.GrabFocus(), wait: 1.2, tab: "Home");
        Step("v12-festival", () => Tap(JoyButton.A), wait: 1.5, expect: "Play the programme", tab: "Home");
        Step("v12-festival-back", () => Tap(JoyButton.B), wait: 1.0, tab: "Home");
        // The pre-show: two trailers from the sample library's extras, then the card, then the film.
        Step("v12-preshow", () => MediaActions.Play(Movie("Signal & Noise"), fromStart: true), wait: 3.0);
        Step("v12-preshow-next", () => Tap(JoyButton.A), wait: 2.5);
        Step("v12-feature-card", () => Tap(JoyButton.Start), wait: 1.6);
        Step("v12-feature", () => { }, wait: 5.0);
        Step("v12-feature-stop", () =>
        {
            PreShow.Cancel();
            PlayerService.Instance.Stop();
            Main.Instance.Pop();
        }, wait: 1.2, tab: "Home");
        // A scope (2.39:1) picture on a 16:10 screen: grain on the picture, the curtain in the bars.
        Step("v12-scope", () =>
        {
            PlayerService.Instance.Play(new Lightcone.Host.Library.MediaItem
            {
                Id = "file:scope", Title = "Scope test", Kind = Lightcone.Host.Library.MediaKind.Movie, SourceId = "file", SourceName = "File",
                PlayUrl = "av://lavfi:smptehdbars=size=1280x536:rate=24:duration=60",
            });
            Main.Instance.ShowPlayer();
        }, wait: 4.5);
        Step("v12-scope-stop", () =>
        {
            PlayerService.Instance.Stop();
            Main.Instance.Pop();
        }, wait: 1.2, tab: "Home");
        // After a film: the stub prints and five stars ask for a rating; the Ticket box keeps them.
        Step("v12-review", () =>
        {
            var film = Movie("Harbor Lights");
            var ticket = H().Tickets.Add(film, DateTime.Now);
            Main.Instance.Push(new ReviewPage(film, ticket, true));
        }, wait: 2.0, expect: "★");
        Step("v12-review-five", () => Tap(JoyButton.DpadRight, 4), wait: 1.0, expect: "★");
        // A rates it, and the usher tears the ticket (3D) before the page closes.
        Step("v12-review-stamp", () => Tap(JoyButton.A), wait: 0.4);
        Step("v12-review-tear", () => { }, wait: 0.45);
        Step("v12-review-fall", () => { }, wait: 0.35);
        Step("v12-review-rated", () => { }, wait: 1.2, tab: "Home");
        Step("v12-ticket-box", () =>
        {
            var lib = H().Library;
            lib.SetWatched(Movie("Undertow"), true);
            lib.SetWatched(Movie("Paper Tigers"), true);
            Main.Instance.Push(new TicketBoxPage());
        }, wait: 1.5);
        Step("v12-ticket-box-flip", () => Tap(JoyButton.DpadRight), wait: 1.0);
        Step("v12-ticket-box-back", () => Tap(JoyButton.B), wait: 1.0, tab: "Home");
        Step("v12-home-tickets", () => FindFocusable(GetTree().Root, "Ticket box: see all")?.GrabFocus(), wait: 1.0, tab: "Home");
        // Settings > Cinema and linking lights (nothing to find on the CI network).
        Step("v12-settings", () => Main.Instance.SwitchTab("Settings"), wait: 1.2, tab: "Settings");
        Step("v12-settings-cinema", () =>
        {
            FindFocusable(GetTree().Root, "Pre-show, Lights down")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.2, tab: "Settings");
        Step("v12-settings-cinema-lights", () => Tap(JoyButton.DpadDown, 6), wait: 1.0, tab: "Settings");
        Step("v12-settings-cinema-more", () => Tap(JoyButton.DpadDown, 8), wait: 1.0, tab: "Settings");
        Step("v12-lights-setup", () => Main.Instance.Push(new LightsSetupPage()), wait: 1.2, expect: "Hue Bridge");
        Step("v12-lights-hue", () => Tap(JoyButton.A), wait: 9.0);
        Step("v12-lights-back", () => { Tap(JoyButton.B); Tap(JoyButton.B); }, wait: 1.2, tab: "Settings");
        // Desktop parity.
        Step("v12-desktop-home", () =>
        {
            Main.Instance.ApplyLayout("desktop");
            Main.Instance.SwitchTab("Home");
        }, wait: 1.5, tab: "Home");
        Step("v12-desktop-ticket-box", () => Main.Instance.Push(new TicketBoxPage()), wait: 1.5);
        Step("v12-desktop-ticket-box-back", () => Key(Godot.Key.Escape), wait: 1.0, tab: "Home");
        Step("v12-desktop-settings", () =>
        {
            Main.Instance.SwitchTab("Settings");
        }, wait: 1.2, tab: "Settings");
        Step("v12-desktop-cinema", () => Click(FindFocusable(GetTree().Root, "Pre-show, Lights down")), wait: 1.2, tab: "Settings");
        // The screensaver never comes up over a film, and the idle clock doesn't run while one plays.
        Step("v12-ambient-blocked", () =>
        {
            H().SaveSettings(H().Settings with { PreShowTrailers = 0 });
            MediaActions.Play(Movie("Signal & Noise"), fromStart: true);
            Main.Instance.ShowAmbient();
            if (Main.Instance.AmbientShowing)
            {
                throw new InvalidOperationException("ambient mode started over a playing film");
            }
        }, wait: 2.0);
        Step("v12-ambient-idle", () =>
        {
            if (Main.Instance.IdleSeconds > 0.5)
            {
                throw new InvalidOperationException($"idle clock ran during playback: {Main.Instance.IdleSeconds:0.0}s");
            }
            PlayerService.Instance.Stop();
            Main.Instance.Pop();
        }, wait: 1.2);
        // A stream that drops before the end (sleep, Wi-Fi, a server timeout) isn't the end of the
        // film: it's opened again once, then stops with the place saved. Never watched, never reviewed.
        if (System.Environment.GetEnvironmentVariable("SMOKE_CHAPTERS") is { Length: > 0 } clip)
        {
            var dropped = new Lightcone.Host.Library.MediaItem
            {
                Id = "file:dropped", Title = "Dropped stream", Kind = Lightcone.Host.Library.MediaKind.Movie, SourceId = "file", SourceName = "File",
                PlayUrl = clip, Duration = 6000,  // the server says 100 minutes; the stream gives out after one
            };
            Step("v12-stream-drop", () =>
            {
                PlayerService.Instance.Play(dropped, fromStart: true);
                Main.Instance.ShowPlayer();
            }, wait: 1.5);
            Step("v12-stream-drop-near", () => PlayerService.Instance.SeekTo(55), wait: 9.0);
            Step("v12-stream-drop-saved", () =>
            {
                if (PlayerService.Instance.Current != null)
                {
                    throw new InvalidOperationException("still playing after the stream dropped twice");
                }
                if (H().Library.IsWatched(dropped.Id))
                {
                    throw new InvalidOperationException("a dropped stream was marked watched");
                }
                if (Main.Instance.TopOrNull is ReviewPage)
                {
                    throw new InvalidOperationException("a dropped stream asked for a review");
                }
                if (Main.Instance.TopOrNull is PlayerScreen)
                {
                    Main.Instance.Pop();
                }
            }, wait: 1.2);
        }
        Step("v12-done", () =>
        {
            Main.Instance.ApplyLayout("auto");
            H().SaveSettings(H().Settings with { PreShowTrailers = 0, FilmGrain = "off", ScopeMatte = "black", ProjectorHum = false });
            Main.Instance.SwitchTab("Home");
        }, wait: 1.0, tab: "Home");
    }

    /// <summary>0.11.0: collection shelves, franchise / director collections, the watchlist page with titles not on the server.</summary>
    private void AddRelease11Steps()
    {
        Step("v11-setup", () =>
        {
            var lib = Main.Instance.Host!.Library;
            Main.Instance.ApplyLayout("auto");
            lib.OnlineWatchlist = new SampleWatchlist();
            var two = lib.Section(Lightcone.Host.Library.MediaKind.Movie).First(m => m.Title == "Glass Orbit II");
            lib.SetWatchlist(two, true);
            Main.Instance.SwitchTab("Home");
        }, wait: 1.5, tab: "Home");
        Step("v11-home-watchlist", () => FindFocusable(GetTree().Root, "Watchlist: see all")?.GrabFocus(), wait: 1.0, tab: "Home");
        Step("v11-watchlist-page", () => Tap(JoyButton.A), wait: 1.2, expect: "Glass Orbit II");
        Step("v11-watchlist-missing", () =>
        {
            FindFocusable(GetTree().Root, "Watchlist: show not on server")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.0, expect: "The Lighthouse");
        Step("v11-watchlist-detail", () =>
        {
            FindFocusable(GetTree().Root, "The Lighthouse Keeper")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.2, expect: "On watchlist");
        Step("v11-watchlist-detail-back", () => Tap(JoyButton.B), wait: 1.0);
        Step("v11-watchlist-all", () =>
        {
            FindFocusable(GetTree().Root, "Watchlist: show all")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.0);
        Step("v11-watchlist-back", () => Tap(JoyButton.B), wait: 1.0, tab: "Home");
        Step("v11-movies", () => Main.Instance.SwitchTab("Movies"), wait: 1.2, tab: "Movies");
        Step("v11-shelves", () => Tap(JoyButton.X), wait: 1.2, tab: "Movies");
        Step("v11-shelves-franchise", () => FindFocusable(GetTree().Root, "Glass Orbit\n")?.GrabFocus(), wait: 1.0, tab: "Movies");
        Step("v11-franchise", () => Tap(JoyButton.A), wait: 1.2, expect: "Play next: Glass Orbit", tab: "Movies");
        Step("v11-franchise-back", () => Tap(JoyButton.B), wait: 1.0, tab: "Movies");
        Step("v11-shelves-director", () => FindFocusable(GetTree().Root, "Directed by Tomas Reyes")?.GrabFocus(), wait: 1.0, tab: "Movies");
        Step("v11-director", () => Tap(JoyButton.A), wait: 1.2, tab: "Movies");
        Step("v11-director-back", () => Tap(JoyButton.B), wait: 1.0, tab: "Movies");
        Step("v11-all-movies", () => Tap(JoyButton.X), wait: 1.2, tab: "Movies");
        Step("v11-series-detail", () =>
        {
            FindFocusable(GetTree().Root, "Glass Orbit II")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.5, tab: "Movies");
        Step("v11-series-row", () => FindFocusable(GetTree().Root, "Glass Orbit\n")?.GrabFocus(), wait: 1.0, tab: "Movies");
        Step("v11-series-back", () => Tap(JoyButton.B), wait: 1.0, tab: "Movies");
        // The same in Desktop mode.
        Step("v11-desktop-shelves", () =>
        {
            Main.Instance.ApplyLayout("desktop");
            Main.Instance.SwitchTab("Movies");
        }, wait: 1.2, tab: "Movies");
        Step("v11-desktop-shelves-on", () => Click(FindFocusable(GetTree().Root, "Show collections")), wait: 1.2, tab: "Movies");
        Step("v11-desktop-collection", () => Click(FindFocusable(GetTree().Root, "Glass Orbit\n")), wait: 1.2, tab: "Movies");
        Step("v11-desktop-collection-back", () => Key(Godot.Key.Escape), wait: 1.0, tab: "Movies");
        Step("v11-desktop-shelves-off", () => Click(FindFocusable(GetTree().Root, "Show collections")), wait: 1.2, tab: "Movies");
        Step("v11-desktop-home", () => Main.Instance.SwitchTab("Home"), wait: 1.2, tab: "Home");
        Step("v11-desktop-watchlist", () => Click(FindFocusable(GetTree().Root, "Watchlist: see all")), wait: 1.2, expect: "Glass Orbit II");
        Step("v11-desktop-watchlist-back", () =>
        {
            Key(Godot.Key.Escape);
        }, wait: 1.0, tab: "Home");
        Step("v11-done", () => Main.Instance.ApplyLayout("auto"), wait: 1.0);
    }

    /// <summary>0.10.0: the projector intro (held on screen for the shot) and the Lightcone theme.</summary>
    private void AddRelease10Steps()
    {
        Step("v10-intro", () =>
        {
            ProjectorIntro.Hold = true;
            var host = Main.Instance.Host!;
            var item = host.Library.Section(Lightcone.Host.Library.MediaKind.Movie).First(m => m.Title == "Projector Dreams");
            PlayerService.Instance.Play(item, fromStart: true);
            Main.Instance.ShowPlayer();
        }, wait: 0.3);
        if (OS.GetEnvironment("SMOKE_GIF") == "1")
        {
            // Frames for an animated preview: one every ~0.1 s from the start.
            for (var i = 0; i < 60; i++)
            {
                Step($"v10-gif-{i:00}", () => { }, wait: 0.05);
            }
        }
        Step("v10-intro-spin", () => { }, wait: 0.6);
        Step("v10-intro-lamp", () => { }, wait: 0.35);
        Step("v10-intro-beam", () => { }, wait: 1.2);
        // The film is ready: the camera turns to find the screen (out of frame until now) and pushes in until it fills the frame.
        Step("v10-intro-push", () => { PlayerService.Instance.SeekTo(30); ProjectorIntro.Hold = false; }, wait: 0.3);
        if (OS.GetEnvironment("SMOKE_GIF") == "1")
        {
            for (var i = 0; i < 44; i++)
            {
                Step($"v10-gif-push-{i:00}", () => { }, wait: 0.05);
            }
        }
        else
        {
            Step("v10-intro-turn", () => { }, wait: 1.0);  // mid-move: the camera has turned to find the screen
        }
        Step("v10-intro-done", () => { }, wait: 2.6);
        Step("v10-intro-stop", () =>
        {
            PlayerService.Instance.Stop();
            Main.Instance.SwitchTab("Movies");
        }, wait: 1.5, tab: "Movies");
    }

    /// <summary>0.9.0: More like this, Play on…, subtitle search, Arrange Home, phone remote, ambient mode, Swedish.</summary>
    private void AddRelease09Steps()
    {
        const string movie = "A Field of Lanterns";
        Step("v09-movies", () => Main.Instance.SwitchTab("Movies"), wait: 1.2, tab: "Movies");
        Step("v09-detail", () =>
        {
            FindFocusable(GetTree().Root, movie)?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 2.0, tab: "Movies");
        Step("v09-more-like-this", () => FindFocusable(GetTree().Root, "More like this")?.GrabFocus(), wait: 1.0, tab: "Movies");
        Step("v09-more-like-this-row", () => Tap(JoyButton.DpadDown, 12), wait: 1.2, tab: "Movies");
        Step("v09-cast", () =>
        {
            FindFocusable(GetTree().Root, $"{movie}: play on another screen")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.5, expect: "Play on Living room TV", tab: "Movies");
        Step("v09-cast-send", () => Tap(JoyButton.A), wait: 1.5, expect: "▶ ❚❚  Play / pause", tab: "Movies");
        Step("v09-cast-pause", () => Tap(JoyButton.Y), wait: 0.8, expect: "▶ ❚❚  Play / pause", tab: "Movies");
        Step("v09-cast-done", () => Tap(JoyButton.B), wait: 1.0, tab: "Movies");
        Step("v09-detail-back", () => Tap(JoyButton.B), wait: 1.0, tab: "Movies");
        // Subtitle search (the sample library's results make a real SRT) and the new subtitle look.
        Step("v09-play", () =>
        {
            var host = Main.Instance.Host!;
            host.SaveSettings(host.Settings with { SubtitleStyle = "box", SubtitleColor = "yellow" });
            var item = host.Library.Section(Lightcone.Host.Library.MediaKind.Movie).First(m => m.Title == movie);
            PlayerService.Instance.Play(item);
            Main.Instance.ShowPlayer();
        }, wait: 2.5);
        Step("v09-options", () => Tap(JoyButton.Start), wait: 1.0);
        Step("v09-find-subtitles", () =>
        {
            FindFocusable(GetTree().Root, "Search OpenSubtitles")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.5, expect: "Subtitle: ");
        Step("v09-subtitle-pick", () => Tap(JoyButton.A), wait: 1.5);
        Step("v09-subtitle-shown", () => Tap(JoyButton.B), wait: 3.0);
        Step("v09-stop", () =>
        {
            PlayerService.Instance.Stop();
            var host = Main.Instance.Host!;
            host.SaveSettings(host.Settings with { SubtitleStyle = "outline", SubtitleColor = "white" });
            Main.Instance.SwitchTab("Settings");
        }, wait: 1.5, tab: "Settings");
        // Arrange Home: move Recently added up, look at Home, then reset.
        Step("v09-arrange", () => Main.Instance.Push(new HomeLayoutPage()), wait: 1.0, expect: "Home row: Continue watching", tab: "Settings");
        Step("v09-arrange-move", () =>
        {
            FindFocusable(GetTree().Root, "Move Recently added up")?.GrabFocus();
            Tap(JoyButton.A);
        }, wait: 1.0, expect: "↑", tab: "Settings");
        Step("v09-arrange-home", () => Main.Instance.SwitchTab("Home"), wait: 1.5, tab: "Home");
        Step("v09-arrange-reset", () =>
        {
            var host = Main.Instance.Host!;
            host.SaveSettings(host.Settings with { HomeOrder = [], HomeHidden = [] });
            Main.Instance.SwitchTab("Settings");
        }, wait: 1.2, tab: "Settings");
        // Phone remote: on, the page with its PIN and QR code, then a command over HTTP moves the focus.
        Step("v09-remote", () =>
        {
            var host = Main.Instance.Host!;
            host.SaveSettings(host.Settings with { RemoteEnabled = true });
            PhoneRemote.Instance?.Apply();
            FindFocusable(GetTree().Root, "Control Lightcone from a phone")?.GrabFocus();
            Press(Pad.Accept);
        }, wait: 1.5, tab: "Settings");
        Step("v09-remote-http", () =>
        {
            var port = PhoneRemote.Instance?.Port ?? 0;
            var pin = Main.Instance.Host!.Settings.RemotePin ?? "";
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, $"http://127.0.0.1:{port}/api/state");
            req.Headers.Add("X-Lightcone-Pin", pin);
            var state = http.Send(req);
            var page = http.Send(new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, $"http://127.0.0.1:{port}/"));
            using var cmd = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, $"http://127.0.0.1:{port}/api/cmd?c=back");
            cmd.Headers.Add("X-Lightcone-Pin", pin);
            var sent = http.Send(cmd);
            Lightcone.Host.AppLog.Info($"smoke: phone remote state {(int)state.StatusCode}, page {(int)page.StatusCode}, command {(int)sent.StatusCode}");
        }, wait: 1.2, expect: "Phone remote", tab: "Settings");
        Step("v09-remote-off", () =>
        {
            var host = Main.Instance.Host!;
            host.SaveSettings(host.Settings with { RemoteEnabled = false });
            PhoneRemote.Instance?.Apply();
        }, wait: 0.5, tab: "Settings");
        Step("v09-ambient", () => Main.Instance.ShowAmbient(), wait: 3.0, tab: "Settings");
        Step("v09-ambient-wake", () => Tap(JoyButton.A), wait: 1.0, expect: "Phone remote", tab: "Settings");
        // Svenska.
        Step("v09-swedish-home", () =>
        {
            var host = Main.Instance.Host!;
            host.SaveSettings(host.Settings with { Language = "sv" });
            Loc.Apply("sv");
            Main.Instance.SwitchTab("Home");
        }, wait: 1.5, tab: "Home");
        Step("v09-swedish-settings", () =>
        {
            Main.Instance.SwitchTab("Settings");
            Press(Pad.Accept);
        }, wait: 1.5, tab: "Settings");
        Step("v09-swedish-off", () =>
        {
            var host = Main.Instance.Host!;
            host.SaveSettings(host.Settings with { Language = "auto" });
            Loc.Apply("auto");
            Press(Pad.Back);
        }, wait: 1.0, tab: "Settings");
    }

    private static void TypeText(string text)
    {
        foreach (var ch in text)
        {
            var k = (Key)char.ToUpperInvariant(ch);
            Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Unicode = ch, Pressed = true });
            Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Unicode = ch, Pressed = false });
        }
        Input.FlushBufferedEvents();
    }

    private static void SetTheme(string id)
    {
        if (Main.Instance.Host is { } host)
        {
            host.SaveSettings(host.Settings with { Theme = id });
            Main.Instance.ApplyTheme(id);
        }
    }

    private static void SetAnimatedBackground(bool on)
    {
        if (Main.Instance.Host is { } host)
        {
            host.SaveSettings(host.Settings with { AnimatedBackground = on });
            Main.Instance.RefreshBackground();
        }
    }

    private static readonly string? Only = OS.GetEnvironment("SMOKE_ONLY") is { Length: > 0 } o ? o : null;

    private void Step(string name, Action act, double wait = 1.0, string? expect = null, string? tab = null)
    {
        // SMOKE_ONLY=v10 runs just the steps whose names start with it (quick visual checks).
        if (Only == null || name.StartsWith(Only, StringComparison.Ordinal))
        {
            _steps.Enqueue((name, act, wait, expect, tab));
        }
    }

    /// <summary>A visible button by its text (ChoicePage options have no tooltip).</summary>
    private Button? FindButton(string text)
    {
        static Button? Walk(Node n, string text)
        {
            foreach (var c in n.GetChildren())
            {
                if (c is Button b && b.Text == text && b.IsVisibleInTree())
                {
                    return b;
                }
                if (Walk(c, text) is { } f)
                {
                    return f;
                }
            }
            return null;
        }
        return Walk(GetTree().Root, text);
    }

    private static Control? FindFocusable(Node root, string tooltip)
    {
        foreach (var c in root.GetChildren())
        {
            if (c is Control { FocusMode: Control.FocusModeEnum.All } ctl && ctl.TooltipText.StartsWith(tooltip, StringComparison.Ordinal) && ctl.IsVisibleInTree())
            {
                return ctl;
            }
            if (FindFocusable(c, tooltip) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    private static void Joy(JoyButton b, bool pressed) =>
        Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = pressed });

    private static void Mouse(Vector2 at, bool pressed) =>
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at });

    private static void RightClick(Control? c)
    {
        if (c == null)
        {
            return;
        }
        var at = c.GetViewport().GetFinalTransform() * c.GetGlobalRect().GetCenter();
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        Input.FlushBufferedEvents();
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = at, GlobalPosition = at });
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false, Position = at, GlobalPosition = at });
        Input.FlushBufferedEvents();
    }

    private static void TouchTap(Control? c)
    {
        if (c == null)
        {
            return;
        }
        var at = c.GetGlobalRect().GetCenter();
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        Mouse(at, true);
        Mouse(at, false);
    }

    private static void Tap(JoyButton b, int times = 1)
    {
        for (var i = 0; i < times; i++)
        {
            Joy(b, true);
            Joy(b, false);
            Input.FlushBufferedEvents();
        }
    }

    private static void TwinTap(JoyButton b, bool interleaved)
    {
        InputEventJoypadButton Ev(int device, bool pressed) => new() { Device = device, ButtonIndex = b, Pressed = pressed };
        InputEvent[] events = interleaved
            ? [Ev(0, true), Ev(1, true), Ev(0, false), Ev(1, false)]
            : [Ev(0, true), Ev(0, false), Ev(1, true), Ev(1, false)];
        foreach (var e in events)
        {
            Input.ParseInputEvent(e);
        }
        Input.FlushBufferedEvents();
    }

    private static void Trigger(JoyAxis axis)
    {
        Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = axis, AxisValue = 1f });
        Input.FlushBufferedEvents();
        Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = axis, AxisValue = 0f });
        Input.FlushBufferedEvents();
    }

    private static void Click(Control? c)
    {
        if (c == null)
        {
            throw new InvalidOperationException("nothing to click");
        }
        if (c is BaseButton b)
        {
            b.EmitSignal(BaseButton.SignalName.Pressed);
            return;
        }
        TouchTap(c);
    }

    /// <summary>The mouse over a spot of a control (<paramref name="x"/>: 0–1 across it).</summary>
    private static void HoverOver(Control? c, float x)
    {
        if (c == null)
        {
            throw new InvalidOperationException("nothing to hover");
        }
        var r = c.GetGlobalRect();
        var at = new Vector2(r.Position.X + r.Size.X * x, r.Position.Y + r.Size.Y / 2);
        c.GetViewport().PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at }, true);
        GD.Print($"smoke: hover at {at}, bar {(c is SeekBar bar ? bar.Hover : -2)}");
    }

    private static T? FindType<T>(Node root) where T : Node
    {
        foreach (var c in root.GetChildren())
        {
            if (c is T t)
            {
                return t;
            }
            if (FindType<T>(c) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    /// <summary>Any visible control by tooltip, focusable or not (the player's buttons take no focus).</summary>
    /// <summary>Picks an item of a drop-down (as choosing it from its popup would).</summary>
    private void PickOption(string tooltip, int index)
    {
        if (FindAny(GetTree().Root, tooltip) is not OptionButton ob)
        {
            throw new InvalidOperationException($"no drop-down '{tooltip}'");
        }
        ob.Select(index);
        ob.EmitSignal(OptionButton.SignalName.ItemSelected, index);
    }

    private static Control? FindAny(Node root, string tooltip)
    {
        foreach (var c in root.GetChildren())
        {
            if (c is Control ctl && ctl.TooltipText.StartsWith(tooltip, StringComparison.Ordinal) && ctl.IsVisibleInTree())
            {
                return ctl;
            }
            if (FindAny(c, tooltip) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    /// <summary>Clicks a column title of the desktop table (sorting by it).</summary>
    private void SortColumn(int column)
    {
        var name = new[] { "title", "year", "length", "added" }[column];
        var header = FindButton(GetTree().Root, $"Sort by {name}") ?? throw new InvalidOperationException("no table header");
        header.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private static Button? FindButton(Node root, string tooltip)
    {
        foreach (var c in root.GetChildren())
        {
            if (c is Button { Visible: true } b && b.TooltipText == tooltip)
            {
                return b;
            }
            if (FindButton(c, tooltip) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    private static Tree? FindTree(Node root)
    {
        foreach (var c in root.GetChildren())
        {
            if (c is Tree { Visible: true } t)
            {
                return t;
            }
            if (FindTree(c) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    private static void Stick(float x, float y)
    {
        Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.LeftX, AxisValue = x });
        Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.LeftY, AxisValue = y });
    }

    private static void Key(Key k, bool shift = false, bool ctrl = false)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, ShiftPressed = shift, CtrlPressed = ctrl, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, ShiftPressed = shift, CtrlPressed = ctrl, Pressed = false });
        Input.FlushBufferedEvents();
    }

    private static void Press(string action)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
        Input.FlushBufferedEvents();
    }

    public override void _Process(double delta)
    {
        _wait -= delta;
        if (_wait > 0)
        {
            return;
        }
        if (_steps.Count == 0)
        {
            GD.Print($"smoke: done, {_shot} screenshots, {_failures} failures");
            GetTree().Quit(_failures == 0 ? 0 : 1);
            return;
        }
        var (name, act, wait, expect, tab) = _steps.Dequeue();
        try
        {
            act();
        }
        catch (Exception e)
        {
            _failures++;
            GD.PushError($"smoke: step {name} failed: {e}");
        }
        // Give layout and focus a few frames to settle, then capture.
        _wait = wait;
        GetTree().CreateTimer(wait - 0.15).Timeout += () => Capture(name, expect, tab);
    }

    private void Capture(string name, string? expect, string? tab)
    {
        if (tab != null && Main.Instance.CurrentTab != tab)
        {
            _failures++;
            GD.PushError($"smoke: step {name} failed: expected the {tab} tab, got {Main.Instance.CurrentTab}");
        }
        var focus = GetViewport().GuiGetFocusOwner();
        // Tiles draw their title with child labels, so fall back to the tooltip (which has the title).
        var text = focus is Button { Text: { Length: > 0 } t } ? t : focus?.TooltipText ?? "";
        if (expect != null && !text.Contains(expect))
        {
            _failures++;
            GD.PushError($"smoke: step {name} failed: expected focus on '{expect}', got '{text.Split('\n')[0]}'");
        }
        GD.Print($"smoke: {name}: focus={(focus == null ? "none" : focus.GetType().Name + " '" + text.Split('\n')[0] + "'")}");
        var img = GetViewport().GetTexture().GetImage();
        img?.SavePng(Path.Combine(_outDir, $"{++_shot:00}-{name}.png"));
    }
}
