using Godot;
using Lightcone.App.Playback;
using Lightcone.App.Screens;
using Lightcone.Host.Library;
using Lightcone.Playback;

namespace Lightcone.App.Ui;

/// <summary>
/// Quick actions for one title: play / resume, from the start, details, watched, watchlist, the
/// show of an episode. Desktop: right-click a tile (or its ⋯ button) for a menu at the pointer.
/// Controller: Start (Menu) on a focused tile opens the same actions as a card.
/// </summary>
public static class ItemMenu
{
    private static Main App => Main.Instance;

    public static List<(string Label, Action Action)> ActionsFor(MediaItem item)
    {
        var list = new List<(string, Action)>();
        var lib = App.Host?.Library;
        if (lib == null || item.Id == MediaRow.SeeAllId)
        {
            return list;
        }
        var playable = item.Kind is MediaKind.Movie or MediaKind.Episode or MediaKind.Track && !item.NotInLibrary;
        var progress = PosterTile.ProgressOf(lib, item);
        if (playable)
        {
            if (progress is > 0 && lib.PositionOf(item) is { } pos)
            {
                list.Add(($"▶  Resume from {MediaItem.FormatDuration(pos, true)}", () => MediaActions.Play(item)));
                list.Add(("↺  Play from the start", () => MediaActions.Play(item, fromStart: true)));
            }
            else
            {
                list.Add(("▶  Play", () => MediaActions.Play(item)));
            }
        }
        else if (item.Kind is MediaKind.Show or MediaKind.Album && !item.NotInLibrary)
        {
            list.Add(("▶  Play", () => MediaActions.PlayContainer(item)));
        }
        list.Add(("ⓘ  Details", () => App.Push(new DetailPage(item))));
        if (item.Kind == MediaKind.Episode && item.ParentId is { } showId && lib.Find(showId) is { } show)
        {
            list.Add(($"▤  Go to {show.Title}", () => App.Push(new DetailPage(show))));
        }
        if (!item.NotInLibrary && item.Kind is MediaKind.Movie or MediaKind.Episode or MediaKind.Show)
        {
            var watched = lib.IsWatched(item);
            list.Add((watched ? "○  Mark unwatched" : "✓  Mark watched", () =>
            {
                lib.SetWatched(item, !watched);
                App.Toast(watched ? $"{item.Title}: unwatched" : $"{item.Title}: watched");
                Refresh();
            }));
        }
        if (item.Kind is MediaKind.Movie or MediaKind.Show)
        {
            var on = lib.OnWatchlist(item);
            list.Add((on ? "－  Remove from watchlist" : "＋  Add to watchlist", () =>
            {
                lib.SetWatchlist(item, !on);
                App.Toast(on ? $"Removed {item.Title} from your watchlist" : $"Added {item.Title} to your watchlist");
                Refresh();
            }));
        }
        return list;
    }

    private static void Refresh()
    {
        if (App.TopOrNull is { } top && top is not PlayerScreen)
        {
            top.Refresh();
        }
        App.UpdateChrome();
    }

    /// <summary>Controller (and keyboard M): the actions as a card.</summary>
    public static bool ShowCard(MediaItem item)
    {
        var actions = ActionsFor(item);
        if (actions.Count == 0)
        {
            return false;
        }
        if (PlayerService.Instance.Active && App.TopOrNull is not PlayerScreen)
        {
            actions.Insert(0, ("♪  Now playing", App.ShowPlayer));
        }
        actions.Add(("Cancel", () => { }));
        App.Push(new ChoicePage(item.Title + (item.Subtitle != null ? "\n" + item.Subtitle : ""), [.. actions]));
        return true;
    }

    /// <summary>Desktop: a menu at the pointer.</summary>
    public static bool ShowAt(MediaItem item, Vector2 at)
    {
        var actions = ActionsFor(item);
        if (actions.Count == 0)
        {
            return false;
        }
        ContextMenu.Show(item.Title, actions, at);
        return true;
    }
}

/// <summary>
/// A small menu that opens at the pointer (Desktop mode): fades and grows in from the click,
/// closes on a pick, a click outside, Esc or right-click elsewhere. Keyboard: ↑ ↓ Enter.
/// </summary>
public partial class ContextMenu : Control
{
    private static ContextMenu? _open;
    private readonly PanelContainer _panel;
    private Control? _restoreFocus;

    public static bool IsOpen => _open != null && IsInstanceValid(_open);

    public static void CloseAny() => _open?.Close();

