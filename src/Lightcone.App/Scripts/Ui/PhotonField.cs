using Godot;

namespace Lightcone.App.Ui;

/// <summary>
/// The Dossier theme's wallpaper: a dot-matrix night sky. A halftone planet hangs low on the
/// right, struck by the projector's light cone coming in from the booth at the top left; where
/// the light leaves the planet it splits into rays, one of them signal red. Stars and a faint
/// nebula fill the rest of the matrix.
/// <para>
/// Everything but the red ray is pre-rendered once per window size into a texture (a byte
/// buffer, no per-dot draw calls), so the idle UI pays nothing for it. The red ray is a handful
/// of dots that drift outward on an 8 s loop at 10 Hz; it holds still while media plays, the
/// window is in the background, or animations are off.
/// </para>
/// </summary>
public partial class PhotonField : Control
{
    private const double LoopSeconds = 8;
    private const double Tick = 0.1;

    private readonly TextureRect _image = new() { MouseFilter = MouseFilterEnum.Ignore, StretchMode = TextureRect.StretchModeEnum.Keep };
    private readonly Control _ray = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly bool _animate;
    private Vector2I _rendered;
    private double _t;
    private double _acc;
    private double _resizeWait = -1;
    private bool _paused;

    // Layout in the current size (set by Render).
    private float _pitch = 6;
    private Vector2 _rayFrom;
    private Vector2 _rayDir;

    public bool Paused
    {
        get => _paused;
        set
        {
            _paused = value;
            SetProcess(!value);
        }
    }

