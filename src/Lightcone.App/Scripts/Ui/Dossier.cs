using Godot;

namespace Lightcone.App.Ui;

/// <summary>
/// Fonts of the Dossier theme (NG-D "Light, on record."): Instrument Serif for display, JetBrains
/// Mono for numbers, data and caps labels, Inter for body text. All three are SIL OFL 1.1 and
/// bundled under Assets/Fonts with their licences. Other themes get their usual font back from
/// every accessor, so callers can use these without checking the theme.
/// </summary>
public static class DossierFonts
{
    private static Font? _body;
    private static Font? _display;
    private static Font? _italic;
    private static Font? _mono;
    private static Font? _caps;

    private static readonly string[] Sans = ["Inter", "Noto Sans", "DejaVu Sans", "sans-serif"];
    private static readonly string[] Mono = ["JetBrains Mono", "DejaVu Sans Mono", "monospace"];

    private static Font Load(string file, string[] fallback, int weight = 0, int spacing = 0, int opsz = 0)
    {
        var path = "res://Assets/Fonts/" + file;
        var f = ResourceLoader.Exists(path) ? GD.Load<FontFile>(path) : null;
        var v = new FontVariation
        {
            BaseFont = f ?? (Font)new SystemFont { FontNames = fallback },
            SpacingGlyph = spacing,
            Fallbacks = [new SystemFont { FontNames = fallback }],
        };
        if (weight > 0 && f != null)
        {
            var ts = TextServerManager.GetPrimaryInterface();
            var axes = new Godot.Collections.Dictionary { [ts.NameToTag("wght")] = weight };
            if (opsz > 0)
            {
                axes[ts.NameToTag("opsz")] = opsz;
            }
            v.VariationOpentype = axes;
        }
        return v;
    }

    /// <summary>
    /// Body text: Inter, a touch heavier than Regular so it holds up on the ink ground, at a
    /// larger optical size (tighter spacing) so labels sized for the old font still fit.
    /// </summary>
    public static Font Body() => _body ??= Load("Inter.ttf", Sans, 420, opsz: 24);

    /// <summary>Instrument Serif: names, clocks, headlines.</summary>
    public static Font Display => UiTheme.Dossier ? _display ??= Load("InstrumentSerif-Regular.ttf", Sans) : UiTheme.CurrentFont;

    /// <summary>Instrument Serif Italic: one-line status sentences.</summary>
    public static Font Italic => UiTheme.Dossier ? _italic ??= Load("InstrumentSerif-Italic.ttf", Sans) : UiTheme.CurrentFont;

    /// <summary>JetBrains Mono for numbers and data (tabular, untracked).</summary>
    public static Font Numbers => UiTheme.Dossier ? _mono ??= Load("JetBrainsMono.ttf", Mono, 420) : UiTheme.CurrentFont;

    /// <summary>JetBrains Mono for caps labels, tracked out (about .2 em at label sizes).</summary>
    public static Font Caps => UiTheme.Dossier ? _caps ??= Load("JetBrainsMono.ttf", Mono, 420, 3) : UiTheme.CurrentFont;

    public static void Release()
    {
        foreach (var f in new[] { _body, _display, _italic, _mono, _caps })
        {
            f?.Dispose();
        }
        _body = _display = _italic = _mono = _caps = null;
    }
}

/// <summary>
/// Drawing pieces of the Dossier theme: hairline frames with crosshair corners, diagonal hatch,
/// line-circle gauges, 1 px traces with a red "now" square, Code 128 barcodes from real data and
/// indexed section headers. Everything is drawn with plain lines and rects: no glow, no shadow.
/// </summary>
public static class Dossier
{
    /// <summary>Paper (text, inverted active).</summary>
    public static readonly Color Paper = new("eceae5");

    /// <summary>Paper 2: secondary text.</summary>
    public static readonly Color Paper2 = new("9a9893");

    /// <summary>Paper 3: labels.</summary>
    public static readonly Color Paper3 = new("5e5c58");

    /// <summary>Rule: frames and hairlines.</summary>
    public static readonly Color Rule = new("3a3a40");

    /// <summary>Ink 2: raised and selected rows.</summary>
    public static readonly Color Ink2 = new("131316");

    /// <summary>Ink 0: the ground.</summary>
    public static readonly Color Ink0 = new("050506");

    /// <summary>Signal red: one to three marks per view, never decoration.</summary>
    public static readonly Color Signal = new("e3263c");

