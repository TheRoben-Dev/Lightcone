using Godot;
using Lightcone.Host.Cinema;
using Lightcone.Host.Library;

namespace Lightcone.App.Ui;

/// <summary>
/// "Feature presentation": the card between the pre-show and the film. Black, a thin marquee of
/// bulbs chasing round it in the theme's accent, the words, the film's title, then the intro.
/// </summary>
public partial class FeatureCard : Control
{
    private double _t;
    private readonly Label _title;

    public FeatureCard()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Visible = false;
        var col = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        col.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        col.AddThemeConstantOverride("separation", 18);
        AddChild(col);
        var small = UiTheme.Label("OUR", UiTheme.SmallSize + 2, UiTheme.AccentText);
        small.HorizontalAlignment = HorizontalAlignment.Center;
        col.AddChild(small);
        var big = UiTheme.Label("FEATURE PRESENTATION", UiTheme.TitleSize + 14, Colors.White);
        big.HorizontalAlignment = HorizontalAlignment.Center;
        col.AddChild(big);
        _title = UiTheme.Label("", UiTheme.FontSize + 2, new Color(1, 1, 1, 0.7f));
        _title.HorizontalAlignment = HorizontalAlignment.Center;
        _title.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        col.AddChild(_title);
        VisibilityChanged += () =>
        {
            _t = 0;
            _title.Text = Playback.PreShow.Feature?.Title ?? "";
        };
    }

    public override void _Process(double delta)
    {
        if (Visible)
        {
            _t += delta;
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), Colors.Black);
        // A frame of bulbs a third of the way in, chasing.
        var inset = new Vector2(Size.X * 0.16f, Size.Y * 0.26f);
        var r = new Rect2(inset, Size - inset * 2);
        var step = 26f;
        var perimeter = 2 * (r.Size.X + r.Size.Y);
        var n = (int)(perimeter / step);
        var fadeIn = Mathf.Clamp((float)_t * 2, 0, 1);
        for (var i = 0; i < n; i++)
        {
            var d = i * perimeter / n;
            Vector2 p;
            if (d < r.Size.X)
            {
                p = r.Position + new Vector2(d, 0);
            }
            else if (d < r.Size.X + r.Size.Y)
            {
                p = r.Position + new Vector2(r.Size.X, d - r.Size.X);
            }
            else if (d < 2 * r.Size.X + r.Size.Y)
            {
                p = r.End - new Vector2(d - r.Size.X - r.Size.Y, 0);
            }
            else
            {
                p = r.Position + new Vector2(0, r.Size.Y - (d - 2 * r.Size.X - r.Size.Y));
            }
            var lit = Anim.Enabled ? (i + (int)(_t * 8)) % 3 == 0 : true;
            var c = lit ? UiTheme.Accent.Lightened(0.3f) : UiTheme.Accent.Darkened(0.55f);
            DrawCircle(p, lit ? 4.5f : 3.5f, c with { A = fadeIn });
            if (lit)
            {
                DrawCircle(p, 10, c with { A = 0.12f * fadeIn });
            }
        }
    }
}

/// <summary>
/// A printed ticket stub: poster on the left, a perforated tear line, then the cinema's name,
/// the title, date, runtime, seat, admission number and stars, in the current theme's colours
/// on a paper-like card. <see cref="Print"/> slides it out of a slot like a ticket printer.
/// </summary>
public partial class TicketStub : Control
{
    public Ticket Ticket { get; private set; }
    private readonly PosterArt _poster;
    private readonly bool _small;

    public bool Small => _small;
    private float _printed = 1;
    private float _stamp;      // 0..1: the "ADMITTED" stamp landing

    public static Vector2 SizeFor(bool small) => small ? new Vector2(520, 200) : new Vector2(760, 290);

    public TicketStub(Ticket ticket, bool small = false)
    {
        Ticket = ticket;
        _small = small;
        CustomMinimumSize = SizeFor(small);
        MouseFilter = MouseFilterEnum.Ignore;
        var size = SizeFor(small);
        var ph = size.Y - 28;
        _poster = new PosterArt(new MediaItem
        {
            Id = "ticket:" + ticket.ItemId,
            Title = ticket.Title,
            Kind = MediaKind.Movie,
            PosterUrl = ticket.PosterUrl,
            SourceId = "ticket",
            SourceName = "",
        }, new Vector2(ph * 2 / 3f, ph), null, 6, showTitle: false)
        {
            Position = new Vector2(14, 14),
        };
        AddChild(_poster);
    }

