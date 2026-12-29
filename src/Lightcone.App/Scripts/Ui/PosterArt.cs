using Godot;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.App.Ui;

/// <summary>
/// A poster, still or album cover. Uses the cached image when there is one; otherwise draws a
/// card in the item's own colour with a projector-beam sweep and the title, so every item still
/// has a recognisable face. A thin progress bar runs along the bottom for started items.
/// </summary>
public partial class PosterArt : Control
{
    private MediaItem _item;
    private ImageTexture? _tex;
    private float _texAlpha = 1;
    private readonly float _radius;
    private bool _festival;
    private double? _progress;

    /// <summary>Small corner label: "✓" (watched) or a show's unwatched episode count.</summary>
    public string? Badge { get; set; }

    /// <summary>Draws a watchlist ribbon.</summary>
    public bool OnWatchlist { get; set; }
    private Label? _title;
    private bool _focused;
    private bool _selected;

    /// <summary>A softer ring for the picked one of a set (a show's current season) while focus is elsewhere.</summary>
    public bool Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            QueueRedraw();
        }
    }

    /// <summary>Draws the focus ring inside the art (tiles draw their own focus).</summary>
    public bool Focused
    {
        get => _focused;
        set
        {
            _focused = value;
            QueueRedraw();
        }
    }

    private Label? _hidden;

    public PosterArt(MediaItem item, Vector2 size, double? progress = null, float radius = 10, bool showTitle = true)
    {
        _item = item;
        _glyph = "";
        _radius = radius;
        CustomMinimumSize = size;
        MouseFilter = MouseFilterEnum.Ignore;
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        ClipContents = true;
        Resized += () =>
        {
            UpdateMaterial();
            QueueRedraw();
        };
        UpdateMaterial();
        Bind(item, progress, load: false);
        if (_tex == null && showTitle && !_festival)  // a festival's generated poster carries the name
        {
            var pad = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
            pad.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            foreach (var side in new[] { "left", "right", "top", "bottom" })
            {
                pad.AddThemeConstantOverride($"margin_{side}", side == "bottom" ? 14 : 12);
            }
            AddChild(pad);
            var big = size.Y >= 160;
            _title = UiTheme.Label(UiTheme.Mono ? item.Title.ToUpperInvariant() : item.Title, big ? 22 : 16, Colors.White, wrap: true);
            _title.VerticalAlignment = VerticalAlignment.Bottom;
            _title.SizeFlagsVertical = SizeFlags.ShrinkEnd;
            if (UiTheme.Dossier)
            {
                // A file card: the title set in the display serif, flat on the ink.
                _title.AddThemeFontOverride("font", DossierFonts.Display);
                _title.AddThemeFontSizeOverride("font_size", big ? 30 : 21);
                _title.AddThemeColorOverride("font_color", Dossier.Paper);
            }
            _title.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, UiTheme.Dossier ? 0 : 0.6f));
            _title.AddThemeConstantOverride("shadow_offset_y", 2);
            _title.MouseFilter = MouseFilterEnum.Ignore;
            pad.AddChild(_title);
        }
    }

    /// <summary>
    /// Shows another item in this same control (recycled grid cells): the picture, the generated
    /// card, the spoiler note and the progress bar. A picture still loading for the old item is
    /// cancelled. (Not for art made with showTitle: the title label isn't rebuilt.)
    /// </summary>
    public void Bind(MediaItem item, double? progress) => Bind(item, progress, load: IsInsideTree());

    private void Bind(MediaItem item, double? progress, bool load)
    {
        var spoiler = Spoilers.Hidden(item);
        item = spoiler ? Spoilers.Safe(item) : item;
        _item = item;
        // People (cast tiles) get their initials; a hidden episode shows its note instead.
        _glyph = spoiler ? "" : item.Id.StartsWith("person:", StringComparison.Ordinal) ? Initials(item.Title) : Glyph(item.Kind);
        _progress = progress;
        Badge = null;
        OnWatchlist = false;
        _loading?.Cancel();
        _loading = null;
        _fade?.Kill();
        _fade = null;
        _texAlpha = 1;
        _festival = MediaLibrary.IsFestival(item.Id);
        _key = _festival ? null : ArtKey(item);
        SetTex(_key != null ? RemoteImage.Cached(_key, ArtMax) : null);
        var size = CustomMinimumSize;
        if (spoiler && size.Y >= 60)
        {
            // Spoiler-free mode: no still from an episode not seen yet.
            if (_hidden == null)
            {
                _hidden = UiTheme.Label("NOT WATCHED YET", size.Y >= 150 ? UiTheme.SmallSize + 1 : UiTheme.SmallSize - 2, new Color(1, 1, 1, 0.7f));
                _hidden.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
                _hidden.HorizontalAlignment = HorizontalAlignment.Center;
                _hidden.VerticalAlignment = VerticalAlignment.Center;
                _hidden.MouseFilter = MouseFilterEnum.Ignore;
                AddChild(_hidden);
            }
        }
        else if (_hidden != null)
        {
            _hidden.QueueFree();
            _hidden = null;
        }
        if (load && _tex == null && _key != null)
        {
            LoadArt();
        }
        QueueRedraw();
    }

    /// <summary>The picture's cache key: a local poster file, else the server's URL.</summary>
    private static string? ArtKey(MediaItem item) => item.Poster ?? item.PosterUrl;

    private string? _key;
    private CancellationTokenSource? _loading;

    /// <summary>Pixels wanted on the picture's long side: half again the size it's drawn at (mipmaps keep it smooth).</summary>
    private int ArtMax => Math.Max(256, (int)(Mathf.Max(CustomMinimumSize.X, CustomMinimumSize.Y) * 1.5f));
    private Tween? _fade;

    public override void _EnterTree()
    {
        if (_tex == null && _key != null && _loading == null)
        {
            LoadArt();
        }
    }

    private void SetTex(ImageTexture? tex)
    {
        if (tex == _tex)
        {
            return;
        }
        if (_tex != null)
        {
            RemoteImage.Drop(_tex);
        }
        _tex = tex;
        if (tex != null)
        {
            RemoteImage.Hold(tex);
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete)
        {
            SetTex(null);
        }
    }

    public override void _ExitTree()
    {
        // Off screen (a recycled cell, a page closed): don't download for it any more.
        _loading?.Cancel();
        _loading = null;
    }

    /// <summary>
    /// The picture, from memory, disk or the server (decoded off the main thread). The generated
    /// card shows until it arrives; it fades in unless it came at once (cached on disk), so
    /// scrolling back over posters already seen doesn't flash them again.
    /// </summary>
    private async void LoadArt()
    {
        var key = _key!;
        var cts = new CancellationTokenSource();
        _loading = cts;
        var started = Time.GetTicksMsec();
        var max = ArtMax;
        var local = _item.Poster != null;
        var tex = await RemoteImage.TextureAsync(key, max, cts.Token, local);
        if (tex == null && local && _item.PosterUrl is { } url && !cts.IsCancellationRequested && IsInstanceValid(this) && _key == key)
        {
            tex = await RemoteImage.TextureAsync(url, max, cts.Token);  // the local file is gone: the server's
        }
        if (cts.IsCancellationRequested || !IsInstanceValid(this) || _key != key)
        {
            return;
        }
        _loading = null;
        if (tex == null)
        {
            return;
        }
        SetTex(tex);
        _title?.GetParent()?.QueueFree();
        _title = null;
        if (Anim.Enabled && IsVisibleInTree() && Time.GetTicksMsec() - started > 120)
        {
            _texAlpha = 0;
            _fade = CreateTween();
            _fade.TweenMethod(Callable.From<float>(a =>
            {
                _texAlpha = a;
                QueueRedraw();
            }), 0f, 1f, Anim.Slow);
        }
        QueueRedraw();
    }

    private static Shader? _rounded;
    private static readonly Dictionary<(int W, int H, int R), ShaderMaterial> Materials = new();

    /// <summary>
    /// One material per size and corner radius, shared by every tile of that size (a grid's or a
    /// row's tiles are all the same), instead of one per tile with its own parameters.
    /// </summary>
    private void UpdateMaterial()
    {
        var size = Size.X > 0 && Size.Y > 0 ? Size : CustomMinimumSize;
        var key = ((int)Math.Round(size.X), (int)Math.Round(size.Y), (int)Math.Round(Math.Min(_radius, UiTheme.Spec.Radius)));
        if (!Materials.TryGetValue(key, out var m))
        {
            if (Materials.Count > 96)
            {
                Materials.Clear();  // (window resizes; the controls keep the ones they use)
            }
            m = RoundedMaterial(key.Item3);
            m.SetShaderParameter("size", new Vector2(key.Item1, key.Item2));
            Materials[key] = m;
        }
        if (Material != m)
        {
            Material = m;
        }
    }

    /// <summary>
    /// Clips everything the art draws (picture, generated card, focus ring) to a rounded
    /// rectangle with soft edges, so corners stay round with real artwork too.
    /// </summary>
    private static ShaderMaterial RoundedMaterial(float radius)
    {
        _rounded ??= new Shader
        {
            Code = """
                shader_type canvas_item;
                uniform vec2 size = vec2(100.0);
                uniform float radius = 10.0;
                varying vec2 local;
                void vertex() { local = VERTEX; }
                void fragment() {
                    vec2 q = abs(local - size * 0.5) - (size * 0.5 - vec2(radius));
                    float d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
                    COLOR.a *= clamp(0.5 - d, 0.0, 1.0);
                }
                """,
        };
        var m = new ShaderMaterial { Shader = _rounded };
        m.SetShaderParameter("radius", radius);
        return m;
    }

    public void SetProgress(double? p)
    {
        _progress = p;
        QueueRedraw();
    }

    /// <summary>Frees cached textures while .NET is still running (see Main._ExitTree).</summary>
    public static void ReleaseShared()
    {
        Materials.Clear();
        RemoteImage.ReleaseMemory();
    }

    private string _glyph;

    private static string Initials(string name) =>
        string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetter(w[0])).Take(2).Select(w => char.ToUpperInvariant(w[0])));

    private static string Glyph(MediaKind kind) => kind switch
    {
        MediaKind.Movie => "▶",
        MediaKind.Show or MediaKind.Episode => "▤",
        MediaKind.Album or MediaKind.Track or MediaKind.Artist => "♪",
        MediaKind.Collection => "▦",
        _ => "•",
    };

    /// <summary>A w x h rectangle whose top corners are rounded by r, as polygon points.</summary>
    private static Vector2[] RoundedTop(float w, float h, float r)
    {
        var pts = new List<Vector2>();
        const int steps = 6;
        for (var i = 0; i <= steps; i++)
        {
            var a = Mathf.Pi + Mathf.Pi / 2 * i / steps;  // left corner: 180° to 270°
            pts.Add(new Vector2(r + r * Mathf.Cos(a), r + r * Mathf.Sin(a)));
        }
        for (var i = 0; i <= steps; i++)
        {
            var a = Mathf.Pi * 1.5f + Mathf.Pi / 2 * i / steps;  // right corner: 270° to 360°
            pts.Add(new Vector2(w - r + r * Mathf.Cos(a), r + r * Mathf.Sin(a)));
        }
        pts.Add(new Vector2(w, h));
        pts.Add(new Vector2(0, h));
        return pts.ToArray();
    }

    public override void _Draw()
    {
        var rect = new Rect2(Vector2.Zero, Size);
        var r = Math.Min(_radius, UiTheme.Spec.Radius);
        var tint = new Color(1, 1, 1, _texAlpha);
        if (_festival)
        {
            FestivalPoster.Draw(this, Size, _item, r);
        }
        // The generated card shows until artwork arrives (and under it while it fades in).
        if ((_tex == null || _texAlpha < 1) && !_festival && UiTheme.Dossier)
        {
            DrawFileCard(rect);
        }
        else if ((_tex == null || _texAlpha < 1) && !_festival)
        {
            var baseColor = UiTheme.TileColor(_item.Title);
            var top = baseColor.Lightened(0.18f);
            var bottom = baseColor.Darkened(0.45f);
            var box = new StyleBoxFlat { BgColor = bottom };
            box.SetCornerRadiusAll((int)r);
            DrawStyleBox(box, rect);
            // Vertical gradient, then a soft diagonal "beam" for depth.
            // (Its top corners follow the box's rounding, so nothing pokes out past the frame or the focus ring.)
            var shade = RoundedTop(Size.X, Size.Y * 0.7f, r);
            DrawPolygon(shade, shade.Select(v => (top with { A = 0.85f }).Lerp(bottom with { A = 0f }, v.Y / (Size.Y * 0.7f))).ToArray());
            var beam = new Color(1, 1, 1, 0.07f);
            DrawPolygon([new Vector2(Size.X * 0.55f, 0), new Vector2(Size.X * 0.85f, 0), new Vector2(Size.X * 0.25f, Size.Y), new Vector2(-Size.X * 0.1f, Size.Y)],
                [beam, beam, beam with { A = 0 }, beam with { A = 0 }]);
            var font = UiTheme.CurrentFont;
            if (_title != null)
            {
                var gs = Mathf.Clamp((int)(Size.Y * 0.12f), 14, 40);
                DrawString(font, new Vector2(12, 12 + gs), _glyph, HorizontalAlignment.Left, -1, gs, new Color(1, 1, 1, 0.55f));
            }
            else if (_glyph.Length > 0)
            {
                // No title on the card: one larger centred glyph.
                var gs = Mathf.Clamp((int)(Mathf.Min(Size.X, Size.Y) * 0.28f), 18, 72);
                var w = font.GetStringSize(_glyph, HorizontalAlignment.Left, -1, gs).X;
                DrawString(font, new Vector2((Size.X - w) / 2, Size.Y / 2 + gs * 0.35f), _glyph, HorizontalAlignment.Left, -1, gs,
                    new Color(1, 1, 1, 0.5f));
            }
        }
        if (_tex != null)
        {
            var ts = _tex.GetSize();
            var frameAspect = Size.X / Size.Y;
            var texAspect = ts.X / ts.Y;
            if (Math.Abs(frameAspect / texAspect - 1) > 0.25f && _item.Kind is MediaKind.Album or MediaKind.Track or MediaKind.Artist)
            {
                // A square cover in a poster frame: show all of it, centred on the item's colour.
                var bg = new StyleBoxFlat { BgColor = UiTheme.TileColor(_item.Title).Darkened(0.5f) with { A = _texAlpha } };
                bg.SetCornerRadiusAll((int)r);
                DrawStyleBox(bg, rect);
                var fit = Mathf.Min(Size.X / ts.X, Size.Y / ts.Y);
                var dst = ts * fit;
                DrawTextureRect(_tex, new Rect2((Size - dst) / 2, dst), false, tint);
            }
            else
            {
                // Cover-fit: fill the box, crop the overflow.
                var scale = Mathf.Max(Size.X / ts.X, Size.Y / ts.Y);
                var src = new Vector2(Size.X / scale, Size.Y / scale);
                DrawTextureRectRegion(_tex, rect, new Rect2((ts - src) / 2, src), tint);
            }
        }
        if (_progress is { } dp and > 0 && UiTheme.Dossier)
        {
            // A 1 px trace on an ink strip; the red "now" square is kept for the player.
            var h = Mathf.Max(6, Size.Y * 0.03f);
            DrawRect(new Rect2(0, Size.Y - h, Size.X, h), Dossier.Ink0 with { A = 0.85f });
            Dossier.Trace(this, new Rect2(0, Size.Y - h, Size.X, h), (float)dp, now: false);
            var x = Mathf.Round((float)(Size.X * Math.Clamp(dp, 0, 1)));
            DrawRect(new Rect2(x - 1, Size.Y - h + 1, 2, h - 2), Dossier.Paper);
        }
        else if (_progress is { } p and > 0)
        {
            var h = Mathf.Max(4, Size.Y * 0.025f);
            var track = new Rect2(0, Size.Y - h, Size.X, h);
            DrawRect(track, new Color(0, 0, 0, 0.55f));
            DrawRect(new Rect2(track.Position, new Vector2((float)(Size.X * Math.Clamp(p, 0, 1)), h)), UiTheme.Accent);
        }
        if (Badge is { Length: > 0 } badge)
        {
            // Top right: ✓ for watched, the number of unwatched episodes for a show.
            var font = UiTheme.CurrentFont;
            var fs = Mathf.Clamp((int)(Size.Y * 0.06f), 11, 18);
            var tw = font.GetStringSize(badge, HorizontalAlignment.Left, -1, fs).X;
            var h = fs + 10;
            var w = Mathf.Max(h, tw + 14);
            var pill = new Rect2(Size.X - w - 8, 8, w, h);
            if (UiTheme.Dossier)
            {
                // A square tag: ink, hairline, mono figure (inverted for watched).
                var mono = DossierFonts.Numbers;
                tw = mono.GetStringSize(badge, HorizontalAlignment.Left, -1, fs).X;
                w = Mathf.Max(h, tw + 12);
                pill = new Rect2(Mathf.Round(Size.X - w - 8), 8, Mathf.Round(w), h);
                var done = badge == "✓";
                DrawRect(pill, done ? Dossier.Paper : Dossier.Ink0);
                DrawRect(pill.Grow(-0.5f), done ? Dossier.Paper : Dossier.Rule, false, 1);
                DrawString(done ? font : mono, new Vector2(pill.Position.X + (w - tw) / 2, pill.Position.Y + h / 2 + fs * 0.36f), badge, HorizontalAlignment.Left, -1, fs, done ? Dossier.Ink0 : Dossier.Paper);
            }
            else
            {
                var box = new StyleBoxFlat { BgColor = badge == "✓" ? UiTheme.Accent : new Color(0, 0, 0, 0.72f), AntiAliasing = true };
                box.SetCornerRadiusAll((int)(h / 2));
                DrawStyleBox(box, pill);
                DrawString(font, new Vector2(pill.Position.X + (w - tw) / 2, pill.Position.Y + h / 2 + fs * 0.36f), badge, HorizontalAlignment.Left, -1, fs, Colors.White);
            }
        }
        if (OnWatchlist)
        {
            // Top left: a small ribbon.
            var rw = Mathf.Clamp(Size.X * 0.09f, 12, 20);
            var rh = rw * 1.5f;
            var c = UiTheme.Accent;
            DrawPolygon([new Vector2(10, 0), new Vector2(10 + rw, 0), new Vector2(10 + rw, rh), new Vector2(10 + rw / 2, rh - rw * 0.4f), new Vector2(10, rh)], [c, c, c, c, c]);
        }
        if (_focused || _selected)
        {
            var ring = new StyleBoxFlat { DrawCenter = false, BorderColor = _focused ? UiTheme.Accent : UiTheme.Accent with { A = 0.6f }, AntiAliasing = true };
            ring.SetBorderWidthAll(_focused ? 3 : 2);
            ring.SetCornerRadiusAll((int)r);
            if (UiTheme.Dossier)
            {
                ring.SetBorderWidthAll(2);
                ring.AntiAliasing = false;
            }
            DrawStyleBox(ring, rect);
        }
    }

    /// <summary>
    /// The Dossier theme's stand-in for missing artwork: a file card. Raised ink with a hairline
    /// frame, the empty picture area hatched, a reel drawn as a line circle with degree ticks, and
    /// the kind and year as a mono caps code along the top.
    /// </summary>
    private void DrawFileCard(Rect2 rect)
    {
        DrawRect(rect, Dossier.Ink2);
        Dossier.Hatch(this, rect.Grow(-1), Dossier.Rule with { A = 0.28f }, Mathf.Max(7, Mathf.Round(Size.Y / 40)));
        DrawRect(rect.Grow(-0.5f), Dossier.Rule, false, 1);
        var min = Mathf.Min(Size.X, Size.Y);
        if (_glyph.Length > 0 && !_item.Id.StartsWith("person:", StringComparison.Ordinal))
        {
            var c = new Vector2(Size.X / 2, _title != null ? Size.Y * 0.42f : Size.Y / 2);
            var rr = min * (_title != null ? 0.17f : 0.2f);
            DrawCircle(c, rr + 14, Dossier.Ink2);
            Dossier.Gauge(this, c, rr, 0, null);
            // Reel spokes: three windows at 120°.
            for (var i = 0; i < 3; i++)
            {
                var a = -Mathf.Pi / 2 + i * Mathf.Tau / 3;
                var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                DrawCircle(c + d * rr * 0.62f, rr * 0.17f, Dossier.Rule, false, 1, true);
            }
            DrawCircle(c, Mathf.Max(1.5f, rr * 0.06f), Dossier.Paper2);
        }
        else if (_glyph.Length > 0)
        {
            var f = DossierFonts.Display;
            var gs = Mathf.Clamp((int)(min * 0.34f), 18, 90);
            var w = f.GetStringSize(_glyph, HorizontalAlignment.Left, -1, gs).X;
            DrawString(f, new Vector2((Size.X - w) / 2, Size.Y / 2 + gs * 0.3f), _glyph, HorizontalAlignment.Left, -1, gs, Dossier.Paper2);
        }
        if (Size.Y >= 120)
        {
            var kind = _item.Id.StartsWith("person:", StringComparison.Ordinal) ? "PERSON" : _item.Kind switch
            {
                MediaKind.Movie => "FILM",
                MediaKind.Show => "SERIES",
                MediaKind.Episode => "EPISODE",
                MediaKind.Album => "ALBUM",
                MediaKind.Track => "TRACK",
                MediaKind.Artist => "ARTIST",
                _ => "FILE",
            };
            var code = _item.Year is { } y ? $"{kind} · {y}" : kind;
            var fs = Mathf.Clamp((int)(Size.Y * 0.04f), 9, 13);
            // Clear of the watchlist ribbon when there is one.
            var x0 = OnWatchlist ? 14 + Mathf.Clamp(Size.X * 0.09f, 12, 20) : 10;
            DrawString(DossierFonts.Caps, new Vector2(x0, 10 + fs), code, HorizontalAlignment.Left, Size.X - x0 - 10, fs, Dossier.Paper3);
        }
    }
}
