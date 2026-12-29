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
        var dossier = UiTheme.Dossier;
        var small = UiTheme.Label(dossier ? "REEL 01  ·  NOW SHOWING" : "OUR", UiTheme.SmallSize + 2, dossier ? Dossier.Paper3 : UiTheme.AccentText);
        small.HorizontalAlignment = HorizontalAlignment.Center;
        col.AddChild(small);
        var big = UiTheme.Label(dossier ? "Feature presentation" : "FEATURE PRESENTATION", UiTheme.TitleSize + 14, Colors.White);
        big.HorizontalAlignment = HorizontalAlignment.Center;
        col.AddChild(big);
        if (dossier)
        {
            // Room for the leader countdown under the words.
            col.AddChild(new Control { CustomMinimumSize = new Vector2(0, 96), MouseFilter = MouseFilterEnum.Ignore });
        }
        _title = UiTheme.Label("", UiTheme.FontSize + 2, new Color(1, 1, 1, 0.7f));
        if (dossier)
        {
            _title.AddThemeFontOverride("font", DossierFonts.Italic);
            _title.AddThemeFontSizeOverride("font_size", 26);
            _title.AddThemeColorOverride("font_color", Dossier.Paper2);
        }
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
        if (UiTheme.Dossier)
        {
            DrawLeader();
            return;
        }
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

