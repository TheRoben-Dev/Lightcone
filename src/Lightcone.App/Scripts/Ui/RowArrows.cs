using Godot;

namespace Lightcone.App.Ui;

/// <summary>
/// Desktop mode: a horizontal row under the mouse. ‹ and › buttons fade in at the ends while
/// there's more to see and glide the row about a screen's worth; the mouse wheel scrolls the page
/// (not the row) as everywhere else, Shift+wheel or a sideways trackpad swipe scrolls the row.
/// </summary>
public partial class RowArrows : Control
{
    private readonly ScrollContainer _scroll;
    private readonly Button _left;
    private readonly Button _right;
    private bool _hover;
    private Tween? _glide;

    public RowArrows(ScrollContainer scroll)
    {
        _scroll = scroll;
        MouseFilter = MouseFilterEnum.Ignore;
        ZIndex = 1;  // above the row's edge fade
        _left = Arrow("‹", -1);
        _right = Arrow("›", 1);
        AddChild(_left);
        AddChild(_right);
        scroll.GuiInput += OnScrollInput;
        Resized += Place;
    }

    private Button Arrow(string glyph, int dir)
    {
        var b = new Button
        {
            Text = glyph,
            FocusMode = FocusModeEnum.None,
            CustomMinimumSize = new Vector2(40, 64),
            Size = new Vector2(40, 64),
            MouseDefaultCursorShape = CursorShape.PointingHand,
            TooltipText = dir < 0 ? "Scroll back" : "Scroll on",
            Modulate = new Color(1, 1, 1, 0),
            Visible = false,
        };
        var bg = UiTheme.Panel with { A = 0.88f };
        b.AddThemeStyleboxOverride("normal", UiTheme.Box(bg, 1, 12, UiTheme.Line));
        b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.PanelHi, 1, 12, UiTheme.Accent));
        b.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.PanelHi.Darkened(0.1f), 1, 12, UiTheme.Accent));
        b.AddThemeFontSizeOverride("font_size", 34);
        b.AddThemeColorOverride("font_hover_color", UiTheme.AccentText);
        b.Pressed += () => Page(dir);
        return b;
    }

    private void Place()
    {
        var y = (Size.Y - 64) / 2 - 10;
        _left.Position = new Vector2(4, y);
        _right.Position = new Vector2(Size.X - 44, y);
    }

    private void Page(int dir)
    {
        var target = Math.Clamp(_scroll.ScrollHorizontal + dir * Math.Max(200, _scroll.Size.X * 0.8f), 0, MaxScroll);
        _glide?.Kill();
        if (!Anim.Enabled)
        {
            _scroll.ScrollHorizontal = (int)target;
            return;
        }
        _glide = _scroll.CreateTween().SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
        _glide.TweenProperty(_scroll, "scroll_horizontal", (int)target, 0.42);
    }

    private float MaxScroll => _scroll.GetChildCount() > 0 && _scroll.GetChild(0) is Control content ? Math.Max(0, content.Size.X - _scroll.Size.X) : 0;

    private void OnScrollInput(InputEvent e)
    {
        // Vertical wheel over a row scrolls the page, as on any website; Godot would scroll the row.
        if (e is InputEventMouseButton { Pressed: true, ShiftPressed: false } mb && mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {
            for (var n = _scroll.GetParent(); n != null; n = n.GetParent())
            {
                if (n is ScrollContainer page && page.VerticalScrollMode != ScrollContainer.ScrollMode.Disabled)
                {
                    var step = 90f * (mb.Factor > 0 ? mb.Factor : 1f);
                    page.ScrollVertical += (int)(mb.ButtonIndex == MouseButton.WheelDown ? step : -step);
                    break;
                }
            }
            _scroll.AcceptEvent();
        }
    }

    public override void _Process(double delta)
    {
        if (!UiLayout.Desktop)
        {
            return;
        }
        var max = MaxScroll;
        // Hovering: the pointer is over the row (polled: enter/exit events stop at the cards).
        _hover = GetParent() is Control row && row.IsVisibleInTree() && row.GetGlobalRect().HasPoint(row.GetGlobalMousePosition())
            && GetViewport().GuiGetHoveredControl() != null;
        Fade(_left, _hover && _scroll.ScrollHorizontal > 4, delta);
        Fade(_right, _hover && _scroll.ScrollHorizontal < max - 4, delta);
    }

    private static void Fade(Button b, bool show, double delta)
    {
        var a = Mathf.MoveToward(b.Modulate.A, show ? 1f : 0f, (float)delta / (show ? 0.15f : 0.1f));
        b.Modulate = b.Modulate with { A = Anim.Enabled ? a : show ? 1 : 0 };
        b.Visible = b.Modulate.A > 0.01f;
        b.MouseFilter = show ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
    }
}