    private ContextMenu(string title, List<(string Label, Action Action)> actions)
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;  // a click outside closes it (and does nothing else)
        _panel = new PanelContainer();
        var box = UiTheme.Box(UiTheme.Panel.Lightened(0.04f), 1, 12, UiTheme.Line);
        box.ShadowColor = new Color(0, 0, 0, 0.45f);
        box.ShadowSize = 18;
        if (UiTheme.Dossier)
        {
            box.ShadowSize = 0;  // hairlines and crosshairs instead of shadows
        }
        box.ShadowOffset = new Vector2(0, 6);
        box.ContentMarginLeft = box.ContentMarginRight = 6;
        box.ContentMarginTop = box.ContentMarginBottom = 6;
        _panel.AddThemeStyleboxOverride("panel", box);
        CornerMarks.On(_panel);
        AddChild(_panel);
        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 2);
        _panel.AddChild(col);
        var head = UiTheme.Label(title, UiTheme.SmallSize, UiTheme.Dim);
        head.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        head.CustomMinimumSize = new Vector2(220, 0);
        var headPad = new MarginContainer();
        headPad.AddThemeConstantOverride("margin_left", 10);
        headPad.AddThemeConstantOverride("margin_right", 10);
        headPad.AddThemeConstantOverride("margin_top", 4);
        headPad.AddThemeConstantOverride("margin_bottom", 4);
        headPad.AddChild(head);
        col.AddChild(headPad);
        var buttons = new List<Control>();
        foreach (var (label, action) in actions)
        {
            var a = action;
            var b = new Button
            {
                Text = label,
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(240, 36),
                FocusMode = FocusModeEnum.All,
                MouseDefaultCursorShape = CursorShape.PointingHand,
            };
            b.AddThemeFontSizeOverride("font_size", UiTheme.SmallSize + 2);
            b.AddThemeStyleboxOverride("normal", UiTheme.Box(Colors.Transparent, 0, 8));
            b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Accent with { A = 0.18f }, 0, 8));
            b.AddThemeStyleboxOverride("focus", UiTheme.Box(UiTheme.Accent with { A = 0.18f }, 0, 8));
            b.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.Accent with { A = 0.3f }, 0, 8));
            b.AddThemeColorOverride("font_hover_color", UiTheme.AccentText);
            b.AddThemeColorOverride("font_focus_color", UiTheme.AccentText);
            b.MouseEntered += () => b.GrabFocus();
            b.Pressed += () =>
            {
                Close();
                Callable.From(a).CallDeferred();
            };
            col.AddChild(b);
            buttons.Add(b);
        }
        _buttons = buttons;
    }

    private readonly List<Control> _buttons;

    // Focus paths need the buttons in the tree.
    public override void _Ready() => Focus.Column(_buttons);

    public static void Show(string title, List<(string Label, Action Action)> actions, Vector2 at)
    {
        CloseAny();
        var m = new ContextMenu(title, actions);
        _open = m;
        Main.Instance.AddPopup(m);
        m._restoreFocus = m.GetViewport().GuiGetFocusOwner();
        Callable.From(() => m.Place(at)).CallDeferred();
    }

    private void Place(Vector2 at)
    {
        if (!IsInstanceValid(this))
        {
            return;
        }
        var size = _panel.GetCombinedMinimumSize();
        var view = GetViewportRect().Size;
        // Opens to the bottom-right of the pointer, flipping where it would leave the window.
        var pos = new Vector2(at.X + size.X > view.X - 8 ? at.X - size.X : at.X, at.Y + size.Y > view.Y - 8 ? at.Y - size.Y : at.Y);
        pos = pos.Clamp(new Vector2(8, 8), (view - size - new Vector2(8, 8)).Max(new Vector2(8, 8)));
        _panel.Position = pos;
        _panel.Size = size;
        _panel.PivotOffset = new Vector2(at.X < pos.X + size.X / 2 ? 0 : size.X, at.Y < pos.Y + size.Y / 2 ? 0 : size.Y);
        if (Anim.Enabled)
        {
            _panel.Modulate = new Color(1, 1, 1, 0);
            _panel.Scale = new Vector2(0.94f, 0.94f);
            var t = CreateTween().SetParallel().SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
            t.TweenProperty(_panel, "modulate:a", 1f, 0.12);
            t.TweenProperty(_panel, "scale", Vector2.One, 0.16);
        }
        // Keyboard users get the first entry; the mouse just hovers.
        _panel.GetChild(0).GetChildren().OfType<Button>().FirstOrDefault()?.GrabFocus();
    }

    public void Close()
    {
        if (_open == this)
        {
            _open = null;
        }
        if (!IsInstanceValid(this) || IsQueuedForDeletion())
        {
            return;
        }
        if (_restoreFocus != null && IsInstanceValid(_restoreFocus) && _restoreFocus.IsVisibleInTree())
        {
            _restoreFocus.GrabFocus();
        }
        MouseFilter = MouseFilterEnum.Ignore;
        if (!Anim.Enabled)
        {
            QueueFree();
            return;
        }
        var t = CreateTween().SetParallel().SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Cubic);
        t.TweenProperty(_panel, "modulate:a", 0f, 0.09);
        t.TweenProperty(_panel, "scale", new Vector2(0.97f, 0.97f), 0.09);
        t.Chain().TweenCallback(Callable.From(QueueFree));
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
        if (e.IsActionPressed("ui_cancel") || e.IsActionPressed(Pad.Back) || e is InputEventKey { Keycode: Key.Escape, Pressed: true })
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }
}
