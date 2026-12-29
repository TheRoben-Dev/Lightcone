using Godot;
using Lightcone.App.Ui;

namespace Lightcone.App.Desktop;

/// <summary>
/// Desktop mode's left column: wordmark, a search box, one entry per section and a switch back to
/// Controller mode. Mirrors the Controller header (same sections, same search), just laid out for a mouse.
/// </summary>
public partial class Sidebar : PanelContainer
{
    private readonly List<Button> _items = new();
    private readonly List<string> _names = new();
    private readonly LineEdit _search;
    private readonly Button _searchIcon;
    private readonly Label _mark;
    private readonly Button _pad;
    private readonly Button _collapse;
    private readonly MarginContainer _margin;
    private bool _compact;
    private Tween? _widthTween;

    /// <summary>Full width and the icons-only width (narrow windows, or collapsed by the user).</summary>
    public const float Wide = 256, Narrow = 72;

    public event Action<int>? Picked;
    public event Action<string>? Searched;
    public event Action? ControllerMode;
    public event Action? SearchOpen;
    public event Action? CollapseToggled;

    private static readonly Dictionary<string, string> Icons = new()
    {
        ["Home"] = "⌂", ["Movies"] = "▣", ["Shows"] = "▤", ["Music"] = "♫", ["Sources"] = "⛁", ["Settings"] = "⚙",
    };