    /// <summary>"+" registration marks centred on the four corners of <paramref name="r"/>.</summary>
    public static void Crosshairs(CanvasItem ci, Rect2 r, Color color, float arm = 5, float width = 1)
    {
        foreach (var p in new[] { r.Position, new Vector2(r.End.X, r.Position.Y), new Vector2(r.Position.X, r.End.Y), r.End })
        {
            var c = p.Floor() + new Vector2(0.5f, 0.5f);
            ci.DrawLine(c - new Vector2(arm, 0), c + new Vector2(arm + 1, 0), color, width);
            ci.DrawLine(c - new Vector2(0, arm), c + new Vector2(0, arm + 1), color, width);
        }
    }

    /// <summary>A 1 px frame with a chamfered bottom-right corner, then crosshairs on its corners.</summary>
    public static void Frame(CanvasItem ci, Rect2 r, Color line, Color? marks = null, float chamfer = 10)
    {
        var (l, t, rr, b) = (r.Position.X + 0.5f, r.Position.Y + 0.5f, r.End.X - 0.5f, r.End.Y - 0.5f);
        Vector2[] pts = [new(l, t), new(rr, t), new(rr, b - chamfer), new(rr - chamfer, b), new(l, b), new(l, t)];
        ci.DrawPolyline(pts, line, 1);
        if (marks is { } m)
        {
            Crosshairs(ci, r, m);
        }
    }

    /// <summary>Diagonal hatch (45°, lines every <paramref name="step"/> px) clipped to <paramref name="r"/>: empty, free or disabled space.</summary>
    public static void Hatch(CanvasItem ci, Rect2 r, Color color, float step = 7)
    {
        var (l, t, w, h) = (r.Position.X, r.Position.Y, r.Size.X, r.Size.Y);
        // Lines x - y = k: from bottom-left to top-right, k across -h..w.
        for (var k = -h + (h % step); k < w; k += step)
        {
            // Points on the line where y goes 0..h: x = k + (h - y). Clip to 0..w.
            var a = new Vector2(k, h);           // y = h at x = k (bottom)
            var bb = new Vector2(k + h, 0);       // y = 0 at x = k + h (top)
            if (a.X < 0)
            {
                a = new Vector2(0, h + a.X);
            }
            if (bb.X > w)
            {
                bb = new Vector2(w, bb.X - w);
            }
            if (a.X > w || bb.X < 0)
            {
                continue;
            }
            ci.DrawLine(new Vector2(l, t) + a, new Vector2(l, t) + bb, color, 1);
        }
    }

    private static ImageTexture? _hatchTile;

    /// <summary>An 8 px tile of the hatch, for StyleBoxTexture fills (disabled buttons).</summary>
    public static Texture2D HatchTile()
    {
        if (_hatchTile != null && GodotObject.IsInstanceValid(_hatchTile))
        {
            return _hatchTile;
        }
        var img = Image.CreateEmpty(8, 8, false, Image.Format.Rgba8);
        img.Fill(Ink0);
        for (var i = 0; i < 8; i++)
        {
            img.SetPixel(i, 7 - i, Rule.Darkened(0.25f));
        }
        return _hatchTile = ImageTexture.CreateFromImage(img);
    }

    /// <summary>
    /// A line-circle gauge: a hairline ring with degree ticks every 10°, the filled arc from 12
    /// o'clock in paper, and longer ticks at the quarters. <paramref name="value"/> is 0..1.
    /// </summary>
    public static void Gauge(CanvasItem ci, Vector2 c, float r, float value, Color? fill = null)
    {
        ci.DrawArc(c, r, 0, Mathf.Tau, 96, Rule, 1, true);
        for (var i = 0; i < 36; i++)
        {
            var a = -Mathf.Pi / 2 + i * Mathf.Tau / 36;
            var len = i % 9 == 0 ? 7f : 3.5f;
            var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            var on = i / 36f < value;
            ci.DrawLine(c + dir * (r + 3), c + dir * (r + 3 + len), on ? Paper2 : Rule, 1);
        }
        var v = Mathf.Clamp(value, 0, 1);
        if (v > 0)
        {
            ci.DrawArc(c, r, -Mathf.Pi / 2, -Mathf.Pi / 2 + v * Mathf.Tau, Math.Max(8, (int)(96 * v)), fill ?? Paper, 2, true);
        }
        ci.DrawArc(c, r * 0.55f, 0, Mathf.Tau, 48, Rule with { A = 0.7f }, 1, true);
    }

