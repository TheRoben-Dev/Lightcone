using Godot;
using Lightcone.App.Ui;
using Lightcone.Host;

namespace Lightcone.App.Desktop;

/// <summary>
/// The Desktop mode window: UI scale that follows the OS (per monitor, live) times the user's
/// Interface size, a sensible minimum size, full screen toggling, and the size, position, maximized
/// state and monitor remembered between runs.
/// </summary>
public static class DesktopWindow
{
    /// <summary>Desktop layout: UI scale relative to the Controller layout at 100% OS scale.</summary>
    public const float BaseScale = 0.9f;

    /// <summary>Smallest useful window, in UI units (multiplied by the scale).</summary>
    private static readonly Vector2 MinUnits = new(900, 560);

    /// <summary>Interface size steps (percent); 0 = Automatic (follow the OS only).</summary>
    public static readonly int[] Sizes = [75, 85, 100, 110, 125, 150, 175, 200];

    private static float _os = 1f;
    private static float _applied;
    private static double _poll;
    private static double _saveIn = -1;
    private static bool _restored;

    /// <summary>The OS scale in use (1 = 100%).</summary>
    public static float OsScale => _os;

    /// <summary>What the UI is drawn at now (OS × Interface size × base).</summary>
    public static float Applied => _applied;

    public static bool IsFullscreen(Window w) => w.Mode is Window.ModeEnum.Fullscreen or Window.ModeEnum.ExclusiveFullscreen;

    private static int UserPercent => Main.Instance.Host?.Settings.UiScale is int p && p > 0 ? p : 100;

    /// <summary>"Automatic (125%, from Wayland)" etc.</summary>
    public static string DescribeAuto() => $"Follows your display: {Math.Round(_os * 100)}% (from {DisplayScale.Source}).";

    /// <summary>Called when the Desktop layout is applied.</summary>
    public static void Enter(Window window, bool fromController)
    {
        _os = DisplayScale.Current(window);
        window.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        window.Unresizable = false;
        if (IsFullscreen(window) && (!_restored || fromController) && !OS.GetCmdlineUserArgs().Contains("--fullscreen"))
        {
            window.Mode = Window.ModeEnum.Windowed;
            Restore(window);
        }
        _restored = true;
        ApplyScale(window, force: true);
        AppLog.Info($"desktop window: OS scale {_os:0.###} ({DisplayScale.Source}), interface {UserPercent}%, UI scale {_applied:0.###}, {window.Size} {window.Mode}");
    }

    /// <summary>Sets the content scale and minimum size for the current OS scale and Interface size.</summary>
    public static void ApplyScale(Window window, bool force = false)
    {
        var scale = BaseScale * _os * UserPercent / 100f;
        if (!force && Math.Abs(scale - _applied) < 0.001f)
        {
            return;
        }
        _applied = scale;
        window.ContentScaleFactor = scale;
        var usable = DisplayServer.ScreenGetUsableRect(window.CurrentScreen).Size;
        var min = (Vector2I)(MinUnits * _os);  // the floor follows the display, not the zoom
        if (usable.X > 0 && usable.Y > 0)
        {
            min = new Vector2I(Math.Min(min.X, usable.X - 40), Math.Min(min.Y, usable.Y - 40));
        }
        window.MinSize = min;
    }

    /// <summary>Picks up OS scale changes (window moved to another monitor, display settings changed)
    /// and saves the window's place a moment after it stops moving. Call every frame in Desktop mode.</summary>
    public static void Process(Window window, double delta)
    {
        _poll += delta;
        if (_poll >= 0.5)
        {
            _poll = 0;
            var os = DisplayScale.Current(window);
            if (Math.Abs(os - _os) > 0.001f)
            {
                AppLog.Info($"desktop window: OS scale {_os:0.###} -> {os:0.###}");
                _os = os;
                ApplyScale(window);
            }
            if (_saveIn < 0 && Changed(window))
            {
                _saveIn = 1.0;
            }
        }
        if (_saveIn >= 0)
        {
            _saveIn -= delta;
            if (_saveIn < 0)
            {
                Save(window);
            }
        }
    }

