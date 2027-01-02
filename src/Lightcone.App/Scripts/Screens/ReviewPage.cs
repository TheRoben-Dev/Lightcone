using Godot;
using Lightcone.App.Ui;
using Lightcone.Host;
using Lightcone.Host.Cinema;
using Lightcone.Host.Library;

namespace Lightcone.App.Screens;

/// <summary>
/// After a movie: its ticket stub prints, and (with the Review card on) five stars to rate it.
/// The rating goes onto the stub and to the server (Plex user rating, Jellyfin like / dislike).
/// Left / right or the mouse picks, A rates, B skips. Same page in both modes.
/// </summary>
public partial class ReviewPage : Screen
{
    private readonly MediaItem _item;
    private readonly Ticket? _ticket;
    private readonly bool _rate;
    private readonly List<Button> _stars = [];
    private TicketStub? _stub;
    private Control? _first;
    private int _shown;
    private bool _rated;

    public ReviewPage(MediaItem item, Ticket? ticket, bool rate)
    {
        _item = item;
        _ticket = ticket;
        _rate = rate;
        _shown = ticket?.Stars ?? 0;
    }

    public override IEnumerable<(string Action, string Label)> Hints =>
        _rate ? [(Pad.Accept, "Rate"), (Pad.Back, "Skip")] : [(Pad.Accept, "OK"), (Pad.Back, "Close")];

    protected override void Build()
    {
        var center = new CenterContainer();
        AddChild(center);
        var col = Column(Desktop ? 16 : 22);
        col.Alignment = BoxContainer.AlignmentMode.Center;
        center.AddChild(col);
        var head = UiTheme.Label(_rate ? "How was it?" : "Your ticket", Desktop ? UiTheme.TitleSize - 4 : UiTheme.TitleSize, UiTheme.Text);
        head.HorizontalAlignment = HorizontalAlignment.Center;
        col.AddChild(head);
        if (_ticket != null)
        {
            _stub = new TicketStub(_ticket, small: Desktop) { SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
            col.AddChild(_stub);
            Callable.From(() =>
            {
                if (IsInstanceValid(_stub))
                {
                    _stub.Print();
                }
            }).CallDeferred();
        }
        else
        {
            var t = UiTheme.Label(_item.Title, UiTheme.FontSize + 4, UiTheme.Dim);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            col.AddChild(t);
        }
        var buttons = new List<Control>();
        if (_rate)
        {
            var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            row.AddThemeConstantOverride("separation", Desktop ? 6 : 12);
            col.AddChild(row);
            for (var i = 1; i <= 5; i++)
            {
                var n = i;
                var b = new Button
                {
                    Text = "★",
                    Flat = true,
                    FocusMode = FocusModeEnum.All,
                    CustomMinimumSize = new Vector2(Desktop ? 56 : 72, Desktop ? 56 : 72),
                    TooltipText = n == 1 ? "1 star" : $"{n} stars",
                };
                b.AddThemeFontSizeOverride("font_size", Desktop ? 40 : 52);
                b.FocusEntered += () => Show(n);
                b.MouseEntered += () => Show(n);
                b.Pressed += () => Rate(n);
                row.AddChild(b);
                _stars.Add(b);
            }
            var words = UiTheme.Label("", UiTheme.SmallSize + 2, UiTheme.Dim);
            words.HorizontalAlignment = HorizontalAlignment.Center;
            words.Name = "Words";
            col.AddChild(words);
            row.MouseExited += () => Show(_shown);
            Focus.Row(_stars);
            buttons.AddRange(_stars);
        }
        var actions = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        actions.AddThemeConstantOverride("separation", 12);
        col.AddChild(actions);
        var box = new ActionButton("Open the Ticket box", () =>
        {
            App.Pop();
            App.Push(new TicketBoxPage());
        }, "Every film you've finished, as ticket stubs.");
        var skip = new ActionButton(_rate ? "Skip" : "Done", App.Pop, _rate ? "Don't rate it." : "Close.");
        if (_ticket != null)
        {
            actions.AddChild(box);
        }
        actions.AddChild(skip);
        var below = _ticket != null ? new List<Control> { box, skip } : [skip];
        Focus.Row(below);
        if (_stars.Count > 0)
        {
            Focus.Row(_stars, below: below[0]);
            foreach (var b in below)
            {
                b.FocusNeighborTop = b.GetPathTo(_stars[2]);
            }
        }
        _first = _stars.Count > 0 ? _stars[Math.Max(0, (_ticket?.Stars ?? 4) - 1)] : below[0];
        Show(_shown);
    }

    private static readonly string[] Words = ["", "Not for me", "It was OK", "Good", "Really good", "Loved it"];

    private void Show(int n)
    {
        if (_rated)
        {
            return;
        }
        for (var i = 0; i < _stars.Count; i++)
        {
            var on = i < n;
            _stars[i].AddThemeColorOverride("font_color", on ? UiTheme.Accent : UiTheme.Dim with { A = 0.5f });
            _stars[i].AddThemeColorOverride("font_focus_color", on ? UiTheme.Accent.Lightened(0.2f) : UiTheme.Dim);
            _stars[i].AddThemeColorOverride("font_hover_color", on ? UiTheme.Accent.Lightened(0.2f) : UiTheme.Dim);
        }
        if (FindChild("Words", true, false) is Label l)
        {
            l.Text = Words[Math.Clamp(n, 0, 5)];
        }
        _stub?.SetStars(n);
    }

    private void Rate(int stars)
    {
        if (_rated)
        {
            return;
        }
        _shown = stars;
        AppLog.Info($"review: {_item.Id} {stars}/5");
        Host.Tickets.Rate(_item.Id, stars);
        _ = Host.Library.RateAsync(_item, stars * 2);
        Feedback.Play(Cue.Success);
        App.Toast(stars == 1 ? "Rated 1 star" : $"Rated {stars} stars");
        if (_stub == null)
        {
            App.Pop();
            return;
        }
        // The usher tears the ticket, then the page closes.
        _rated = true;  // the stars stay lit while the ticket tears; further presses are ignored
        TicketTear.Play(_stub, () =>
        {
            if (IsInsideTree() && App.TopOrNull == this)
            {
                App.Pop();
            }
        });
    }

    public override void FocusDefault() => _first?.GrabFocus();
}
