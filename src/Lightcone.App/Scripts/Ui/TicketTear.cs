using Godot;

namespace Lightcone.App.Ui;

/// <summary>
/// The usher tears your ticket, in 3D. A copy of the stub renders into a texture, which is laid
/// on two finely divided paper sheets in their own 3D world, lined up pixel for pixel with the
/// stub on screen. "ADMITTED" is stamped as the ticket gives under the press. The poster half then
/// rips off along the perforation with a ragged, fibrous edge, curls toward you as it lets go,
/// turns over to show the back of the paper and drops out of view under gravity. The half you
/// keep recoils and floats off. Lit by a soft key light, so the curl reads as paper, not a flat
/// card. Runs over everything in a canvas layer, then frees itself.
/// </summary>
public partial class TicketTear : CanvasLayer
{
    private const float Px = 0.01f;  // world units per pixel
    private static Shader? _shader;

    private const string Code = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, depth_draw_opaque, blend_mix;
        uniform sampler2D paper : source_color, filter_linear;
        uniform vec2 urange = vec2(0.0, 1.0);  // texture u at this sheet's left and right edge
        uniform float tear_u = 0.5;            // texture u of the perforation
        uniform float side = 1.0;              // -1: the torn-off half (u < tear), +1: the half you keep
        uniform float jag = 0.006;             // how far the rip wanders from the perforation, in u
        uniform float px_u = 0.001;            // one source pixel, in u
        uniform float curl = 0.0;              // 0 flat .. 1 curled toward the viewer
        uniform float alpha = 1.0;
        uniform vec3 back = vec3(0.93, 0.89, 0.81);
        varying float lift;

        float hash(float x) { return fract(sin(x * 127.1) * 43758.5453); }
        float noise(float x) { float i = floor(x); float f = fract(x); f = f * f * (3.0 - 2.0 * f); return mix(hash(i), hash(i + 1.0), f); }
        // Where the rip runs at height v: the perforation, wandering a little, fibrous at fine scale.
        float rip(float v) { return tear_u + jag * ((noise(v * 23.0) - 0.5) * 1.3 + (noise(v * 140.0) - 0.5) * 0.7); }

        void vertex() {
            // Origin is on the perforation. Bend the sheet up toward the camera, more the further from it.
            float s = abs(VERTEX.x);
            float k = curl * 0.55;
            VERTEX.z += k * s * s;
            float slope = 2.0 * k * s * sign(VERTEX.x);
            NORMAL = normalize(vec3(-slope, 0.0, 1.0));
            lift = k * s * s;
        }

