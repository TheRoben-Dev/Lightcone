using Godot;
using Lightcone.App.Ui;
using Lightcone.Host.Server;

namespace Lightcone.App.Screens;

/// <summary>
/// Lightcone Server: the household server's address (built-in keyboard), then sign-in with a
/// user name and password or a pairing code. Its library becomes a source
/// that works like any Jellyfin server (progress, skipping, box sets, downloads).
/// </summary>
public static class LightconeServerFlow
{
    public static string DeviceName() =>
        Lightcone.Host.SteamSetup.InGameMode ? "Steam Deck" : System.Environment.MachineName is { Length: > 0 } m && m != "localhost" ? m : "Lightcone";

    /// <summary>Asks for the address and opens sign-in.</summary>
    public static void Start(Main app)
    {
        var last = app.Host!.LightconeServer.State?.Url ?? "";
        app.Push(new TextEntryPage("Lightcone Server address", last.Replace("http://", "", StringComparison.Ordinal), address =>
        {
            if (!string.IsNullOrWhiteSpace(address))
            {
                Open(app, address);
            }
        }, $"Shown when the server was installed, like 192.168.1.20 or lightcone.local. Port {LightconeServerLink.DefaultPort} is used when none is given."));
    }

    public static void Open(Main app, string address) =>
        app.Busy("Connecting to Lightcone Server…", (_, ct) => app.Host!.LightconeServer.HelloAsync(address, ct), hello => app.Push(new LightconeServerSignInPage(hello)));

    /// <summary>Adds the signed-in account's library and goes back to Sources.</summary>
    public static void Finish(Main app, ServerConnection c)
    {
        app.Busy($"Loading {c.Account.Name}'s library…", (_, ct) => app.Host!.LightconeServer.ConnectAsync(c, ct), source =>
        {
            while (app.Top is LightconeServerSignInPage)
            {
                app.Pop();
            }
            if (source.Online)
            {
                var n = source.Items.Count(i => i.Kind is Lightcone.Host.Library.MediaKind.Movie or Lightcone.Host.Library.MediaKind.Show);
                app.Success($"Lightcone Server: signed in as {c.Account.Name} · {n} movies and shows");
            }
            else
            {
                app.Error($"Lightcone Server: {source.Status}");
            }
        });
    }
}

/// <summary>Sign in to a Lightcone Server: user name and password, or a pairing code.</summary>
public partial class LightconeServerSignInPage : Screen
{
    private readonly ServerHello _hello;
    private Control? _first;

    public LightconeServerSignInPage(ServerHello hello) => _hello = hello;

    protected override void Build()
    {
        var center = new CenterContainer();
        AddChild(center);
        var col = Column(Desktop ? 12 : 16);
        col.CustomMinimumSize = new Vector2(Desktop ? 600 : 720, 0);
        center.AddChild(col);
        col.AddChild(UiTheme.Label("Sign in to Lightcone Server", Desktop ? UiTheme.TitleSize - 6 : UiTheme.TitleSize, UiTheme.Text, wrap: true));
        col.AddChild(UiTheme.Label($"{_hello.Url}{(_hello.Version is { } v ? $"  ·  version {v}" : "")}", UiTheme.SmallSize + 1, UiTheme.Dim));
        var buttons = new List<Control>();
        if (_hello.Setup)
        {
            col.AddChild(UiTheme.Label($"This server isn't set up yet. Open {_hello.Url} in a browser and make the owner account with the setup code the installer printed, then come back.",
                UiTheme.FontSize - 1, UiTheme.Dim, wrap: true));
            buttons.Add(new ActionButton("Check again", () =>
            {
                App.Pop();
                LightconeServerFlow.Open(App, _hello.Url);
            }, "Ask the server again."));
        }
        else
        {
            col.AddChild(UiTheme.Label("Sign in with your account on the server, or use a pairing code: make one on the server's site, where you're signed in, under Settings › Devices.",
                UiTheme.FontSize - 1, UiTheme.Dim, wrap: true));
            buttons.Add(new ActionButton("Sign in with user name and password", AskUser, "Type them with the built-in keyboard."));
            buttons.Add(new ActionButton("Use a pairing code", AskCode, "It signs you in without typing a password."));
        }
        buttons.Add(new ActionButton("Cancel", () => App.Pop(), "Back to Sources."));
        foreach (var b in buttons)
        {
            col.AddChild(b);
        }
        Focus.Column(buttons);
        _first = buttons[0];
    }

    public override void FocusDefault() => _first?.GrabFocus();

    private void AskUser()
    {
        App.Push(new TextEntryPage("User name on Lightcone Server", "", user =>
        {
            if (string.IsNullOrWhiteSpace(user))
            {
                return;
            }
            App.Push(new TextEntryPage($"Password for {user}", "", pw =>
            {
                App.Busy("Signing in…", (_, ct) => Host.LightconeServer.LoginAsync(_hello.Url, user.Trim(), pw, LightconeServerFlow.DeviceName(), ct),
                    c => LightconeServerFlow.Finish(App, c));
            }, secret: true));
        }));
    }

    private void AskCode()
    {
        App.Push(new TextEntryPage("Pairing code", "", code =>
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                return;
            }
            App.Busy("Pairing…", (_, ct) => Host.LightconeServer.PairAsync(_hello.Url, code, LightconeServerFlow.DeviceName(), ct),
                c => LightconeServerFlow.Finish(App, c));
        }, "The code shown in the server's web app under Settings › Devices › New pairing code. It works once, for 15 minutes."));
    }
}