    /// <summary>
    /// A progress trace: a 1 px rule across, the done part as a 1 px paper line, and a small red
    /// square at "now" (2 px tall bars become a trace on the bar's centre line).
    /// </summary>
    public static void Trace(CanvasItem ci, Rect2 r, float value, bool now = true)
    {
        var y = Mathf.Floor(r.Position.Y + r.Size.Y / 2) + 0.5f;
        var x0 = r.Position.X;
        var x1 = r.End.X;
        var x = Mathf.Lerp(x0, x1, Mathf.Clamp(value, 0, 1));
        ci.DrawLine(new Vector2(x0, y), new Vector2(x1, y), Rule, 1);
        ci.DrawLine(new Vector2(x0, y), new Vector2(x, y), Paper, 1);
        if (now)
        {
            var s = Mathf.Clamp(r.Size.Y + 2, 5, 8);
            ci.DrawRect(new Rect2(Mathf.Round(x - s / 2), Mathf.Round(y - s / 2), s, s), Signal);
        }
    }

    // ---- Code 128 (set B), so the bars encode the text they're printed with ----

    private static readonly string[] Patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232",
    ];

    private const string Stop = "2331112";

    /// <summary>Bar and space widths (in modules) for <paramref name="text"/> in Code 128 B; other characters become '?'.</summary>
    public static List<int> Code128(string text)
    {
        var codes = new List<int> { 104 };
        foreach (var ch in text)
        {
            codes.Add(ch is >= ' ' and <= '~' ? ch - 32 : '?' - 32);
        }
        var sum = 104;
        for (var i = 1; i < codes.Count; i++)
        {
            sum += codes[i] * i;
        }
        codes.Add(sum % 103);
        var widths = new List<int>();
        foreach (var c in codes)
        {
            widths.AddRange(Patterns[c].Select(d => d - '0'));
        }
        widths.AddRange(Stop.Select(d => d - '0'));
        return widths;
    }

    /// <summary>
    /// Draws <paramref name="text"/> as a Code 128 barcode filling <paramref name="r"/>'s height,
    /// right-aligned when <paramref name="alignRight"/>, with whole-pixel modules so it stays crisp.
    /// Returns the barcode's width.
    /// </summary>
    public static float Barcode(CanvasItem ci, Rect2 r, string text, Color color, bool alignRight = false)
    {
        var widths = Code128(text);
        var modules = widths.Sum();
        var m = Math.Max(1, Mathf.FloorToInt(r.Size.X / modules));
        var total = modules * m;
        var x = Mathf.Round(alignRight ? r.End.X - total : r.Position.X);
        for (var i = 0; i < widths.Count; i++)
        {
            var w = widths[i] * m;
            if (i % 2 == 0)
            {
                ci.DrawRect(new Rect2(x, r.Position.Y, w, r.Size.Y), color);
            }
            x += w;
        }
        return total;
    }

    /// <summary>
    /// The wordmark in the dossier: "Lightcone" in Instrument Serif with a square signal-red full
    /// stop (one of the view's red marks), as on the sheet's headline. No-op in other themes.
    /// </summary>
    public static void Wordmark(Label l, int size = 30)
    {
        if (!UiTheme.Dossier)
        {
            return;
        }
        l.AddThemeFontOverride("font", DossierFonts.Display);
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", Paper);
        l.Draw += () =>
        {
            var font = DossierFonts.Display;
            var w = font.GetStringSize(l.Text, HorizontalAlignment.Left, -1, size).X;
            if (w + 8 > l.Size.X)
            {
                return;  // clipped (a collapsed sidebar)
            }
            var line = l.GetLineHeight();
            var top = (l.Size.Y - line) / 2;
            var baseline = top + font.GetAscent(size);
            var d = Mathf.Max(3, Mathf.Round(size * 0.13f));
            l.DrawRect(new Rect2(Mathf.Round(w + d * 0.4f), Mathf.Round(baseline - d), d, d), Signal);
        };
    }

    /// <summary>"Ghost word" style for a label: outline only, at 4% opacity.</summary>
    public static void Ghost(Label l, int outline = 2)
    {
        l.AddThemeColorOverride("font_color", Colors.Transparent);
        l.AddThemeColorOverride("font_outline_color", Paper with { A = 0.045f });
        l.AddThemeConstantOverride("outline_size", outline);
    }
}

/// <summary>
/// An indexed section header: a two-digit number, the label in tracked mono caps, and a 1 px
/// rule running to the edge. The number is the header's place among its siblings, so a page's
/// sections count 01, 02, 03 by themselves.
/// </summary>
public partial class SectionHeader : HBoxContainer
{
    private readonly Label _index;
    private int _forced;

