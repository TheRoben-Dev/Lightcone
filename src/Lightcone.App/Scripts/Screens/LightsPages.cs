using Godot;
using Lightcone.App.Playback;
using Lightcone.App.Ui;
using Lightcone.Host;
using Lightcone.Host.Lights;

namespace Lightcone.App.Screens;

/// <summary>
/// Linking room lights, step one: pick the system, then Lightcone looks for it on the network
/// (or asks for an address), pairs, and goes on to choosing rooms. Works with a controller alone:
/// addresses and tokens use the built-in keyboard (or Paste).
/// </summary>
public partial class LightsSetupPage : Screen
{
    private ILightProvider? _provider;
    private Control? _first;
    private VBoxContainer _col = null!;
    private int _ask;

    public LightsSetupPage(ILightProvider? provider = null) => _provider = provider;

    protected override void Build()
    {
        _col = Column(Desktop ? 12 : 16);
        AddChild(Scroller(_col));
        if (_provider == null)
        {
            BuildProviders();
        }
        else
        {
            BuildSearch(_provider);
        }
    }

    private void BuildProviders()
    {
        _col.AddChild(UiTheme.Label("Link your lights", Desktop ? UiTheme.TitleSize - 6 : UiTheme.TitleSize));
        _col.AddChild(UiTheme.Label("Lightcone talks to your lights over your own network: no accounts or cloud. Link more than one system if your home mixes brands.",
            UiTheme.SmallSize + 2, UiTheme.Dim, wrap: true));
        var rows = new List<Control>();
        foreach (var p in Host.Lights.Providers)
        {
            var provider = p;
            if (!p.Available)
            {
                continue;
            }
            var row = new ListRow(p.Name, p.Summary, p.Id == HueProvider.ProviderId ? "Recommended" : null, UiTheme.Good, onPress: () => App.Push(new LightsSetupPage(provider)),
                help: p.Summary);
            _col.AddChild(row);
            rows.Add(row);
        }
        _col.AddChild(UiTheme.Label(OperatingSystem.IsMacOS()
                ? "HomeKit: use Apple Home (Shortcuts) above, or Home Assistant."
                : "HomeKit-only lights: Apple has no HomeKit access outside its own devices, so link them through Home Assistant (HomeKit Device or Matter integration).",
            UiTheme.SmallSize + 1, UiTheme.Dim, wrap: true));
        Focus.Column(rows);
        _first = rows.FirstOrDefault();
    }

    private void BuildSearch(ILightProvider p)
    {
        _col.AddChild(UiTheme.Label(p.Name, Desktop ? UiTheme.TitleSize - 6 : UiTheme.TitleSize));
        _col.AddChild(UiTheme.Label(p.Summary, UiTheme.SmallSize + 2, UiTheme.Dim, wrap: true));
        var status = UiTheme.Label(p.Pairing == PairKind.Shortcuts ? "" : $"Looking for {p.Name} on your network…", UiTheme.FontSize, UiTheme.Text, wrap: true);
        _col.AddChild(status);
        var list = Column(Desktop ? 8 : 10);
        _col.AddChild(list);
        var manual = new List<Control>();
        if (p.Pairing is PairKind.Button or PairKind.Token)
        {
            var enter = new ActionButton("Enter the address…", () => App.Push(new TextEntryPage($"{p.Name} address", "", addr =>
            {
                App.Pop();
                if (addr.Trim().Length > 0)
                {
                    Pick(p, new FoundDevice(p.Id, addr.Trim(), p.Name));
                }
            }, p.Id == HomeAssistantProvider.ProviderId ? "For example homeassistant.local:8123 or 192.168.1.20:8123" : "The IP address, for example 192.168.1.20. Your router's device list shows it.")),
                "Type the address if it isn't found.");
            _col.AddChild(enter);
            manual.Add(enter);
        }
        var again = new ActionButton("Search again", Rebuild, "Look on the network again.");
        _col.AddChild(again);
        manual.Add(again);
        _first = manual[0];
        Focus.Column(manual);
        Search(p, status, list, manual);
    }

