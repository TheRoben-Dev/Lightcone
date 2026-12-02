using Godot;
using Lightcone.App.Ui;

namespace Lightcone.App.Desktop;

/// <summary>The keyboard and mouse cheat sheet (? or the top bar's ? button); Esc, ? or a click closes it.</summary>
public partial class ShortcutSheet : Control
{
    private static ShortcutSheet? _open;

    private static readonly (string Title, (string Keys, string What)[] Rows)[] Groups =
    [
        ("Anywhere", [
            ("Ctrl+1 … Ctrl+6", "Home, Movies, Shows, Music, Sources, Settings"),
            ("/  or  Ctrl+F", "Search"),
            ("Esc, Backspace, Alt+←, mouse back", "Back"),
            ("Enter  or  double-click", "Open / play"),
            ("Right-click  or  M", "Quick actions for a title"),
            ("F11  or  Alt+Enter", "Full screen"),
            ("Ctrl +  /  Ctrl −  /  Ctrl 0", "Interface size (0 = automatic)"),
            ("Ctrl + mouse wheel", "Poster size in grids"),
            ("Shift + wheel", "Scroll a row sideways"),
            ("?", "This sheet"),
        ]),
        ("Player", [
            ("Space  or  click", "Play / pause"),
            ("←  →   J  L", "Seek back / forward (hold to go faster)"),
            ("↑  ↓   Page Up / Down", "Chapters"),
            ("Mouse wheel", "Volume"),
            ("A", "Audio, subtitles and more"),
            ("S", "Subtitles"),
            ("F  or  double-click", "Full screen"),
            ("Esc", "Stop and leave"),
        ]),
    ];

    public static void Toggle()
    {
        if (_open != null && IsInstanceValid(_open))
        {
            _open.Close();
            return;
        }
        _open = new ShortcutSheet();
        Main.Instance.AddPopup(_open);
    }

    private readonly PanelContainer _card;

    private ShortcutSheet()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.45f), MouseFilter = MouseFilterEnum.Ignore };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(center);
        _card = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        var box = UiTheme.Box(UiTheme.Panel, 1, 16, UiTheme.Line);
        box.ContentMarginLeft = box.ContentMarginRight = 28;
        box.ContentMarginTop = box.ContentMarginBottom = 22;
        box.ShadowColor = new Color(0, 0, 0, 0.5f);
        box.ShadowSize = 24;
        if (UiTheme.Dossier)
        {
            box.ShadowSize = 0;  // hairlines and crosshairs instead of shadows
        }
        _card.AddThemeStyleboxOverride("panel", box);
        CornerMarks.On(_card);
        center.AddChild(_card);
        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 14);
        _card.AddChild(col);
        col.AddChild(UiTheme.Label("Keyboard and mouse", UiTheme.FontSize + 6, UiTheme.Text));
        var cols = new HBoxContainer();
        cols.AddThemeConstantOverride("separation", 40);
        col.AddChild(cols);
        foreach (var (title, rows) in Groups)
        {
            var g = new VBoxContainer();
            g.AddThemeConstantOverride("separation", 6);
            g.AddChild(UiTheme.Label(UiTheme.Mono ? Loc.Upper(title) : title, UiTheme.SmallSize + 1, UiTheme.AccentText));
            var grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 18);
            grid.AddThemeConstantOverride("v_separation", 6);
            foreach (var (keys, what) in rows)
            {
                grid.AddChild(UiTheme.Label(keys, UiTheme.SmallSize + 1, UiTheme.Text));
                grid.AddChild(UiTheme.Label(what, UiTheme.SmallSize + 1, UiTheme.Dim));
            }
            g.AddChild(grid);
            cols.AddChild(g);
        }
        col.AddChild(UiTheme.Label("With a controller: A select, B back, bumpers switch sections, Start quick actions, View search.", UiTheme.SmallSize, UiTheme.Dim));
        if (Anim.Enabled)
        {
            Modulate = new Color(1, 1, 1, 0);
            _card.Scale = new Vector2(0.97f, 0.97f);
            _card.Resized += () => _card.PivotOffset = _card.Size / 2;
            var t = CreateTween().SetParallel().SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
            t.TweenProperty(this, "modulate:a", 1f, Anim.Normal);
            t.TweenProperty(_card, "scale", Vector2.One, Anim.Slow);
        }
    }

    public void Close()
    {
        if (_open == this)
        {
            _open = null;
        }
        MouseFilter = MouseFilterEnum.Ignore;
        if (!Anim.Enabled)
        {
            QueueFree();
            return;
        }
        var t = CreateTween().SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Cubic);
        t.TweenProperty(this, "modulate:a", 0f, Anim.Fast);
        t.TweenCallback(Callable.From(QueueFree));
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true })
        {
            Close();
            AcceptEvent();
        }
    }

    public override void _Input(InputEvent e)
    {
        if (_open != this)
        {
            return;
        }
        if (e is InputEventKey { Pressed: true, Echo: false } k && (k.Keycode is Key.Escape or Key.Question || k.Unicode == '?')
            || e.IsActionPressed(Pad.Back))
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }
}
