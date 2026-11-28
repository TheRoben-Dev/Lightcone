using Godot;
using Lightcone.App.Ui;
using Lightcone.Host.Server;

namespace Lightcone.App.Screens;

/// <summary>
/// Lightcone Server: the household server's address (built-in keyboard), then sign-in with a
/// user name and password or a pairing code, then Who's watching. Its library becomes a source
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

    /// <summary>Adds the signed-in profile's library and goes back to Sources.</summary>
    public static void Finish(Main app, ServerConnection c)
    {
        app.Busy($"Loading {c.Account.Name}'s library…", (_, ct) => app.Host!.LightconeServer.ConnectAsync(c, ct), source =>
        {
            while (app.Top is LightconeServerSignInPage or LightconeServerProfilesPage)
            {
                app.Pop();
            }
            if (source.Online)
            {
                var n = source.Items.Count(i => i.Kind is Lightcone.Host.Library.MediaKind.Movie or Lightcone.Host.Library.MediaKind.Show);
                app.Success($"Lightcone Server: {c.Account.Name} is watching · {n} movies and shows");
            }
            else
            {
                app.Error($"Lightcone Server: {source.Status}");
            }
        });
    }

    /// <summary>Who's watching: PIN for accounts with one, password for admins without a PIN.</summary>
    public static void Pick(Main app, ServerProfile p)
    {
        void Select(string? pin, string? password) =>
            app.Busy($"Switching to {p.Name}…", (_, ct) => app.Host!.LightconeServer.SelectAsync(p, pin, password, ct), c => Finish(app, c));
        if (p.HasPin)
        {
            app.Push(new TextEntryPage($"PIN for {p.Name}", "", pin => Select(pin, null), "Four digits.", secret: true));
        }
        else if (p.HasPassword && p.Role is "owner" or "admin")
        {
            app.Push(new TextEntryPage($"Password for {p.Name}", "", pw => Select(null, pw), "Admins confirm with their password (or set a PIN in the web app).", secret: true));
        }
        else
        {
            Select(null, null);
        }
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
            col.AddChild(UiTheme.Label("Sign in with your account on the server, or use a pairing code: someone who manages the server makes one in its web app under Settings › Devices. A code is the way in for accounts without a password, like Kids.",
                UiTheme.FontSize - 1, UiTheme.Dim, wrap: true));
            buttons.Add(new ActionButton("Sign in with user name and password", AskUser, "Type them with the built-in keyboard."));
            buttons.Add(new ActionButton("Use a pairing code", AskCode, "Then pick who's watching."));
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
                profiles => App.Push(new LightconeServerProfilesPage(profiles)));
        }, "The code shown in the server's web app under Settings › Devices › New pairing code. It works once, for 10 minutes."));
    }
}

/// <summary>Who's watching on a Lightcone Server: each account has its own progress, watchlist and limits.</summary>
public partial class LightconeServerProfilesPage : Screen
{
    private static readonly string[] Swatches = ["#e8a33d", "#2fb7a4", "#e5546b", "#a46cf0", "#9bcf3a", "#4f9cff", "#f07a3c", "#8494a8"];
    private static readonly Dictionary<string, string> Roles = new() { ["owner"] = "Owner", ["admin"] = "Admin", ["member"] = "Member", ["kids"] = "Kids" };
    private readonly IReadOnlyList<ServerProfile> _profiles;
    private Control? _first;

    public LightconeServerProfilesPage(IReadOnlyList<ServerProfile> profiles) => _profiles = profiles;

    protected override void Build()
    {
        var col = Column(Desktop ? 10 : 14);
        AddChild(Scroller(col));
        col.AddChild(UiTheme.Label("Who's watching?", Desktop ? UiTheme.TitleSize - 8 : UiTheme.TitleSize - 4, UiTheme.Text));
        col.AddChild(UiTheme.Label("Everyone gets their own progress, watchlist and ticket box. Switch later from Sources › Lightcone Server.", UiTheme.FontSize - 1, UiTheme.Dim, wrap: true));
        var rows = new List<Control>();
        var current = Host.LightconeServer.State?.AccountId;
        foreach (var p in _profiles)
        {
            var profile = p;
            var lockText = p.HasPin ? "PIN" : p.HasPassword && p.Role is "owner" or "admin" ? "Password" : "";
            var row = new ListRow(p.Name, Roles.GetValueOrDefault(p.Role, p.Role), p.Id == current ? "Watching now" : lockText,
                p.Id == current ? UiTheme.Good : UiTheme.Dim, leading: Avatar(p), onPress: () => LightconeServerFlow.Pick(App, profile), help: $"{p.Name} ({Roles.GetValueOrDefault(p.Role, p.Role)})");
            row.SetMeta(PosterTile.NoHelp, true);
            col.AddChild(row);
            rows.Add(row);
        }
        var cancel = new ActionButton("Cancel", () => App.Pop(), "Back.");
        col.AddChild(cancel);
        rows.Add(cancel);
        Focus.Column(rows);
        _first = rows[0];
    }

    public override void FocusDefault() => _first?.GrabFocus();

    private Control Avatar(ServerProfile p)
    {
        var size = Desktop ? 36 : 44;
        var box = new PanelContainer { CustomMinimumSize = new Vector2(size, size), MouseFilter = MouseFilterEnum.Ignore };
        box.AddThemeStyleboxOverride("panel", UiTheme.Box(Color.FromHtml(Swatches[Math.Clamp(p.Color, 0, Swatches.Length - 1)]), 0, size / 2));
        var initial = UiTheme.Label(p.Name.Length > 0 ? p.Name[..1].ToUpperInvariant() : "?", Desktop ? 18 : 22, new Color(0.06f, 0.06f, 0.08f));
        initial.HorizontalAlignment = HorizontalAlignment.Center;
        initial.VerticalAlignment = VerticalAlignment.Center;
        box.AddChild(initial);
        return box;
    }
}