    public Sidebar(string[] tabs)
    {
        CustomMinimumSize = new Vector2(Wide, 0);
        AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Panel.Darkened(0.25f), 0, 0));
        var margin = _margin = new MarginContainer();
        foreach (var (side, v) in new[] { ("left", 16), ("right", 16), ("top", 22), ("bottom", 16) })
        {
            margin.AddThemeConstantOverride($"margin_{side}", v);
        }
        AddChild(margin);
        ClipContents = true;
        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 6);
        margin.AddChild(col);

        var top = new HBoxContainer();
        col.AddChild(top);
        var mark = _mark = UiTheme.Label(UiTheme.Spec.Wordmark, 22, UiTheme.Nightgrid ? UiTheme.Text : UiTheme.AccentText);
        mark.CustomMinimumSize = new Vector2(0, 40);
        mark.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        mark.ClipText = true;
        Dossier.Wordmark(mark);
        top.AddChild(mark);
        _collapse = new Button { Text = "«", Flat = true, FocusMode = FocusModeEnum.None, TooltipText = "Collapse the sidebar", CustomMinimumSize = new Vector2(36, 36), MouseDefaultCursorShape = CursorShape.PointingHand };
        _collapse.AddThemeColorOverride("font_color", UiTheme.Dim);
        _collapse.Pressed += () => CollapseToggled?.Invoke();
        top.AddChild(_collapse);

        // Mouse and keyboard only: a controller searches with View (the search page has the on-screen keyboard).
        _search = new LineEdit { PlaceholderText = "Search  ( / )", ClearButtonEnabled = true, CustomMinimumSize = new Vector2(0, 40), FocusMode = FocusModeEnum.Click, VirtualKeyboardEnabled = false };
        _search.TextSubmitted += q =>
        {
            Searched?.Invoke(q.Trim());
            _search.ReleaseFocus();
        };
        col.AddChild(_search);
        _searchIcon = new Button { Text = "⌕", TooltipText = "Search (/)", Visible = false, CustomMinimumSize = new Vector2(0, 42), FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand };
        _searchIcon.AddThemeFontSizeOverride("font_size", 24);
        _searchIcon.AddThemeStyleboxOverride("normal", UiTheme.Box(Colors.Transparent, 0, 8));
        _searchIcon.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.PanelHi, 0, 8));
        _searchIcon.Pressed += () => SearchOpen?.Invoke();
        col.AddChild(_searchIcon);
        col.AddChild(new Control { CustomMinimumSize = new Vector2(0, 10) });

        for (var i = 0; i < tabs.Length; i++)
        {
            var index = i;
            var b = new Button
            {
                Text = $"{Icons.GetValueOrDefault(tabs[i], "•")}   {tabs[i]}",
                Alignment = HorizontalAlignment.Left,
                ToggleMode = true,
                CustomMinimumSize = new Vector2(0, 42),
                FocusMode = FocusModeEnum.All,
                TooltipText = $"{tabs[i]} (Ctrl+{i + 1})",
                ClipText = true,  // the sidebar's width decides, so it can glide narrow
                MouseDefaultCursorShape = CursorShape.PointingHand,
            };
            _names.Add(tabs[i]);
            b.AddThemeStyleboxOverride("normal", UiTheme.Box(Colors.Transparent, 0, 8));
            b.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.Accent with { A = 0.18f }, 0, 8));
            b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.PanelHi, 0, 8));
            b.AddThemeStyleboxOverride("hover_pressed", UiTheme.Box(UiTheme.Accent with { A = 0.25f }, 0, 8));
            b.AddThemeColorOverride("font_pressed_color", UiTheme.AccentText);
            b.AddThemeColorOverride("font_hover_pressed_color", UiTheme.AccentText);
            b.Pressed += () => Picked?.Invoke(index);
            _items.Add(b);
            col.AddChild(b);
        }

        col.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        col.AddChild(new DownloadIndicator(15));
        var pad = _pad = new Button { Text = "🎮  Controller mode", Alignment = HorizontalAlignment.Left, Flat = true, TooltipText = "Switch to the 10-foot layout (also in Settings → Layout)", ClipText = true };
        pad.AddThemeFontSizeOverride("font_size", UiTheme.SmallSize + 2);
        pad.Pressed += () => ControllerMode?.Invoke();
        col.AddChild(pad);
    }

    public bool Compact => _compact;

    /// <summary>Icons only (narrow window or collapsed), or the full sidebar. Glides between the two.</summary>
    public void SetCompact(bool compact, bool animate = true)
    {
        if (compact == _compact && CustomMinimumSize.X > 0)
        {
            return;
        }
        _compact = compact;
        for (var i = 0; i < _items.Count; i++)
        {
            var icon = Icons.GetValueOrDefault(_names[i], "•");
            _items[i].Text = compact ? icon : $"{icon}   {_names[i]}";
            _items[i].Alignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        }
        _search.Visible = !compact;
        _searchIcon.Visible = compact;
        _mark.Visible = !compact;
        _pad.Text = compact ? "🎮" : "🎮  Controller mode";
        _pad.Alignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        _collapse.Text = compact ? "»" : "«";
        _collapse.TooltipText = compact ? "Expand the sidebar" : "Collapse the sidebar";
        _collapse.SizeFlagsHorizontal = compact ? SizeFlags.ExpandFill : SizeFlags.ShrinkEnd;
        foreach (var side in new[] { "left", "right" })
        {
            _margin.AddThemeConstantOverride($"margin_{side}", compact ? 10 : 16);
        }
        var w = compact ? Narrow : Wide;
        _widthTween?.Kill();
        if (animate && Anim.Enabled && IsInsideTree())
        {
            _widthTween = CreateTween().SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
            _widthTween.TweenProperty(this, "custom_minimum_size:x", w, 0.2);
        }
        else
        {
            CustomMinimumSize = new Vector2(w, 0);
        }
    }

    /// <summary>Highlights the section shown now; <paramref name="atRoot"/> false while a page is open on top.</summary>
    public void SetCurrent(int index, bool atRoot)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            _items[i].SetPressedNoSignal(i == index);
            _items[i].Modulate = i == index && !atRoot ? new Color(1, 1, 1, 0.75f) : Colors.White;
        }
    }

    public void FocusSearch()
    {
        _search.GrabFocus();
        _search.SelectAll();
    }

    /// <summary>True while the search box has keyboard focus (so letters aren't treated as shortcuts).</summary>
    public bool Typing => _search.HasFocus();
}