        void fragment() {
            vec2 uv = vec2(mix(urange.x, urange.y, UV.x), UV.y);
            float e = rip(uv.y);
            float d = (uv.x - e) * side;  // > 0 on this sheet's side of the rip
            if (d < 0.0) discard;
            vec4 c = texture(paper, uv);
            if (c.a < 0.03) discard;
            vec3 col = FRONT_FACING ? c.rgb : back * 0.92;
            // Torn fibres: the paper shows lighter and a touch rough right at the rip.
            float fibre = 1.0 - smoothstep(0.0, 2.2 * px_u, d);
            col = mix(col, vec3(1.0, 0.99, 0.97), fibre * 0.55 * (0.6 + 0.4 * hash(uv.y * 900.0)));
            // Soft key light from above left, plus a little ambient; facing away from it darkens.
            vec3 n = normalize(NORMAL) * (FRONT_FACING ? 1.0 : -1.0);
            // Normalised so a flat sheet is exactly as bright as the stub on screen (no jump at the hand-over).
            vec3 l = normalize(vec3(-0.35, 0.55, 0.9));
            float lit = clamp(0.55 + 0.45 * max(dot(n, l), 0.0) / l.z, 0.0, 1.06);
            ALBEDO = col * lit;
            ALPHA = c.a * alpha;
        }
        """;

    private readonly TicketStub _stub;
    private readonly Action _done;
    private readonly SubViewport _paperView = new() { TransparentBg = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
    private readonly SubViewport _view = new()
    {
        OwnWorld3D = true,
        TransparentBg = true,
        Msaa3D = Viewport.Msaa.Msaa4X,
        RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
    };
    private readonly Node3D _ticket = new();
    private readonly Node3D _torn = new();
    private readonly Node3D _kept = new();
    private ShaderMaterial _tornMat = null!;
    private ShaderMaterial _keptMat = null!;
    private TicketStub _copy = null!;
    private float _w;
    private float _h;
    private float _tearX;  // pixels from the stub's left edge

    private TicketTear(TicketStub stub, Action done)
    {
        _stub = stub;
        _done = done;
        Layer = 90;
    }

    /// <summary>Tears <paramref name="stub"/>, then runs <paramref name="done"/> (at once with animations off).</summary>
    public static void Play(TicketStub stub, Action done)
    {
        if (!Anim.Enabled || !stub.IsInsideTree())
        {
            done();
            return;
        }
        stub.GetTree().Root.AddChild(new TicketTear(stub, done));
    }

    public override void _Ready()
    {
        _shader ??= new Shader { Code = Code };
        var screen = GetViewport().GetVisibleRect().Size;
        var rect = _stub.GetGlobalRect();
        _w = rect.Size.X;
        _h = rect.Size.Y;
        _tearX = _stub.TearU * _w;

        // The paper: a second stub rendered at twice the size, so the texture stays crisp in close-up.
        const int ss = 2;
        _paperView.Size = new Vector2I((int)(_w * ss), (int)(_h * ss));
        AddChild(_paperView);
        _paperView.CanvasTransform = Transform2D.Identity.Scaled(new Vector2(ss, ss));
        _copy = new TicketStub(_stub.Ticket, _stub.Small) { Size = new Vector2(_w, _h) };
        _paperView.AddChild(_copy);

        // The 3D view over the whole screen, the camera placed so z = 0 is one pixel per Px.
        _view.Size = new Vector2I((int)screen.X, (int)screen.Y);
        AddChild(_view);
        var fov = 28f;
        var camera = new Camera3D { Fov = fov, Near = 0.05f, Far = 100, KeepAspect = Camera3D.KeepAspectEnum.Height };
        camera.Position = new Vector3(0, 0, screen.Y * Px / 2 / Mathf.Tan(Mathf.DegToRad(fov / 2)));
        _view.AddChild(camera);
        camera.Current = true;
        _view.AddChild(_ticket);

        // The ticket's centre in world space; the halves hang off the perforation.
        var centre = rect.GetCenter();
        _ticket.Position = new Vector3((centre.X - screen.X / 2) * Px, -(centre.Y - screen.Y / 2) * Px, 0);
        var seam = new Vector3((_tearX - _w / 2) * Px, 0, 0);
        _torn.Position = seam;
        _kept.Position = seam;
        _ticket.AddChild(_torn);
        _ticket.AddChild(_kept);
        var overlap = 10f;  // pixels each sheet reaches past the perforation, for the rip to wander in
        _tornMat = Sheet(_torn, 0, _tearX + overlap, -1);
        _keptMat = Sheet(_kept, _tearX - overlap, _w, 1);

        var shown = new TextureRect
        {
            Texture = _view.GetTexture(),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Size = screen,
        };
        AddChild(shown);
        Run();
    }

    /// <summary>One sheet covering source pixels <paramref name="x0"/>..<paramref name="x1"/>, its origin on the perforation.</summary>
    private ShaderMaterial Sheet(Node3D parent, float x0, float x1, float side)
    {
        var width = (x1 - x0) * Px;
        var mesh = new PlaneMesh
        {
            Size = new Vector2(width, _h * Px),
            Orientation = PlaneMesh.OrientationEnum.Z,
            SubdivideWidth = 40,
            SubdivideDepth = 12,
            CenterOffset = new Vector3((x0 + x1) / 2 * Px - _tearX * Px, 0, 0),
        };
        var mat = new ShaderMaterial { Shader = _shader };
        mat.SetShaderParameter("paper", _paperView.GetTexture());
        mat.SetShaderParameter("urange", new Vector2(x0 / _w, x1 / _w));
        mat.SetShaderParameter("tear_u", _tearX / _w);
        mat.SetShaderParameter("side", side);
        mat.SetShaderParameter("px_u", 1f / _w);
        mat.SetShaderParameter("jag", 4.5f / _w);
        var back = TicketStub.PaperColor;
        mat.SetShaderParameter("back", new Vector3(back.R, back.G, back.B));
        parent.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        return mat;
    }

    private async void Run()
    {
        // Let the copy render twice before the real stub hides, so nothing blinks.
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (!IsInstanceValid(_stub))
        {
            Finish();
            return;
        }
        _stub.Modulate = Colors.White with { A = 0 };
        var tween = CreateTween();
        tween.TweenMethod(Callable.From<float>(Stamp), 0f, 1f, 0.42);
        tween.TweenInterval(0.16);
        tween.TweenCallback(Callable.From(() => Feedback.Play(Cue.Move)));
        tween.TweenMethod(Callable.From<float>(Rip), 0f, 1f, 1.05);
        tween.TweenCallback(Callable.From(Finish));
    }

    /// <summary>The stamp comes down: the ticket gives a little under it and tips back, the ink lands.</summary>
    private void Stamp(float t)
    {
        var press = Mathf.Sin(Mathf.Clamp(t / 0.55f, 0, 1) * Mathf.Pi);
        _ticket.Position = _ticket.Position with { Z = -0.18f * press };
        _ticket.Rotation = new Vector3(-0.05f * press, 0.025f * press, 0);
        _copy.SetStamp(Ease(Mathf.Clamp((t - 0.18f) / 0.5f, 0, 1)));
    }

    /// <summary>The rip: the poster half peels, curls, flips and falls; the kept half recoils and drifts off.</summary>
    private void Rip(float t)
    {
        // Peel first (the paper holds, then lets go along the perforation), then gravity takes it.
        var peel = Ease(Mathf.Clamp(t / 0.35f, 0, 1));
        var fall = Mathf.Clamp((t - 0.22f) / 0.78f, 0, 1);
        _tornMat.SetShaderParameter("curl", peel * 0.9f + fall * 0.4f);
        _torn.Rotation = new Vector3(0.9f * fall, -0.55f * peel - 1.9f * fall * fall, 0.22f * peel + 0.5f * fall);
        _torn.Position = new Vector3(
            (_tearX - _w / 2) * Px - 0.18f * peel - 0.9f * fall,
            -0.05f * peel - 7.5f * fall * fall,
            0.35f * peel + 0.6f * fall);
        _tornMat.SetShaderParameter("alpha", 1 - Mathf.SmoothStep(0.55f, 1f, fall));

        // The half you keep: a small recoil as the paper lets go, then it lifts toward you and goes.
        var recoil = Mathf.Sin(Mathf.Clamp(t / 0.4f, 0, 1) * Mathf.Pi) * (1 - t);
        var away = Ease(Mathf.Clamp((t - 0.45f) / 0.55f, 0, 1));
        _kept.Rotation = new Vector3(-0.12f * away, 0.18f * away, 0.045f * recoil - 0.04f * away);
        _kept.Position = new Vector3((_tearX - _w / 2) * Px + 0.06f * recoil + 0.35f * away, 0.55f * away, 0.9f * away);
        _keptMat.SetShaderParameter("curl", 0.12f * recoil);
        _keptMat.SetShaderParameter("alpha", 1 - away);
    }

    private static float Ease(float t) => 1 - Mathf.Pow(1 - t, 3);

    private void Finish()
    {
        if (!IsQueuedForDeletion())
        {
            QueueFree();
            _done();
        }
    }
}