    private async void Search(ILightProvider p, Label status, VBoxContainer list, List<Control> manual)
    {
        var ask = ++_ask;
        IReadOnlyList<FoundDevice> found;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            found = await p.DiscoverAsync(cts.Token);
        }
        catch (Exception e) when (e is LightsException or OperationCanceledException or System.Net.Sockets.SocketException)
        {
            AppLog.Warn($"lights discover {p.Id}: {e.Message}");
            found = [];
        }
        if (!IsInstanceValid(this) || ask != _ask)
        {
            return;
        }
        AppLog.Info($"lights discover {p.Id}: {found.Count} found");
        status.Text = found.Count switch
        {
            0 when p.Pairing == PairKind.Shortcuts => "Shortcuts isn't available on this Mac.",
            0 => $"Nothing found. {p.PairHint}" + (p.Pairing is PairKind.Button or PairKind.Token ? " Or enter the address below." : ""),
            1 => "Found one:",
            _ => $"Found {found.Count}:",
        };
        var rows = new List<Control>();
        foreach (var d in found)
        {
            var device = d;
            var linked = Host.Lights.Link($"{d.Provider}@{d.Address}") != null;
            var row = new ListRow(d.Name, d.Address == "lan" ? "On this network" : d.Address, linked ? "Linked" : null, UiTheme.Good,
                onPress: () => Pick(p, device), help: $"{d.Name}: link");
            list.AddChild(row);
            rows.Add(row);
        }
        Focus.Column([.. rows, .. manual]);
        if (rows.Count > 0)
        {
            _first = rows[0];
            rows[0].GrabFocus();
        }
    }

    /// <summary>A device was picked: pair the way its system needs.</summary>
    private void Pick(ILightProvider p, FoundDevice device)
    {
        switch (p.Pairing)
        {
            case PairKind.Button:
                App.Push(new LightsPairPage(p, device));
                break;
            case PairKind.Token:
                var address = HomeAssistantProvider.Normalize(device.Address);
                App.Push(new TextEntryPage("Home Assistant token", "", token =>
                {
                    App.Pop();
                    App.Push(new LightsPairPage(p, device with { Address = address, Id = token.Trim() }));
                }, p.PairHint + " Paste it here (or type it).", secret: true));
                break;
            default:
                App.Push(new LightsPairPage(p, device));
                break;
        }
    }

    public override void FocusDefault() => _first?.GrabFocus();
}

/// <summary>
/// Pairing: shows what to do on the device ("Press the round button on the bridge") with a
/// countdown, and asks the device every second and a half until it hands over a key.
/// Systems without pairing go straight through.
/// </summary>
public partial class LightsPairPage : Screen
{
    private readonly ILightProvider _provider;
    private readonly FoundDevice _device;
    private Label _status = null!;
    private Button? _cancel;
    private double _left = 30;
    private bool _busy;
    private bool _done;

    public LightsPairPage(ILightProvider provider, FoundDevice device)
    {
        _provider = provider;
        _device = device;
    }

    protected override void Build()
    {
        var center = new CenterContainer();
        AddChild(center);
        var col = Column(18);
        col.CustomMinimumSize = new Vector2(Mathf.Min(760, GetViewportRect().Size.X - 80), 0);
        center.AddChild(col);
        col.AddChild(UiTheme.Label($"Pairing {_device.Name}", Desktop ? UiTheme.TitleSize - 6 : UiTheme.TitleSize));
        if (_provider.Pairing == PairKind.Button)
        {
            col.AddChild(UiTheme.Label(_provider.PairHint, UiTheme.FontSize + 4, UiTheme.AccentText, wrap: true));
        }
        _status = UiTheme.Label("Connecting…", UiTheme.FontSize, UiTheme.Dim, wrap: true);
        col.AddChild(_status);
        _cancel = new ActionButton("Cancel", App.Pop, "Stop pairing.");
        col.AddChild(_cancel);
    }

    public override void _Process(double delta)
    {
        if (_done || _busy)
        {
            return;
        }
        _left -= delta;
        if (_left <= 0)
        {
            _done = true;
            _status.Text = "Didn't hear from it in time. Go back and try again.";
            return;
        }
        Try();
    }

    private async void Try()
    {
        _busy = true;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var link = await _provider.PairAsync(_device, cts.Token);
            if (!IsInstanceValid(this))
            {
                return;
            }
            _done = true;
            link = Host.Lights.Save(link);
            AppLog.Info($"lights: linked {link.Key}");
            SettingsScreen.NotifyLights();
            Feedback.Play(Cue.Success);
            App.Pop();
            App.Push(new LightTargetsPage(link.Key));
            return;
        }
        catch (PairPendingException)
        {
            if (IsInstanceValid(this))
            {
                _status.Text = $"Waiting… {Math.Ceiling(_left):0} s";
            }
        }
        catch (Exception e) when (e is LightsException or OperationCanceledException or HttpRequestException or System.Net.Sockets.SocketException)
        {
            if (IsInstanceValid(this))
            {
                _done = true;
                _status.Text = e.Message;
                Feedback.Play(Cue.Error);
            }
            return;
        }
        if (!IsInstanceValid(this))
        {
            return;
        }
        await ToSignal(GetTree().CreateTimer(1.5), SceneTreeTimer.SignalName.Timeout);
        _busy = false;
    }

    public override bool OnBack()
    {
        _done = true;
        return false;
    }

    public override void FocusDefault() => _cancel?.GrabFocus();
}

/// <summary>
/// One linked system: which rooms or lights Lightcone dims (toggles), Test lights, and Remove.
/// For Apple Home it's the two shortcuts to run instead.
/// </summary>
public partial class LightTargetsPage : Screen
{
    private readonly string _key;
    private Control? _first;
    private int _ask;

