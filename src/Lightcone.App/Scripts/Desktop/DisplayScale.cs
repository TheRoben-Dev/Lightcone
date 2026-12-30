using System.Globalization;
using System.Runtime.InteropServices;
using Godot;

namespace Lightcone.App.Desktop;

/// <summary>
/// The scale the operating system asks apps to draw at, per window and live:
/// - Linux on Wayland (Plasma, GNOME, others): the compositor's (fractional) scale for the window's
///   output, through Godot's Wayland display server (wp_fractional_scale_v1), so text stays sharp;
/// - Linux on X11 / XWayland: Xft.dpi from the X resources (Plasma and GNOME both set it to
///   96 × scale), or GDK_SCALE / QT_SCALE_FACTOR when set;
/// - Windows: the monitor's DPI for this window (per-monitor DPI awareness);
/// - macOS: the backing scale (Retina = 2).
/// </summary>
public static class DisplayScale
{
    private static float? _x11;

    /// <summary>The OS scale for the main window right now (1 = 96 DPI / no scaling).</summary>
    public static float Current(Window window)
    {
        float s;
        try
        {
            s = Read(window);
        }
        catch (Exception e)
        {
            Lightcone.Host.AppLog.Warn("display scale: " + e.Message);
            s = 1f;
        }
        return Math.Clamp(float.IsFinite(s) && s > 0 ? s : 1f, 0.5f, 4f);
    }

    /// <summary>Where the number came from, for Settings and the log.</summary>
    public static string Source => DisplayServer.GetName() switch
    {
        "Wayland" => "Wayland",
        "X11" => EnvScale() != null ? "GDK_SCALE / QT_SCALE_FACTOR" : "Xft.dpi",
        "Windows" => "Windows display settings",
        "macOS" => "macOS display",
        var n => n,
    };

    private static float Read(Window window)
    {
        switch (DisplayServer.GetName())
        {
            case "Windows":
                return WindowsDpi(window) / 96f;
            case "X11":
                return EnvScale() ?? (_x11 ??= XftDpi() is { } dpi ? dpi / 96f : 1f);
            default:
                // Wayland and macOS report it per screen; on Wayland it follows the output the
                // window is on, fractional scales included.
                return DisplayServer.ScreenGetScale(window.CurrentScreen);
        }
    }

    /// <summary>Forget the cached X11 value (it only changes when the desktop's scale changes).</summary>
    public static void Refresh() => _x11 = null;

    private static float? EnvScale()
    {
        foreach (var name in new[] { "LIGHTCONE_SCALE", "GDK_SCALE", "QT_SCALE_FACTOR" })
        {
            if (float.TryParse(System.Environment.GetEnvironmentVariable(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0.4f && v < 5f)
            {
                return v;
            }
        }
        return null;
    }

    // ---- X11 ----

    [DllImport("libX11.so.6")]
    private static extern IntPtr XOpenDisplay(IntPtr name);

    [DllImport("libX11.so.6")]
    private static extern IntPtr XResourceManagerString(IntPtr display);

    [DllImport("libX11.so.6")]
    private static extern int XCloseDisplay(IntPtr display);

    /// <summary>Xft.dpi from the root window's RESOURCE_MANAGER (what `xrdb -query` prints).</summary>
    internal static float? XftDpi()
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }
        IntPtr d;
        try
        {
            d = XOpenDisplay(IntPtr.Zero);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
        if (d == IntPtr.Zero)
        {
            return null;
        }
        try
        {
            var p = XResourceManagerString(d);
            return p == IntPtr.Zero ? null : ParseXftDpi(Marshal.PtrToStringUTF8(p) ?? "");
        }
        finally
        {
            XCloseDisplay(d);
        }
    }

    internal static float? ParseXftDpi(string resources)
    {
        foreach (var line in resources.Split('\n'))
        {
            var t = line.Trim();
            if (t.StartsWith("Xft.dpi:", StringComparison.Ordinal)
                && float.TryParse(t["Xft.dpi:".Length..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var dpi) && dpi is >= 48 and <= 480)
            {
                return dpi;
            }
        }
        return null;
    }

    // ---- Windows ----

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private static float WindowsDpi(Window window)
    {
        var hwnd = (IntPtr)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle, window.GetWindowId());
        var dpi = hwnd != IntPtr.Zero ? GetDpiForWindow(hwnd) : 0;
        // Fallback: what Godot measured for the screen.
        return dpi > 0 ? dpi : Math.Max(96, DisplayServer.ScreenGetDpi(window.CurrentScreen));
    }
}