    public SectionHeader(string text, int index = 0, int size = UiTheme.SmallSize - 1)
    {
        _forced = index;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeConstantOverride("separation", 16);
        _index = UiTheme.Label(index > 0 ? index.ToString("00") : "01", size, Dossier.Paper2);
        _index.AddThemeFontOverride("font", DossierFonts.Caps);
        _index.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        _index.VerticalAlignment = VerticalAlignment.Center;
        AddChild(_index);
        var label = UiTheme.Label(Loc.Upper(text), size, Dossier.Paper3);
        label.AddThemeFontOverride("font", DossierFonts.Caps);
        label.VerticalAlignment = VerticalAlignment.Center;
        AddChild(label);
        var rule = new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(24, 1) };
        rule.Draw += () =>
        {
            var y = Mathf.Floor(rule.Size.Y / 2) + 0.5f;
            rule.DrawLine(new Vector2(0, y), new Vector2(rule.Size.X, y), Dossier.Rule, 1);
        };
        rule.Resized += rule.QueueRedraw;
        AddChild(rule);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationReady && _forced == 0)
        {
            Callable.From(Renumber).CallDeferred();
        }
    }

    private void Renumber()
    {
        if (!IsInstanceValid(this) || !IsInsideTree())
        {
            return;
        }
        // Count in reading order across the whole page (or overlay), not just among siblings,
        // so a page with sections in two columns still reads 01, 02, 03.
        Node root = this;
        for (var n = GetParent(); n != null; n = n.GetParent())
        {
            root = n;
            if (n is Screens.Screen || n is Window)
            {
                break;
            }
        }
        var count = 0;
        var found = false;
        void Walk(Node n)
        {
            if (found)
            {
                return;
            }
            if (n is Control { Visible: false })
            {
                return;
            }
            var counts = n is Control c && c.HasMeta(IndexMeta) || n is SectionHeader { _forced: 0 } h && !(h.GetParent() is Control p && p.HasMeta(IndexMeta));
            if (counts)
            {
                count++;
            }
            if (n == this || n is Control wrap && wrap.HasMeta(IndexMeta) && wrap.IsAncestorOf(this))
            {
                found = true;
                return;
            }
            foreach (var ch in n.GetChildren())
            {
                Walk(ch);
            }
        }
        Walk(root);
        _index.Text = Math.Max(1, count).ToString("00");
    }

    /// <summary>Meta on a wrapper control that holds a section header, so siblings count it.</summary>
    public const string IndexMeta = "dossier_section";
}

/// <summary>Crosshair corners on any control, drawn over its own stylebox (Dossier theme only).</summary>
public static class CornerMarks
{
    /// <summary>Adds crosshairs to <paramref name="c"/>'s corners in the Dossier theme; a no-op in the others.</summary>
    public static void On(CanvasItem c, float outset = 0, Color? color = null)
    {
        if (!UiTheme.Dossier || c is not Control ctl)
        {
            return;
        }
        var col = color ?? Dossier.Paper3;
        ctl.Draw += () => Dossier.Crosshairs(ctl, new Rect2(Vector2.Zero, ctl.Size).Grow(outset), col);
        ctl.Resized += ctl.QueueRedraw;
    }
}

/// <summary>
/// The dossier's telemetry corner: a mono clock, redrawn once a second, and a live dot that
/// step-blinks at 0.5 Hz (one second on, one off) while something plays. Nothing ticks while the
/// window is in the background.
/// </summary>
public partial class Telemetry : HBoxContainer
{
    private readonly Control _dot = new() { CustomMinimumSize = new Vector2(8, 8), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _clock;
    private double _acc = 1;
    private bool _on = true;

    public Telemetry()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeConstantOverride("separation", 10);
        _dot.Draw += () =>
        {
            var svc = Playback.PlayerService.Instance;
            if (svc?.Current != null && (!svc.Paused ? _on : true))
            {
                _dot.DrawRect(new Rect2(Vector2.Zero, _dot.Size), svc.Paused ? Dossier.Paper3 : Dossier.Signal);
            }
        };
        AddChild(_dot);
        _clock = UiTheme.Label("00:00", UiTheme.SmallSize + 1, Dossier.Paper2);
        _clock.AddThemeFontOverride("font", DossierFonts.Numbers);
        _clock.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        _clock.VerticalAlignment = VerticalAlignment.Center;
        AddChild(_clock);
    }

    public override void _Process(double delta)
    {
        if (Main.Instance is { AppFocused: false })
        {
            return;
        }
        _acc += delta;
        if (_acc < 1)
        {
            return;
        }
        _acc %= 1;
        _on = !_on || !Anim.Enabled;
        var now = DateTime.Now.ToString("HH:mm");
        if (_clock.Text != now)
        {
            _clock.Text = now;
        }
        _dot.QueueRedraw();
    }
}