    public LightTargetsPage(string key) => _key = key;

    private static AppHost H => Main.Instance.Host!;

    protected override void Build()
    {
        var link = H.Lights.Link(_key);
        var col = Column(Desktop ? 10 : 14);
        AddChild(Scroller(col));
        if (link == null || H.Lights.Provider(link.Provider) is not { } provider)
        {
            col.AddChild(UiTheme.Label("This system isn't linked any more.", UiTheme.FontSize, UiTheme.Dim));
            return;
        }
        col.AddChild(UiTheme.Label($"{provider.Name}  ·  {(link.Name is { Length: > 0 } n ? n : link.Address)}", Desktop ? UiTheme.TitleSize - 6 : UiTheme.TitleSize));
        var status = UiTheme.Label("Loading rooms and lights…", UiTheme.SmallSize + 2, UiTheme.Dim, wrap: true);
        col.AddChild(status);
        var list = Column(Desktop ? 6 : 8);
        col.AddChild(list);
        var test = new ActionButton("Test lights", () => Test(link.Key, status), "Dims the chosen lights for a few seconds, then puts them back.");
        var remove = new ActionButton("Remove this system", () => App.Confirm($"Stop using {provider.Name} for Lights down?", "Remove", () =>
        {
            H.Lights.Remove(link.Key);
            SettingsScreen.NotifyLights();
            App.Pop();
        }), "Lightcone forgets it. You can link it again any time.");
        col.AddChild(test);
        col.AddChild(remove);
        _first = test;
        Focus.Column([test, remove]);
        Load(link, provider, status, list, [test, remove]);
    }

    private async void Load(LightLink link, ILightProvider provider, Label status, VBoxContainer list, List<Control> after)
    {
        var ask = ++_ask;
        IReadOnlyList<LightTarget> targets;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            targets = await provider.TargetsAsync(link, cts.Token);
        }
        catch (Exception e) when (e is LightsException or OperationCanceledException or HttpRequestException or System.Net.Sockets.SocketException)
        {
            if (IsInstanceValid(this))
            {
                status.Text = e.Message;
            }
            return;
        }
        if (!IsInstanceValid(this) || ask != _ask)
        {
            return;
        }
        var rows = new List<Control>();
        if (provider.Pairing == PairKind.Shortcuts)
        {
            status.Text = provider.PairHint;
            var names = targets.Select(t => (t.Id, t.Name)).Prepend(("", "None")).ToList();
            for (var i = 0; i < 2; i++)
            {
                var slot = i;
                var st = new Stepper(i == 0 ? "Dim with" : "Raise with", names, link.Targets.ElementAtOrDefault(i) ?? "",
                    i == 0 ? "The shortcut Lightcone runs as a film starts." : "The shortcut Lightcone runs over the credits or when you stop.") { Wrap = false };
                st.Changed += v =>
                {
                    var cur = H.Lights.Link(_key)!;
                    var t = new List<string> { cur.Targets.ElementAtOrDefault(0) ?? "", cur.Targets.ElementAtOrDefault(1) ?? "" };
                    t[slot] = v;
                    H.Lights.Save(cur with { Targets = t });
                    SettingsScreen.NotifyLights();
                };
                list.AddChild(st);
                rows.Add(st);
            }
        }
        else
        {
            status.Text = targets.Count == 0 ? "No rooms or lights found." : "Choose what dims with Lights down:";
            foreach (var t in targets)
            {
                var target = t;
                var on = link.Targets.Contains(t.Id);
                var toggle = Toggle.Create($"{t.Name}  ({t.Kind.ToLowerInvariant()})", on, v =>
                {
                    var cur = H.Lights.Link(_key)!;
                    var set = cur.Targets.ToList();
                    set.Remove(target.Id);
                    if (v)
                    {
                        set.Add(target.Id);
                    }
                    H.Lights.Save(cur with { Targets = set });
                    SettingsScreen.NotifyLights();
                }, $"Dim {t.Name} with Lights down.");
                list.AddChild(toggle);
                rows.Add(toggle);
            }
        }
        Focus.Column([.. rows, .. after]);
        if (rows.Count > 0)
        {
            _first = rows[0];
            rows[0].GrabFocus();
        }
    }

    private async void Test(string key, Label status)
    {
        if (H.Lights.Link(key) is not { } link)
        {
            return;
        }
        status.Text = "Dimming for a few seconds…";
        var error = await CinemaDirector.TestAsync(link);
        if (IsInstanceValid(this))
        {
            status.Text = error ?? "Done. The lights should be back how they were.";
            Feedback.Play(error == null ? Cue.Success : Cue.Error);
        }
    }

    public override void FocusDefault() => _first?.GrabFocus();
}
