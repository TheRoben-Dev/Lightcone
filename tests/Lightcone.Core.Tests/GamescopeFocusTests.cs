using Xunit;
using S = Lightcone.Core.GamescopeFocus.Snapshot;

namespace Lightcone.Core.Tests;

/// <summary>Reading gamescope's focus properties (Game Mode): who has the controls.</summary>
public class GamescopeFocusTests
{
    private const uint Pid = 4242, OurWin = 0x400002, OurApp = 3123456789;
    private static readonly (uint, uint, uint)[] Apps =
    [
        (0x200010, 769, 1000),        // Steam
        (OurWin, OurApp, Pid),        // Lightcone
        (0x600003, 1145360, 5000),    // a game
    ];

    private static S Snap(uint window, uint app, string focus = ":1", string keyboard = ":1", string root = ":0", uint active = 0, (uint, uint, uint)[]? list = null)
        => new(window, app, focus, keyboard, list ?? Apps, root, active);

    private static uint Pack(string d)
    {
        uint v = 0;
        for (var i = 0; i < d.Length; i++)
        {
            v |= (uint)d[i] << (8 * i);
        }
        return v;
    }

    [Fact]
    public void Ours_when_gamescope_focused_our_window_on_our_server() =>
        Assert.True(GamescopeFocus.Evaluate(Snap(OurWin, OurApp), Pid, ":1", OurWin));

    [Fact]
    public void Not_ours_after_switching_to_another_app() =>
        Assert.False(GamescopeFocus.Evaluate(Snap(0x600003, 1145360), Pid, ":1", OurWin));

    [Fact]
    public void Not_ours_while_steam_is_in_front() =>
        Assert.False(GamescopeFocus.Evaluate(Snap(0x200010, 769, focus: ":0", keyboard: ":0"), Pid, ":1", OurWin));

    [Fact]
    public void Same_window_id_on_another_server_is_not_ours() =>
        Assert.False(GamescopeFocus.Evaluate(Snap(OurWin, 1145360, focus: ":2", keyboard: ":2"), Pid, ":1", OurWin));

    [Fact]
    public void Quick_access_menu_takes_the_keyboard_from_another_server() =>
        Assert.False(GamescopeFocus.Evaluate(Snap(OurWin, OurApp, keyboard: ":0"), Pid, ":1", OurWin));

    [Fact]
    public void Overlay_on_our_own_server_moves_the_active_window() =>
        Assert.False(GamescopeFocus.Evaluate(Snap(OurWin, OurApp, focus: ":0", keyboard: ":0", root: ":0", active: 0x200010), Pid, ":0", OurWin));

    [Fact]
    public void Ours_on_the_same_server_as_steam() =>
        Assert.True(GamescopeFocus.Evaluate(Snap(OurWin, OurApp, focus: ":0", keyboard: ":0", root: ":0", active: OurWin), Pid, ":0", OurWin));

    [Fact]
    public void App_id_match_counts_when_our_window_id_is_unknown()
    {
        (uint, uint, uint)[] list = [(0x200010, 769, 1000), (0, OurApp, Pid)];
        Assert.True(GamescopeFocus.Evaluate(Snap(0x400009, OurApp, list: list), Pid, ":1", 0));
    }

    [Fact]
    public void Unknown_when_gamescope_lists_nothing_of_ours() =>
        Assert.Null(GamescopeFocus.Evaluate(Snap(0x600003, 1145360, list: [(0x600003, 1145360, 5000)]), Pid, ":1", 0));

    [Fact]
    public void Unknown_when_the_list_is_empty() =>
        Assert.Null(GamescopeFocus.Evaluate(Snap(0, 0, list: []), Pid, ":1", OurWin));

    [Fact]
    public void Unknown_display_names_dont_block_a_window_match() =>
        Assert.True(GamescopeFocus.Evaluate(Snap(OurWin, OurApp, focus: "", keyboard: ""), Pid, ":1", OurWin));

    [Theory]
    [InlineData(":1", ":1", true)]
    [InlineData("localhost:1.0", ":1", true)]
    [InlineData("unix:1", ":1.0", true)]
    [InlineData(":0", ":1", false)]
    [InlineData("", ":1", null)]
    [InlineData("wayland-1", ":1", null)]
    public void Display_names_compare_by_number(string a, string b, bool? same) =>
        Assert.Equal(same, GamescopeFocus.DisplayMatch(a, b));

    [Fact]
    public void Display_name_is_unpacked_from_gamescope_cardinals()
    {
        Assert.Equal(":1", GamescopeFocus.DisplayName([Pack(":1")]));
        Assert.Equal(":10", GamescopeFocus.DisplayName([Pack(":10"), 0xdeadbeef]));
        Assert.Equal("", GamescopeFocus.DisplayName([Pack(":100")]));
        Assert.Equal("", GamescopeFocus.DisplayName(null));
    }

    /// <summary>The real thing against an X server (Xvfb), when one can be started here.</summary>
    [Fact]
    public void Reads_gamescope_properties_from_a_real_x_server()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/Xvfb") || !File.Exists("/usr/bin/xprop"))
        {
            return;
        }
        const string display = ":97";
        using var xvfb = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/Xvfb", display + " -nolisten tcp -noreset") { RedirectStandardError = true })!;
        try
        {
            bool Xprop(string args)
            {
                var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/xprop", $"-display {display} -root {args}") { RedirectStandardError = true, RedirectStandardOutput = true })!;
                p.WaitForExit();
                return p.ExitCode == 0;
            }
            void Prop(string name, string value) => Assert.True(Xprop($"-f {name} 32c -set {name} {value}"));
            var pid = (uint)Environment.ProcessId;
            for (var i = 0; i < 50 && !Xprop("_NET_ACTIVE_WINDOW"); i++)
            {
                Thread.Sleep(100);  // Xvfb starting
            }
            Prop("GAMESCOPE_FOCUSABLE_WINDOWS", $"0x200010,769,1000,0x400002,{OurApp},{pid}");
            Prop("GAMESCOPE_FOCUSED_WINDOW", "0x400002");
            Prop("GAMESCOPE_FOCUSED_APP", OurApp.ToString());
            Prop("GAMESCOPE_FOCUS_DISPLAY", Pack(":97").ToString());
            Prop("GAMESCOPE_KEYBOARD_FOCUS_DISPLAY", Pack(":97").ToString());
            using var watch = GamescopeFocus.Watch(display, OurWin);
            bool? Wait(bool? want)
            {
                for (var i = 0; i < 40 && watch.Focused != want; i++)
                {
                    Thread.Sleep(50);
                }
                return watch.Focused;
            }
            Assert.True(Wait(true), watch.Detail);
            Prop("GAMESCOPE_FOCUSED_WINDOW", "0x200010");
            Prop("GAMESCOPE_FOCUSED_APP", "769");
            Assert.False(Wait(false), watch.Detail);
            Prop("GAMESCOPE_FOCUSED_WINDOW", "0x400002");
            Prop("GAMESCOPE_FOCUSED_APP", OurApp.ToString());
            Prop("GAMESCOPE_KEYBOARD_FOCUS_DISPLAY", Pack(":0").ToString());  // Quick Access open
            Assert.False(Wait(false), watch.Detail);
            Prop("GAMESCOPE_KEYBOARD_FOCUS_DISPLAY", Pack(":97").ToString());
            Assert.True(Wait(true), watch.Detail);
        }
        finally
        {
            xvfb.Kill();
        }
    }
}
