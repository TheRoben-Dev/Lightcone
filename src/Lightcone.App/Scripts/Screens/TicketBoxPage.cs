using Godot;
using Lightcone.App.Ui;
using Lightcone.Host.Cinema;

namespace Lightcone.App.Screens;

/// <summary>
/// The Ticket box: every finished movie as a stub, newest first, flipped through one at a time
/// (left / right or LB / RB, the mouse wheel or the arrow buttons). A opens the film's page.
/// Starts with stubs back-filled from what was already watched.
/// </summary>
public partial class TicketBoxPage : Screen
{
    private IReadOnlyList<Ticket> _tickets = [];
    private int _at;
    private Control _stage = null!;
    private Label _count = null!;
    private Flipper _flipper = null!;

    public override IEnumerable<(string Action, string Label)> Hints =>
        [(Pad.TabPrev, "Newer"), (Pad.TabNext, "Older"), (Pad.Accept, "Film details"), (Pad.Back, "Back")];

    private sealed partial class Flipper : Control
    {
        public Action<int>? Flip;
        public Action? Open;

        public Flipper()
        {
            FocusMode = FocusModeEnum.All;
            MouseFilter = MouseFilterEnum.Stop;
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e.IsActionPressed("ui_left") || e.IsActionPressed(Pad.TabPrev) || e is InputEventMouseButton { ButtonIndex: MouseButton.WheelUp, Pressed: true })
            {
                Flip?.Invoke(-1);
                AcceptEvent();
            }
            else if (e.IsActionPressed("ui_right") || e.IsActionPressed(Pad.TabNext) || e is InputEventMouseButton { ButtonIndex: MouseButton.WheelDown, Pressed: true })
            {
                Flip?.Invoke(1);
                AcceptEvent();
            }
            else if (e.IsActionPressed(Pad.Accept) && !e.IsEcho() || e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true, DoubleClick: true })
            {
                Open?.Invoke();
                AcceptEvent();
            }
        }
    }

    protected override void Build()
    {
        if (!Host.Tickets.Backfilled)
        {
            Host.Tickets.Backfill(Host.Library);
        }
        _tickets = Host.Tickets.All;
        var col = Column(Desktop ? 14 : 20);
        AddChild(col);
        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 16);
        col.AddChild(head);
        head.AddChild(UiTheme.Label("Ticket box", Desktop ? UiTheme.TitleSize - 6 : UiTheme.TitleSize, UiTheme.Text));
        _count = UiTheme.Label("", UiTheme.SmallSize + 2, UiTheme.Dim);
        _count.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        head.AddChild(_count);
        if (_tickets.Count == 0)
        {
            col.AddChild(UiTheme.Label("No stubs yet. Finish a movie and its ticket lands here, with your rating if you give one.",
                UiTheme.FontSize, UiTheme.Dim, wrap: true));
            _flipper = new Flipper();
            col.AddChild(_flipper);
            return;
        }
        var rated = _tickets.Where(t => t.Stars > 0).ToList();
        var genre = _tickets.Where(t => t.Genre != null).GroupBy(t => t.Genre).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
        var bits = new List<string> { _tickets.Count == 1 ? "1 stub" : $"{_tickets.Count} stubs" };
        if (rated.Count > 0)
        {
            bits.Add($"average {rated.Average(t => t.Stars):0.0} ★");
        }
        if (genre != null)
        {
            bits.Add($"mostly {genre.ToLowerInvariant()}");
        }
        _count.Text = string.Join("  ·  ", bits);

        _flipper = new Flipper { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, TicketStub.SizeFor(Desktop).Y + 80) };
        _flipper.Flip = Flip;
        _flipper.Open = OpenFilm;
        col.AddChild(_flipper);
        _stage = new Control { MouseFilter = MouseFilterEnum.Ignore };
        _stage.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _flipper.AddChild(_stage);
        _flipper.Resized += () => Show(0);

        var nav = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        nav.AddThemeConstantOverride("separation", 12);
        col.AddChild(nav);
        if (Desktop)
        {
            var prev = new ActionButton("◀  Newer", () => Flip(-1), "Newer stub (Left)") { FocusMode = FocusModeEnum.None };
            var open = new ActionButton("Film details", OpenFilm, "Open the film's page (Enter)") { FocusMode = FocusModeEnum.None };
            var next = new ActionButton("Older  ▶", () => Flip(1), "Older stub (Right)") { FocusMode = FocusModeEnum.None };
            nav.AddChild(prev);
            nav.AddChild(open);
            nav.AddChild(next);
        }
    }

    private void Flip(int dir)
    {
        var to = Math.Clamp(_at + dir, 0, _tickets.Count - 1);
        if (to == _at)
        {
            Feedback.Play(Cue.Error);
            return;
        }
        _at = to;
        Feedback.Play(Cue.Move);
        Show(dir);
    }

    /// <summary>The current stub in the middle, its neighbours peeking either side, sliding in from <paramref name="dir"/>.</summary>
    private void Show(int dir)
    {
        if (_stage == null || _tickets.Count == 0 || _flipper.Size.X <= 0)
        {
            return;
        }
        foreach (var c in _stage.GetChildren())
        {
            c.QueueFree();
        }
        var size = TicketStub.SizeFor(Desktop);
        var center = (_flipper.Size - size) / 2;
        for (var off = -1; off <= 1; off++)
        {
            var i = _at + off;
            if (i < 0 || i >= _tickets.Count)
            {
                continue;
            }
            var stub = new TicketStub(_tickets[i], Desktop);
            var scale = off == 0 ? 1f : 0.78f;
            stub.PivotOffset = size / 2;
            stub.Scale = new Vector2(scale, scale);
            stub.Modulate = new Color(1, 1, 1, off == 0 ? 1 : 0.35f);
            stub.RotationDegrees = off * 3;
            var target = center + new Vector2(off * size.X * 0.82f, off == 0 ? 0 : 18);
            stub.Position = target + (Anim.Enabled && dir != 0 ? new Vector2(dir * size.X * 0.35f, 0) : Vector2.Zero);
            if (off != 0)
            {
                _stage.AddChild(stub);
                _stage.MoveChild(stub, 0);
            }
            else
            {
                _stage.AddChild(stub);
            }
            if (Anim.Enabled && dir != 0)
            {
                stub.CreateTween().TweenProperty(stub, "position", target, 0.22).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            }
        }
        _count.Text = _count.Text.Split("  ·  #")[0] + $"  ·  #{_at + 1}";
    }

    private void OpenFilm()
    {
        if (_tickets.Count > 0 && Host.Library.Find(_tickets[_at].ItemId) is { } film)
        {
            App.Push(new DetailPage(film));
        }
        else
        {
            App.Toast("That film isn't in your library any more.");
        }
    }

    public override void FocusDefault() => _flipper.GrabFocus();
}