    /// <summary>Ctrl + / Ctrl − / Ctrl 0: one Interface size step up or down, or back to Automatic.</summary>
    public static void Zoom(Window window, int dir)
    {
        var host = Main.Instance.Host;
        if (host == null)
        {
            return;
        }
        var now = UserPercent;
        int next;
        if (dir == 0)
        {
            next = 0;
        }
        else
        {
            var i = Array.FindIndex(Sizes, s => s >= now);
            i = i < 0 ? Sizes.Length - 1 : i;
            if (dir < 0 && Sizes[i] >= now)
            {
                i--;
            }
            else if (dir > 0 && Sizes[i] <= now)
            {
                i++;
            }
            next = Sizes[Math.Clamp(i, 0, Sizes.Length - 1)];
            next = next == 100 ? 0 : next;
        }
        if (next == host.Settings.UiScale)
        {
            return;
        }
        host.SaveSettings(host.Settings with { UiScale = next });
        ApplyScale(window);
        Main.Instance.Toast($"Interface size {(next == 0 ? "automatic" : next + "%")}");
    }

    public static void ToggleFullscreen(Window w)
    {
        if (IsFullscreen(w))
        {
            w.Mode = Window.ModeEnum.Windowed;
            if (Main.Instance.Host?.Settings.DesktopWindow is { Maximized: true })
            {
                w.Mode = Window.ModeEnum.Maximized;
            }
        }
        else
        {
            Save(w);
            w.Mode = Window.ModeEnum.Fullscreen;
        }
        Callable.From(Main.Instance.UpdateChrome).CallDeferred();
    }

    // ---- remembering the window ----

    private static DesktopWindowState? _last;

    private static DesktopWindowState Snapshot(Window w) =>
        new(w.Position.X, w.Position.Y, w.Size.X, w.Size.Y, w.Mode == Window.ModeEnum.Maximized, w.CurrentScreen);

    private static bool Changed(Window w)
    {
        if (!UiLayout.Desktop || IsFullscreen(w) || w.Mode == Window.ModeEnum.Minimized)
        {
            return false;
        }
        var s = Snapshot(w);
        _last ??= Main.Instance.Host?.Settings.DesktopWindow;
        // A maximized window keeps the size it had before, so restoring it un-maximizes to that.
        return _last == null || s.Maximized != _last.Maximized || (!s.Maximized && s != _last);
    }

    /// <summary>Saves the window's place now (also on quit).</summary>
    public static void Save(Window w)
    {
        _saveIn = -1;
        var host = Main.Instance.Host;
        if (host == null || !UiLayout.Desktop || IsFullscreen(w) || w.Mode == Window.ModeEnum.Minimized)
        {
            return;
        }
        var s = Snapshot(w);
        if (s.Maximized && host.Settings.DesktopWindow is { } old)
        {
            s = old with { Maximized = true };
        }
        if (s == host.Settings.DesktopWindow)
        {
            return;
        }
        _last = s;
        host.SaveSettings(host.Settings with { DesktopWindow = s });
    }

    private static void Restore(Window window)
    {
        var saved = Main.Instance.Host?.Settings.DesktopWindow;
        var screen = saved != null && saved.Screen >= 0 && saved.Screen < DisplayServer.GetScreenCount() ? saved.Screen : window.CurrentScreen;
        var usable = DisplayServer.ScreenGetUsableRect(screen);
        if (saved != null && saved.Width >= 320 && saved.Height >= 240)
        {
            var size = new Vector2I(Math.Min(saved.Width, usable.Size.X), Math.Min(saved.Height, usable.Size.Y));
            window.Size = size;
            var pos = new Vector2I(saved.X, saved.Y);
            // Only where it's still (mostly) on a screen; Wayland ignores positions anyway.
            if (new Rect2I(pos, size).Intersection(usable).Area > size.X * size.Y / 2)
            {
                window.Position = pos;
            }
            else
            {
                window.Position = usable.Position + (usable.Size - size) / 2;
            }
            if (saved.Maximized)
            {
                window.Mode = Window.ModeEnum.Maximized;
            }
            return;
        }
        // First run: a generous window centred on the screen, at the OS scale.
        var os = DisplayScale.Current(window);
        var want = new Vector2I(Math.Min(usable.Size.X * 9 / 10, (int)(1600 * os)), Math.Min(usable.Size.Y * 9 / 10, (int)(1000 * os)));
        window.Size = want;
        window.Position = usable.Position + (usable.Size - want) / 2;
    }
}