    public void SetStars(int stars)
    {
        Ticket = Ticket with { Stars = stars };
        QueueRedraw();
    }

    /// <summary>Slides the stub up out of the "printer" over <paramref name="seconds"/>.</summary>
    public void Print(double seconds = 1.2)
    {
        if (!Anim.Enabled)
        {
            return;
        }
        _printed = 0;
        var tween = CreateTween();
        tween.TweenMethod(Callable.From<float>(v =>
        {
            _printed = v;
            ClipContents = v < 1;
            QueueRedraw();
        }), 0f, 1f, seconds).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
    }

    public override void _Draw()
    {
        var off = (1 - _printed) * Size.Y;
        var rect = new Rect2(0, off, Size.X, Size.Y);
        var paper = PaperColor;
        var ink = new Color(0.16f, 0.12f, 0.1f);
        var accent = UiTheme.Accent;
        // The paper in two halves, with real notches cut out at both ends of the tear line
        // (see-through to whatever is behind the stub), and the perforation.
        var tear = Size.Y * 2 / 3f + 28;
        var keep = Piece(rect, tear, 10, 10, left: false);
        DrawColoredPolygon(keep, paper);
        DrawPolyline([.. keep, keep[0]], paper, 1, true);  // smooths the edge
        var stub = Piece(rect, tear, 10, 10, left: true);
        DrawColoredPolygon(stub, paper);
        DrawPolyline([.. stub, stub[0]], paper, 1, true);
        _poster.Position = new Vector2(14, 14 + off);
        for (var py = 16f; py < Size.Y - 12; py += 12)
        {
            DrawLine(new Vector2(tear, off + py), new Vector2(tear, off + py + 6), ink with { A = 0.35f }, 2);
        }
        var font = UiTheme.CurrentFont;
        var x = tear + 22;
        var w = Size.X - x - 18;
        var fs = _small ? 0.72f : 1f;
        int S(int v) => Math.Max(9, (int)(v * fs));
        var y0 = off + S(36);
        DrawString(font, new Vector2(x, y0), "LIGHTCONE CINEMA  ·  ADMIT ONE", HorizontalAlignment.Left, w, S(14), accent.Darkened(0.2f));
        DrawLine(new Vector2(x, y0 + S(10)), new Vector2(x + w, y0 + S(10)), accent with { A = 0.6f }, 2);
        var title = Ticket.Title + (Ticket.Year is { } yr ? $" ({yr})" : "");
        DrawMultilineString(font, new Vector2(x, y0 + S(46)), title, HorizontalAlignment.Left, w, S(30), 2, ink);
        var lines = TitleLines(font, title, w, S(30));
        var y = y0 + S(46) + (lines - 1) * S(34) + S(34);
        var when = Ticket.When.ToLocalTime();
        var runtime = Ticket.Runtime is { } r and > 0 ? $"  ·  {MediaItem.FormatDuration(r)}" : "";
        DrawString(font, new Vector2(x, y), $"{when:ddd d MMM yyyy}  ·  {when:HH:mm}{runtime}", HorizontalAlignment.Left, w, S(17), ink with { A = 0.8f });
        y += S(28);
        DrawString(font, new Vector2(x, y), Ticket.Seat.ToUpperInvariant(), HorizontalAlignment.Left, w, S(17), ink);
        y += S(36);
        for (var i = 0; i < 5; i++)
        {
            DrawStar(new Vector2(x + S(12) + i * S(30), y - S(6)), S(11), i < Ticket.Stars ? accent : ink with { A = 0.18f });
        }
        var no = $"No. {Ticket.Number:000000}";
        var nw = font.GetStringSize(no, HorizontalAlignment.Left, -1, S(14)).X;
        DrawString(font, new Vector2(Size.X - 18 - nw, off + Size.Y - S(18)), no, HorizontalAlignment.Left, -1, S(14), ink with { A = 0.55f });
        if (_stamp > 0)
        {
            // "ADMITTED", stamped in the accent ink: lands big and settles.
            const string word = "ADMITTED";
            var size = S(30);
            var tw = font.GetStringSize(word, HorizontalAlignment.Left, -1, size).X;
            var scale = 1 + (1 - _stamp) * 0.8f;
            var at = new Vector2(Size.X - S(40) - tw / 2, off + Size.Y * 0.62f);
            DrawSetTransform(at, -0.14f, new Vector2(scale, scale));
            var stampInk = accent.Darkened(0.1f) with { A = 0.85f * _stamp };
            var frame = new StyleBoxFlat { BgColor = Colors.Transparent, BorderColor = stampInk, AntiAliasing = true };
            frame.SetBorderWidthAll(3);
            frame.SetCornerRadiusAll(6);
            DrawStyleBox(frame, new Rect2(-tw / 2 - 12, -size * 0.95f, tw + 24, size * 1.35f));
            DrawString(font, new Vector2(-tw / 2, 0), word, HorizontalAlignment.Left, -1, size, stampInk);
            DrawSetTransform(Vector2.Zero);
        }
    }