public partial class FeatureCard
{
    /// <summary>
    /// Dossier: the bulbs give way to a hairline frame with crosshairs and a film-leader countdown
    /// drawn as a line circle: degree ticks, the sweep filling each second, the count in mono and
    /// one red mark at the top of the dial.
    /// </summary>
    private void DrawLeader()
    {
        var fadeIn = Mathf.Clamp((float)_t * 2, 0, 1);
        var inset = new Vector2(Size.X * 0.16f, Size.Y * 0.2f);
        var r = new Rect2(inset, Size - inset * 2);
        Dossier.Frame(this, r, Dossier.Rule with { A = fadeIn }, Dossier.Paper2 with { A = fadeIn }, 14);
        var left = Playback.PreShow.CardLeft > 0 ? Playback.PreShow.CardLeft : Math.Max(0, 4 - _t);
        var count = Math.Max(1, (int)Math.Ceiling(left));
        var sweep = Anim.Enabled ? 1 - (float)(left - Math.Floor(left)) : 1;
        if (left <= 0)
        {
            sweep = 1;
        }
        var c = new Vector2(Size.X / 2, Size.Y / 2 + 34);
        const float rad = 38;
        Dossier.Gauge(this, c, rad, sweep % 1f == 0 ? 1 : sweep);
        // The leader's crosshair through the dial.
        DrawLine(c - new Vector2(rad + 22, 0), c + new Vector2(rad + 22, 0), Dossier.Rule, 1);
        DrawLine(c - new Vector2(0, rad + 22), c + new Vector2(0, rad + 22), Dossier.Rule, 1);
        DrawRect(new Rect2(Mathf.Round(c.X - 3), Mathf.Round(c.Y - rad - 3), 6, 6), Dossier.Signal with { A = fadeIn });
        var f = DossierFonts.Numbers;
        var txt = count.ToString("00");
        var w = f.GetStringSize(txt, HorizontalAlignment.Left, -1, 22).X;
        DrawRect(new Rect2(c.X - w / 2 - 6, c.Y - 15, w + 12, 28), Colors.Black);
        DrawString(f, new Vector2(c.X - w / 2, c.Y + 8), txt, HorizontalAlignment.Left, -1, 22, Dossier.Paper with { A = fadeIn });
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
        if (UiTheme.Dossier)
        {
            DrawDossier();
            return;
        }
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

    /// <summary>
    /// The Dossier ticket: paper (the theme's inverted active colour) with ink type. A mono caps
    /// header and rule, the title in Instrument Serif, date, time, runtime and seat as labelled
    /// mono fields, stars as square pips, and a Code 128 barcode of the admission number along
    /// the bottom (scannable: it encodes the number printed under it). The stamp is the red mark.
    /// </summary>
    private void DrawDossier()
    {
        var off = (1 - _printed) * Size.Y;
        var rect = new Rect2(0, off, Size.X, Size.Y);
        var paper = PaperColor;
        var ink = Dossier.Ink0;
        var tear = Size.Y * 2 / 3f + 28;
        var keep = Piece(rect, tear, 1, 10, left: false);
        DrawColoredPolygon(keep, paper);
        var stub = Piece(rect, tear, 1, 10, left: true);
        DrawColoredPolygon(stub, paper);
        _poster.Position = new Vector2(14, 14 + off);
        // Perforation: a column of 1 px dashes.
        for (var py = 14f; py < Size.Y - 12; py += 7)
        {
            DrawLine(new Vector2(Mathf.Round(tear) + 0.5f, off + py), new Vector2(Mathf.Round(tear) + 0.5f, off + py + 3), ink with { A = 0.45f }, 1);
        }
        var fs = _small ? 0.72f : 1f;
        int S(int v) => Math.Max(9, (int)(v * fs));
        var caps = DossierFonts.Caps;
        var mono = DossierFonts.Numbers;
        var serif = DossierFonts.Display;
        var x = tear + 22;
        var w = Size.X - x - 20;
        var y0 = off + S(30);
        DrawString(caps, new Vector2(x, y0), "LIGHTCONE CINEMA · ADMIT ONE", HorizontalAlignment.Left, w, S(12), ink with { A = 0.7f });
        var no = $"N° {Ticket.Number:000000}";
        var nw = mono.GetStringSize(no, HorizontalAlignment.Left, -1, S(12)).X;
        DrawString(mono, new Vector2(x + w - nw, y0), no, HorizontalAlignment.Left, -1, S(12), ink with { A = 0.7f });
        DrawLine(new Vector2(x, Mathf.Round(y0 + S(9)) + 0.5f), new Vector2(x + w, Mathf.Round(y0 + S(9)) + 0.5f), ink, 1);
        var title = Ticket.Title;
        var ts = S(40);
        DrawMultilineString(serif, new Vector2(x, y0 + S(50)), title, HorizontalAlignment.Left, w, ts, 2, ink);
        var lines = TitleLines(serif, title, w, ts);
        var y = y0 + S(50) + (lines - 1) * S(38) + S(30);
        var when = Ticket.When.ToLocalTime();
        // Labelled fields: label in caps, value in mono beneath.
        (string Label, string Value)[] fields =
        [
            ("DATE", $"{when:yyyy-MM-dd}"),
            ("TIME", $"{when:HH:mm}"),
            ("RUN", Ticket.Runtime is { } r and > 0 ? MediaItem.FormatDuration(r) : "—"),
            ("SEAT", Ticket.Seat.ToUpperInvariant()),
        ];
        var fx = x;
        foreach (var (label, value) in fields)
        {
            DrawString(caps, new Vector2(fx, y), label, HorizontalAlignment.Left, -1, S(10), ink with { A = 0.5f });
            DrawString(mono, new Vector2(fx, y + S(20)), value, HorizontalAlignment.Left, -1, S(15), ink);
            fx += Mathf.Max(mono.GetStringSize(value, HorizontalAlignment.Left, -1, S(15)).X, S(40)) + S(26);
        }
        // Stars as square pips, filled for the rating.
        var py0 = y + S(42);
        for (var i = 0; i < 5; i++)
        {
            var pip = new Rect2(x + i * S(18), py0, S(10), S(10));
            if (i < Ticket.Stars)
            {
                DrawRect(pip, ink);
            }
            else
            {
                DrawRect(pip.Grow(-0.5f), ink with { A = 0.35f }, false, 1);
            }
        }
        // The barcode, bottom right, encoding the admission number printed above it.
        var code = $"LC{Ticket.Number:000000}";
        var bh = S(30);
        var bw = Dossier.Barcode(this, new Rect2(x + w * 0.42f, off + Size.Y - S(16) - bh, w * 0.58f, bh), code, ink, alignRight: true);
        var cw = caps.GetStringSize(code, HorizontalAlignment.Left, -1, S(9)).X;
        DrawString(caps, new Vector2(x + w - cw, off + Size.Y - S(5)), code, HorizontalAlignment.Left, -1, S(9), ink with { A = 0.55f });
        _ = bw;
        if (_stamp > 0)
        {
            // "ADMITTED" in signal red: a square frame, lands big and settles.
            const string word = "ADMITTED";
            var size = S(22);
            var tw = caps.GetStringSize(word, HorizontalAlignment.Left, -1, size).X;
            var scale = 1 + (1 - _stamp) * 0.8f;
            var at = new Vector2(Size.X - S(70) - tw / 2, off + Size.Y * 0.5f);
            DrawSetTransform(at, -0.12f, new Vector2(scale, scale));
            var stampInk = Dossier.Signal with { A = 0.9f * _stamp };
            DrawRect(new Rect2(-tw / 2 - 12, -size * 1.05f, tw + 24, size * 1.5f), stampInk, false, 2);
            DrawString(caps, new Vector2(-tw / 2, 0), word, HorizontalAlignment.Left, -1, size, stampInk);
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
    public static Color PaperColor => UiTheme.Dossier ? Dossier.Paper : UiTheme.Spec.Light ? UiTheme.Panel.Lightened(0.15f) : new Color(0.96f, 0.92f, 0.84f);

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
        if (UiTheme.Dossier)
        {
            DrawDossier(ci, size, item);
            return;
        }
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

    /// <summary>
    /// Dossier: a programme sheet. Ink with a hairline frame, a mono caps kind code and index, the
    /// name in Instrument Serif, a line circle where the laurels were, and the film count over a
    /// strip of square perforations.
    /// </summary>
    private static void DrawDossier(CanvasItem ci, Vector2 size, MediaItem item)
    {
        var kind = MediaLibrary.FestivalKind(item.Id);
        var rect = new Rect2(Vector2.Zero, size);
        ci.DrawRect(rect, Dossier.Ink2);
        ci.DrawRect(rect.Grow(-0.5f), Dossier.Rule, false, 1);
        var label = kind switch { "director" => "RETROSPECTIVE", "country" => "WORLD CINEMA", "decade" => "THROWBACK", _ => "FESTIVAL" };
        var ls = Mathf.Clamp((int)(size.X * 0.055f), 8, 13);
        ci.DrawString(DossierFonts.Caps, new Vector2(10, 10 + ls), label, HorizontalAlignment.Left, size.X - 20, ls, Dossier.Paper3);
        var c = new Vector2(size.X / 2, size.Y * 0.4f);
        Dossier.Gauge(ci, c, size.X * 0.26f, 0);
        var ts = Mathf.Clamp((int)(size.X * 0.15f), 13, 46);
        var w = size.X * 0.8f;
        var th = DossierFonts.Display.GetMultilineStringSize(item.Title, HorizontalAlignment.Center, w, ts, 3).Y;
        ci.DrawRect(new Rect2(size.X * 0.1f, c.Y - th / 2 - 2, w, th + 4), Dossier.Ink2);
        ci.DrawMultilineString(DossierFonts.Display, new Vector2(size.X * 0.1f, c.Y - th / 2 + ts * 0.82f), item.Title, HorizontalAlignment.Center, w, ts, 3, Dossier.Paper);
        var sy = size.Y * 0.8f;
        var hole = Mathf.Max(3, Mathf.Round(size.X * 0.03f));
        for (var x = hole; x + hole < size.X; x += hole * 2.5f)
        {
            ci.DrawRect(new Rect2(Mathf.Round(x) + 0.5f, Mathf.Round(sy) + 0.5f, hole, hole), Dossier.Rule, false, 1);
        }
        var count = (item.Subtitle ?? "").ToUpperInvariant();
        var cs = Mathf.Clamp((int)(size.X * 0.05f), 8, 13);
        ci.DrawString(DossierFonts.Caps, new Vector2(10, sy + hole + cs + 8), count, HorizontalAlignment.Left, size.X - 20, cs, Dossier.Paper2);
    }

    private static Vector2[] Leaf(float s) =>
        [new(0, -s), new(s * 0.45f, -s * 0.3f), new(s * 0.35f, s * 0.4f), new(0, s), new(-s * 0.35f, s * 0.4f), new(-s * 0.45f, -s * 0.3f)];
}