    public PhotonField(bool animate)
    {
        _animate = animate;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _image.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _ray.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_image);
        AddChild(_ray);
        _ray.Draw += DrawRay;
        Resized += () => _resizeWait = _rendered == Vector2I.Zero ? 0 : 0.25;
    }

    public override void _Ready()
    {
        Render();
        // Settled position for the still frame: the ray's dots sit a third of the way along.
        _t = LoopSeconds / 3;
    }

    public override void _Process(double delta)
    {
        if (_resizeWait >= 0)
        {
            _resizeWait -= delta;
            if (_resizeWait < 0)
            {
                Render();
            }
        }
        if (!_animate || !Anim.Enabled)
        {
            return;
        }
        _t = (_t + delta) % LoopSeconds;
        _acc += delta;
        if (_acc >= Tick)
        {
            _acc %= Tick;
            _ray.QueueRedraw();
        }
    }

    private static float Hash(int x, int y, int salt)
    {
        unchecked
        {
            var h = (uint)(x * 374761393 + y * 668265263 + salt * 2147483647);
            h = (h ^ (h >> 13)) * 1274126177;
            h ^= h >> 16;
            return (h & 0xffffff) / (float)0x1000000;
        }
    }

    private static float Noise(float x, float y, int salt)
    {
        var ix = Mathf.FloorToInt(x);
        var iy = Mathf.FloorToInt(y);
        var fx = x - ix;
        var fy = y - iy;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);
        var a = Mathf.Lerp(Hash(ix, iy, salt), Hash(ix + 1, iy, salt), fx);
        var b = Mathf.Lerp(Hash(ix, iy + 1, salt), Hash(ix + 1, iy + 1, salt), fx);
        return Mathf.Lerp(a, b, fy);
    }

    private void Render()
    {
        if (Size.X < 64 || Size.Y < 64)
        {
            return;  // not laid out yet; Resized brings it back
        }
        var size = new Vector2I((int)Size.X, (int)Size.Y);
        if (size == _rendered)
        {
            return;
        }
        _rendered = size;
        var (w, h) = (size.X, size.Y);
        var unit = h / 800f;
        var pitch = Math.Max(4, Mathf.RoundToInt(6 * unit));
        _pitch = pitch;
        var buf = new byte[w * h * 4];
        var ground = Dossier.Ink0;
        for (var i = 0; i < buf.Length; i += 4)
        {
            buf[i] = (byte)(ground.R * 255);
            buf[i + 1] = (byte)(ground.G * 255);
            buf[i + 2] = (byte)(ground.B * 255);
            buf[i + 3] = 255;
        }

        void Dot(int cx, int cy, int s, Color c)
        {
            if (s <= 0)
            {
                return;
            }
            var x0 = cx - s / 2;
            var y0 = cy - s / 2;
            for (var y = Math.Max(0, y0); y < Math.Min(h, y0 + s); y++)
            {
                for (var x = Math.Max(0, x0); x < Math.Min(w, x0 + s); x++)
                {
                    var o = (y * w + x) * 4;
                    // Lighten only: overlapping layers never darken each other.
                    buf[o] = Math.Max(buf[o], (byte)(c.R * 255));
                    buf[o + 1] = Math.Max(buf[o + 1], (byte)(c.G * 255));
                    buf[o + 2] = Math.Max(buf[o + 2], (byte)(c.B * 255));
                }
            }
        }

        Color Tone(float v) => ground.Lerp(Dossier.Paper2, Mathf.Clamp(v, 0, 1));

        // The planet, the beam that strikes it and the rays that leave it.
        var planet = new Vector2(w * 0.66f, h * 0.5f);
        var radius = h * 0.19f;
        var booth = new Vector2(-w * 0.06f, h * 0.12f);
        var toPlanet = (planet - booth).Normalized();
        var span = (planet - booth).Length();
        var light = -toPlanet;  // the lit side faces the booth
        var light3 = new Vector3(light.X, light.Y, 1.1f).Normalized();
        var rayAngles = new[] { -0.30f, -0.16f, -0.04f, 0.08f, 0.21f, 0.36f };
        const int redRay = 4;
        _rayFrom = planet + toPlanet.Rotated(rayAngles[redRay]) * radius;
        _rayDir = toPlanet.Rotated(rayAngles[redRay]);
        var rayDirs = rayAngles.Select(a => toPlanet.Rotated(a)).ToArray();

        var cols = w / pitch + 1;
        var rows = h / pitch + 1;
        for (var gy = 0; gy < rows; gy++)
        {
            for (var gx = 0; gx < cols; gx++)
            {
                var cx = gx * pitch + pitch / 2;
                var cy = gy * pitch + pitch / 2;
                var p = new Vector2(cx, cy);

                // The matrix itself: every cell holds a faint dot.
                var v = 0.03f;
                var s = 1;

                // Nebula: a slow diagonal drift of brighter cells.
                var n = Noise(cx / (190f * unit), cy / (150f * unit), 3) * 0.65f + Noise(cx / (70f * unit), cy / (60f * unit), 4) * 0.35f;
                var band = Mathf.Exp(-Mathf.Pow((cy / (float)h - 0.2f - cx / (float)w * 0.5f) / 0.2f, 2));
                v += Mathf.Max(0, n - 0.46f) * 0.6f * band;

                // Stars: sparse, a few bright ones a size up.
                var star = Hash(gx, gy, 11);
                if (star > 0.986f)
                {
                    var mag = (star - 0.986f) / 0.014f;
                    v = Mathf.Max(v, 0.25f + mag * 0.75f);
                    s = mag > 0.85f ? 2 : 1;
                }

                // The light cone from the booth: sparse dots that thicken as it nears the planet.
                var d = p - booth;
                var along = d.Dot(toPlanet);
                if (along > 0 && along < span)
                {
                    var across = Mathf.Abs(d.Cross(toPlanet));
                    var half = 4 * unit + along / span * radius * 0.9f;
                    var inCone = 1 - Mathf.Clamp(across / half, 0, 1);
                    if (inCone > 0)
                    {
                        var dens = Mathf.Pow(inCone, 0.8f) * (0.1f + 0.9f * Mathf.Pow(along / span, 1.2f));
                        if (Hash(gx, gy, 23) < dens)
                        {
                            v = Mathf.Max(v, 0.1f + 0.5f * dens);
                        }
                    }
                }

                // The planet: halftone, dot size from the light on its surface (dithered so the
                // steps between sizes don't band).
                var q = (p - planet) / radius;
                var r2 = q.LengthSquared();
                if (r2 < 1)
                {
                    var normal = new Vector3(q.X, q.Y, Mathf.Sqrt(1 - r2));
                    var tone = Mathf.Pow(Mathf.Max(0, normal.Dot(light3)), 1.6f);
                    s = Math.Clamp((int)(1 + tone * (pitch - 2) + (Hash(gx, gy, 57) - 0.5f) * 0.9f), 1, Math.Max(1, pitch - 2));
                    v = 0.1f + 0.48f * tone;
                }
                else if (r2 < 1.16f)
                {
                    // Thin atmosphere rim on the lit side.
                    var rim = Mathf.Max(0, q.Normalized().Dot(light)) * (1 - (r2 - 1) / 0.16f);
                    v = Mathf.Max(v, rim * 0.38f);
                }
                else
                {
                    // The rays fanning out of the far side (the red one is drawn live, on top).
                    var e = p - planet;
                    if (e.Dot(toPlanet) > 0)
                    {
                        for (var i = 0; i < rayDirs.Length; i++)
                        {
                            if (i == redRay)
                            {
                                continue;
                            }
                            var a = e.Dot(rayDirs[i]);
                            var off = Mathf.Abs(e.Cross(rayDirs[i]));
                            if (a > 0 && off < pitch * 0.5f + Mathf.Max(0, a - radius) * 0.02f)
                            {
                                var fade = Mathf.Clamp(1 - (a - radius) / (w * 0.5f), 0, 1);
                                if (Hash(gx, gy, 31 + i) < 0.5f + 0.5f * fade)
                                {
                                    v = Mathf.Max(v, 0.1f + 0.5f * fade);
                                }
                            }
                        }
                    }
                }

                Dot(cx, cy, s, Tone(v));
            }
        }

        var img = Image.CreateFromData(w, h, false, Image.Format.Rgba8, buf);
        if (_image.Texture is ImageTexture tex && tex.GetSize() == new Vector2(w, h))
        {
            tex.Update(img);
        }
        else
        {
            _image.Texture = ImageTexture.CreateFromImage(img);
        }
        _ray.QueueRedraw();
    }

    /// <summary>The red ray: dots on the matrix, brightest in a pulse that drifts outward over 8 s.</summary>
    private void DrawRay()
    {
        if (_rendered == Vector2I.Zero)
        {
            return;
        }
        var pitch = _pitch;
        var phase = (float)(_t / LoopSeconds);
        var reach = Size.Y * 0.95f;
        var seen = new HashSet<Vector2>();
        for (var a = pitch; a < reach; a += pitch)
        {
            var p = _rayFrom + _rayDir * a;
            if (p.X > Size.X || p.Y > Size.Y || p.X < 0 || p.Y < 0)
            {
                break;
            }
            // Snap to the matrix so the ray reads as lit cells, not a smooth line.
            var cell = new Vector2(Mathf.Floor(p.X / pitch) * pitch + pitch / 2f, Mathf.Floor(p.Y / pitch) * pitch + pitch / 2f);
            if (!seen.Add(cell))
            {
                continue;
            }
            var u = a / reach;
            var fade = 1 - u;
            // The pulse: a soft band of brighter dots travelling outward and wrapping.
            var dist = Mathf.PosMod(u - phase, 1f);
            var pulse = Mathf.Exp(-Mathf.Pow(Mathf.Min(dist, 1 - dist) / 0.08f, 2));
            var alpha = Mathf.Clamp(fade * (0.35f + 0.55f * pulse), 0, 0.9f);
            var s = pulse > 0.5f ? 3 : 2;
            _ray.DrawRect(new Rect2(Mathf.Round(cell.X - s / 2f), Mathf.Round(cell.Y - s / 2f), s, s), Dossier.Signal with { A = alpha });
        }
    }
}
