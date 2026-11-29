using Godot;

namespace Lightcone.App.Ui;

/// <summary>
/// Cinema touches on the menu sounds: the duck while something plays glides in over Lights
/// down's time instead of snapping (same -12 dB as before, never a second duck on top), and the
/// optional projector hum: a soft, flickering motor-and-shutter loop in the menus and on pause,
/// silent while a film plays, at the menu-sound level and well under it.
/// </summary>
public partial class Feedback
{
    /// <summary>0 = no duck, 1 = the full <see cref="DuckDb"/>.</summary>
    private float _duck;

    private AudioStreamPlayer? _hum;
    private float _humLevel;  // 0..1, faded

    /// <summary>The hum sits this far under the menu sounds.</summary>
    public const float HumDb = -14f;

    private static Lightcone.Host.AppSettings? Settings => Main.Instance?.Host?.Settings;

    public override void _Process(double delta)
    {
        var svc = Playback.PlayerService.Instance;
        var playing = svc is { Active: true, Paused: false };
        var s = Settings;
        var target = playing ? 1f : 0f;
        // Lights down: the menus fade under the film over the same seconds as the screen and the room.
        var rate = s is { LightsDown: true } && playing ? 1f / Math.Max(1, s.LightsDownSeconds) : 6f;
        _duck = Mathf.MoveToward(_duck, target, (float)delta * rate);

        var humOn = s is { ProjectorHum: true } && Volume > 0 && !playing && Main.Instance?.Visible != false;
        _humLevel = Mathf.MoveToward(_humLevel, humOn ? 1f : 0f, (float)delta * (humOn ? 0.5f : 2.5f));
        if (_humLevel > 0.001f)
        {
            if (_hum == null)
            {
                _hum = new AudioStreamPlayer { Stream = HumLoop() };
                AddChild(_hum);
            }
            if (!_hum.Playing)
            {
                _hum.Play();
            }
            _hum.VolumeDb = LevelDb(Volume) + HumDb + Mathf.LinearToDb(_humLevel);
        }
        else if (_hum is { Playing: true })
        {
            _hum.Stop();
        }
    }

    private static AudioStreamWav? _humWav;

    /// <summary>Four seconds that loop seamlessly: a 50 Hz motor drone, the 24 fps shutter flutter and a little tape hiss.</summary>
    private static AudioStreamWav HumLoop()
    {
        if (_humWav != null)
        {
            return _humWav;
        }
        const float length = 4f;
        var n = (int)(length * Rate);
        var buf = new float[n];
        var rng = new Random(35);
        var lp = 0f;
        for (var i = 0; i < n; i++)
        {
            var t = i / (float)Rate;
            // Whole cycles in 4 s (50, 100, 24 Hz) so the loop point is silent.
            var motor = MathF.Sin(MathF.Tau * 50 * t) * 0.35f + MathF.Sin(MathF.Tau * 100 * t) * 0.18f + MathF.Sin(MathF.Tau * 150 * t) * 0.06f;
            var shutter = 0.75f + 0.25f * MathF.Sin(MathF.Tau * 24 * t);
            lp += ((float)(rng.NextDouble() * 2 - 1) - lp) * 0.08f;  // soft hiss
            buf[i] = (motor * shutter + lp * 0.5f) * 0.5f;
        }
        _humWav = Wav(buf);
        _humWav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
        _humWav.LoopBegin = 0;
        _humWav.LoopEnd = n;
        return _humWav;
    }
}
