using System.Runtime.InteropServices;
using Godot;
using Lightcone.Host;

namespace Lightcone.App;

/// <summary>
/// Linux: Lightcone runs as a native Wayland app on Wayland desktops (Plasma, GNOME, …), so it gets
/// the compositor's fractional scale and draws sharp at 125% / 150% instead of being blown up by
/// XWayland. Godot tries Wayland first (project setting) and falls back to X11 by itself when
/// there's no Wayland display. Some sessions must stay on X11 even with a Wayland socket around,
/// and get one restart on X11:
/// - Steam's Game Mode (gamescope): focus tracking and Steam's overlay work through X11;
/// - GNOME without libdecor: Godot would show a window without a title bar;
/// - LIGHTCONE_DISPLAY=x11 (the opt out).
/// </summary>
public static class DisplayPick
{
    private const string Relaunched = "LIGHTCONE_DISPLAY_RELAUNCHED";

    /// <summary>Why this session should use X11 although Wayland is available, or null.</summary>
    public static string? X11Reason()
    {
        Func<string, string?> env = System.Environment.GetEnvironmentVariable;
        if (env("LIGHTCONE_DISPLAY")?.Trim().ToLowerInvariant() == "x11")
        {
            return "LIGHTCONE_DISPLAY=x11";
        }
        if (SteamSetup.InGameMode || !string.IsNullOrEmpty(env("GAMESCOPE_WAYLAND_DISPLAY")))
        {
            return "Steam Game Mode (gamescope)";
        }
        if (env("XDG_CURRENT_DESKTOP")?.Contains("GNOME", StringComparison.OrdinalIgnoreCase) == true && !NativeLibrary.TryLoad("libdecor-0.so.0", out _))
        {
            return "GNOME without libdecor (no title bar on Wayland)";
        }
        return null;
    }

    /// <summary>True when the app is restarting on X11: quit right away.</summary>
    public static bool RestartIfNeeded()
    {
        try
        {
            if (!OperatingSystem.IsLinux() || DisplayServer.GetName() != "Wayland" || OS.GetEnvironment(Relaunched) == "1"
                || string.IsNullOrEmpty(OS.GetEnvironment("DISPLAY")) || X11Reason() is not { } why)
            {
                return false;
            }
            AppLog.Info($"display: restarting on X11 ({why})");
            OS.SetEnvironment(Relaunched, "1");
            var args = OS.GetCmdlineArgs();
            var user = OS.GetCmdlineUserArgs();
            string[] extra = ["--display-driver", "x11"];
            string[] relaunch = user.Length > 0 ? [.. extra, .. args, "--", .. user] : [.. extra, .. args];
            if (OS.CreateProcess(OS.GetExecutablePath(), relaunch) <= 0)
            {
                AppLog.Warn("display: restart on X11 failed, staying on Wayland");
                return false;
            }
            return true;
        }
        catch (Exception e)
        {
            AppLog.Warn("display pick: " + e.Message);
            return false;
        }
    }
}
