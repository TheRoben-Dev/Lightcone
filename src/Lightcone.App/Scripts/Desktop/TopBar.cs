using Godot;
using Lightcone.App.Screens;
using Lightcone.App.Ui;

namespace Lightcone.App.Desktop;

/// <summary>
/// Desktop mode's bar above the page: a back button, the breadcrumb of open pages (click one to
/// go back to it), and on the right full screen and the keyboard shortcut sheet. Controller mode
/// reaches the same with B, the hint bar and Settings → Layout.
/// </summary>
public partial class TopBar : PanelContainer
{
    private readonly Button _back;
    private readonly HBoxContainer _crumbs;
    private readonly Button _full;

    public event Action? Back;
    public event Action<int>? PopTo;

    public TopBar()
    {
        CustomMinimumSize = new Vector2(0, 52);
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        var margin = new MarginContainer();
        foreach (var (side, v) in new[] { ("left", 18), ("right", 16), ("top", 10), ("bottom", 2) })
        {
            margin.AddThemeConstantOverride($"margin_{side}", v);
        }
        AddChild(margin);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        margin.AddChild(row);
        _back = Icon("‹", "Back (Esc, Alt+←, mouse back button)", () => Back?.Invoke());
        _back.AddThemeFontSizeOverride("font_size", 30);
        row.AddChild(_back);
        _crumbs = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Begin };
        _crumbs.AddThemeConstantOverride("separation", 4);
        row.AddChild(_crumbs);
        if (UiTheme.Dossier)
        {
            row.AddChild(new Telemetry());
        }
        row.AddChild(Icon("?", "Keyboard shortcuts (?)", ShortcutSheet.Toggle));
        _full = Icon("⛶", "Full screen (F11)", () => DesktopWindow.ToggleFullscreen(GetWindow()));
        row.AddChild(_full);
    }

    private static Button Icon(string glyph, string tip, Action a)
    {
        var b = new Button
        {
            Text = glyph,
            TooltipText = tip,
            FocusMode = FocusModeEnum.None,
            CustomMinimumSize = new Vector2(38, 38),
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        b.AddThemeStyleboxOverride("normal", UiTheme.Box(Colors.Transparent, 0, 10));
        b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.PanelHi, 0, 10));
        b.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.Accent with { A = 0.25f }, 0, 10));
        b.AddThemeStyleboxOverride("disabled", UiTheme.Box(Colors.Transparent, 0, 10));
        b.AddThemeColorOverride("font_color", UiTheme.Dim);
        b.AddThemeColorOverride("font_hover_color", UiTheme.AccentText);
        b.AddThemeColorOverride("font_disabled_color", UiTheme.Dim with { A = 0.3f });
        b.Pressed += a;
        return b;
    }

    /// <summary>Shows the open pages: root section first, then each page on top (dialogs left out).</summary>
    public void SetStack(IReadOnlyList<Screen> stack, string root)
    {
        foreach (var c in _crumbs.GetChildren())
        {
            _crumbs.RemoveChild(c);
            c.QueueFree();
        }
        var pages = new List<(int Index, string Name)>();
        for (var i = 0; i < stack.Count; i++)
        {
            if (!stack[i].IsOverlay && !stack[i].FullScreen)
            {
                pages.Add((i, i == 0 ? root : stack[i].Crumb));
            }
        }
        _back.Disabled = stack.Count <= 1;
        _back.MouseDefaultCursorShape = _back.Disabled ? CursorShape.Arrow : CursorShape.PointingHand;
        for (var p = 0; p < pages.Count; p++)
        {
            var (index, name) = pages[p];
            var last = p == pages.Count - 1;
            if (p > 0)
            {
                _crumbs.AddChild(UiTheme.Label("›", UiTheme.FontSize, UiTheme.Dim));
            }
            var b = new Button
            {
                Text = name,
                Flat = true,
                FocusMode = FocusModeEnum.None,
                Disabled = last,
                TooltipText = last ? "" : $"Back to {name}",
                // Long titles shorten (…) rather than push the bar wider than the window.
                ClipText = name.Length > 32,
                TextOverrunBehavior = name.Length > 32 ? TextServer.OverrunBehavior.TrimEllipsis : TextServer.OverrunBehavior.NoTrimming,
                CustomMinimumSize = name.Length > 32 ? new Vector2(300, 0) : Vector2.Zero,
                MouseDefaultCursorShape = last ? CursorShape.Arrow : CursorShape.PointingHand,
            };
            b.AddThemeFontSizeOverride("font_size", last ? UiTheme.FontSize + 2 : UiTheme.FontSize);
            b.AddThemeColorOverride("font_disabled_color", UiTheme.Text);
            b.AddThemeColorOverride("font_color", UiTheme.Dim);
            b.AddThemeColorOverride("font_hover_color", UiTheme.AccentText);
            b.AddThemeStyleboxOverride("normal", UiTheme.Box(Colors.Transparent, 0, 8));
            b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.PanelHi with { A = 0.6f }, 0, 8));
            b.AddThemeStyleboxOverride("disabled", UiTheme.Box(Colors.Transparent, 0, 8));
            var to = index;
            b.Pressed += () => PopTo?.Invoke(to);
            _crumbs.AddChild(b);
        }
        _full.Text = DesktopWindow.IsFullscreen(GetWindow()) ? "⤢" : "⛶";
    }
}
