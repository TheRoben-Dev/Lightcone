using Godot;
using Lightcone.App.Screens;
using Lightcone.Host;

namespace Lightcone.App.Ui;

/// <summary>
/// The native app is for TV PCs and handhelds; touch and mouse and keyboard devices are better served by
/// Lightcone's site (the web app of a Lightcone Server). This is the one place that says so and opens it.
/// </summary>
public static class SiteGuide
{
    /// <summary>How to set up a Lightcone Server, for people who have no site yet.</summary>
    public const string SetupUrl = "https://github.com/TheRoben-Dev/Lightcone/tree/main/server#readme";

    public const string Advice = "This app is made for TV PCs and handhelds. With touch, or a mouse and keyboard, use the Lightcone site in your browser: new features go there. Everything here keeps working.";

    /// <summary>The site's address: the Lightcone Server this device is paired with, or null.</summary>
    public static string? Address(AppHost host) => host.LightconeServer.State?.Url;

    /// <summary>"Open the site" when this device has a server, else "Set up the site".</summary>
    public static ActionButton OpenButton(AppHost host)
    {
        var address = Address(host);
        return new ActionButton(address != null ? "Open the site" : "Set up the site", () => OS.ShellOpen(address ?? SetupUrl),
            address ?? "The site comes with Lightcone Server. Opens the setup guide in your browser.");
    }

    /// <summary>Home's card in the desktop layout, until it's dismissed.</summary>
    public static (Control Panel, List<Control> Buttons) HomeCard(Main app, Action dismissed)
    {
        var host = app.Host!;
        var panel = new PanelContainer();
        var box = UiTheme.Box(UiTheme.Panel with { A = 0.6f }, 1, 16, UiTheme.Accent with { A = 0.45f });
        box.ContentMarginLeft = box.ContentMarginRight = 16;
        box.ContentMarginTop = box.ContentMarginBottom = 12;
        panel.AddThemeStyleboxOverride("panel", box);
        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 8);
        panel.AddChild(col);
        col.AddChild(UiTheme.Label("On a computer or tablet? Use the site", UiTheme.FontSize + 2, UiTheme.Text));
        col.AddChild(UiTheme.Label(Advice, UiTheme.SmallSize + 1, UiTheme.Dim, wrap: true));
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        col.AddChild(row);
        var buttons = new List<Control>
        {
            OpenButton(host),
            new ActionButton("Use Controller mode", () => app.ApplyLayout(UiLayout.Controller), "For a TV or a handheld: the full screen layout with big rows."),
            new ActionButton("Don't show again", () =>
            {
                host.SaveSettings(host.Settings with { SiteTipDismissed = true });
                dismissed();
            }, "Hides this. The site stays under Settings → Layout."),
        };
        foreach (var b in buttons)
        {
            b.CustomMinimumSize = new Vector2(0, 40);
            b.SetMeta(PosterTile.NoHelp, true);
            row.AddChild(b);
        }
        return (panel, buttons);
    }
}