    /// <summary>How far the "ADMITTED" stamp has landed (0 none, 1 settled).</summary>
    public void SetStamp(float v)
    {
        _stamp = v;
        QueueRedraw();
    }

    /// <summary>Where the tear line is, as a fraction of the width.</summary>
    public float TearU => (Size.Y * 2 / 3f + 28) / Size.X;

    /// <summary>The paper's colour in the current theme (the back of the ticket).</summary>
    public static Color PaperColor => UiTheme.Spec.Light ? UiTheme.Panel.Lightened(0.15f) : new Color(0.96f, 0.92f, 0.84f);

    /// <summary>
    /// One half of the ticket, split at x = <paramref name="tearX"/>: rounded outer corners and a
    /// quarter-circle bite at each end of the tear line, so the two halves together show the
    /// notches as real cut-outs.
    /// </summary>
    internal static Vector2[] Piece(Rect2 r, float tearX, float radius, float notch, bool left)
    {
        var pts = new List<Vector2>();
        void Arc(Vector2 c, float rad, float from, float to, int steps)
        {
            for (var i = 0; i <= steps; i++)
            {
                var a = Mathf.Lerp(from, to, i / (float)steps);
                pts.Add(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rad);
            }
        }
        var (l, t, rt, b) = (r.Position.X, r.Position.Y, r.End.X, r.End.Y);
        var x = l + tearX;
        if (left)
        {
            Arc(new Vector2(l + radius, t + radius), radius, Mathf.Pi, Mathf.Pi * 1.5f, 6);
            Arc(new Vector2(x, t), notch, Mathf.Pi, Mathf.Pi * 0.5f, 6);
            Arc(new Vector2(x, b), notch, -Mathf.Pi * 0.5f, -Mathf.Pi, 6);
            Arc(new Vector2(l + radius, b - radius), radius, Mathf.Pi * 0.5f, Mathf.Pi, 6);
        }
        else
        {
            Arc(new Vector2(x, t), notch, Mathf.Pi * 0.5f, 0, 6);
            Arc(new Vector2(rt - radius, t + radius), radius, Mathf.Pi * 1.5f, Mathf.Tau, 6);
            Arc(new Vector2(rt - radius, b - radius), radius, 0, Mathf.Pi * 0.5f, 6);
            Arc(new Vector2(x, b), notch, 0, -Mathf.Pi * 0.5f, 6);
        }
        return [.. pts];
    }

    private static int TitleLines(Font font, string text, float width, int size) =>
        font.GetMultilineStringSize(text, HorizontalAlignment.Left, width, size, 2).Y > size * 1.6f ? 2 : 1;

    private void DrawStar(Vector2 c, float r, Color color)
    {
        var pts = new Vector2[10];
        for (var i = 0; i < 10; i++)
        {
            var a = -Mathf.Pi / 2 + i * Mathf.Pi / 5;
            var rr = i % 2 == 0 ? r : r * 0.45f;
            pts[i] = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rr;
        }
        DrawColoredPolygon(pts, color);
    }
}

/// <summary>
/// The generated poster of a festival night: theme colours, a projector beam, a label for the
/// kind ("Retrospective", "World cinema"), the programme's name large, laurels, and a strip of
/// film with the number of films. Drawn, not downloaded, so it fits every theme.
/// </summary>
public static class FestivalPoster
{
    public static void Draw(CanvasItem ci, Vector2 size, MediaItem item, float radius)
    {
        var kind = MediaLibrary.FestivalKind(item.Id);
        var baseColor = UiTheme.TileColor(item.Title).Lerp(UiTheme.Accent, 0.35f).Darkened(0.55f);
        var box = new StyleBoxFlat { BgColor = baseColor };
        box.SetCornerRadiusAll((int)radius);
        ci.DrawStyleBox(box, new Rect2(Vector2.Zero, size));
        var accent = UiTheme.Accent.Lightened(0.25f);
        // Decades get a sunburst, the rest a projector beam from the top corner.
        if (kind == "decade")
        {
            var c = new Vector2(size.X / 2, size.Y * 0.62f);
            for (var i = 0; i < 18; i += 2)
            {
                var a0 = Mathf.Pi + i * Mathf.Pi / 18;
                var a1 = Mathf.Pi + (i + 1) * Mathf.Pi / 18;
                var len = size.Length();
                ci.DrawColoredPolygon([c, c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * len, c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * len], accent with { A = 0.08f });
            }
        }
        else
        {
            var beam = new Color(1, 0.95f, 0.8f, 0.13f);
            ci.DrawPolygon([new Vector2(size.X * 0.95f, 0), new Vector2(size.X, 0), new Vector2(size.X * 0.35f, size.Y), new Vector2(-size.X * 0.2f, size.Y)],
                [beam, beam, beam with { A = 0 }, beam with { A = 0 }]);
        }
        var font = UiTheme.CurrentFont;
        var label = kind switch { "director" => "RETROSPECTIVE", "country" => "WORLD CINEMA", "decade" => "THROWBACK NIGHT", _ => "FESTIVAL NIGHT" };
        var ls = Mathf.Clamp((int)(size.X * 0.07f), 9, 18);
        var lw = font.GetStringSize(label, HorizontalAlignment.Left, -1, ls).X;
        ci.DrawString(font, new Vector2((size.X - lw) / 2, size.Y * 0.14f), label, HorizontalAlignment.Left, -1, ls, accent);
        // Laurels: two arcs of leaves.
        var lc = new Vector2(size.X / 2, size.Y * 0.43f);
        var lr = size.X * 0.36f;
        for (var side = -1; side <= 1; side += 2)
        {
            for (var i = 0; i < 7; i++)
            {
                var a = Mathf.Pi / 2 + side * (0.5f + i * 0.28f);
                var p = lc + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * lr;
                ci.DrawSetTransform(p, a + side * 0.6f, Vector2.One);
                ci.DrawColoredPolygon(Leaf(size.X * 0.035f), accent with { A = 0.75f });
                ci.DrawSetTransform(Vector2.Zero, 0, Vector2.One);
            }
        }
        var ts = Mathf.Clamp((int)(size.X * 0.13f), 12, 40);
        var title = UiTheme.Mono ? item.Title.ToUpperInvariant() : item.Title;
        var th = font.GetMultilineStringSize(title, HorizontalAlignment.Center, size.X * 0.66f, ts, 3).Y;
        ci.DrawMultilineString(font, new Vector2(size.X * 0.17f, lc.Y - th / 2 + ts * 0.8f), title, HorizontalAlignment.Center, size.X * 0.66f, ts, 3, Colors.White);
        // Film strip along the bottom.
        var sh = size.Y * 0.13f;
        var sy = size.Y - sh - size.Y * 0.06f;
        ci.DrawRect(new Rect2(0, sy, size.X, sh), new Color(0, 0, 0, 0.55f));
        var hole = sh * 0.16f;
        for (var x = hole; x < size.X; x += hole * 2.4f)
        {
            ci.DrawRect(new Rect2(x, sy + hole * 0.6f, hole, hole), new Color(1, 1, 1, 0.5f));
            ci.DrawRect(new Rect2(x, sy + sh - hole * 1.6f, hole, hole), new Color(1, 1, 1, 0.5f));
        }
        var count = item.Subtitle ?? "";
        var cs = Mathf.Clamp((int)(sh * 0.32f), 9, 16);
        var cw = font.GetStringSize(count.ToUpperInvariant(), HorizontalAlignment.Left, -1, cs).X;
        ci.DrawString(font, new Vector2((size.X - cw) / 2, sy + sh / 2 + cs * 0.36f), count.ToUpperInvariant(), HorizontalAlignment.Left, -1, cs, Colors.White);
    }

    private static Vector2[] Leaf(float s) =>
        [new(0, -s), new(s * 0.45f, -s * 0.3f), new(s * 0.35f, s * 0.4f), new(0, s), new(-s * 0.35f, s * 0.4f), new(-s * 0.45f, -s * 0.3f)];
}
