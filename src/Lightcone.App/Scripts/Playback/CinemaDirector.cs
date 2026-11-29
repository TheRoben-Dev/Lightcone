using Godot;
using Lightcone.App.Screens;
using Lightcone.Host;
using Lightcone.Host.Cinema;
using Lightcone.Host.Library;

namespace Lightcone.App.Playback;

/// <summary>
/// Runs the cinema around playback: room lights go down as a film starts (halfway for the
/// pre-show), come back up over the end credits (and dip again for a scene after them), and are
/// put back whenever playback stops; "Stay seated" when the markers show a post-credits scene;
/// a ticket stub for each finished movie, then the Review card once the player has closed.
/// </summary>
public partial class CinemaDirector : Node
{
    public static CinemaDirector? Instance { get; private set; }

    private static AppHost Host => Main.Instance.Host!;
    private static PlayerService Svc => PlayerService.Instance;

    private string? _for;            // item the lights were last set for
    private string _lights = "up";   // "up", "preshow", "down", "credits"
    private string? _hintFor;
    private MediaItem? _review;
    private Ticket? _reviewTicket;
    private double _reviewWait = -1;

    public override void _EnterTree() => Instance = this;

    public override void _Ready()
    {
        Svc.Ended += (item, pos, dur, finished) => Callable.From(() => OnEnded(item, pos, dur, finished)).CallDeferred();
        Host.Lights.Failed += msg => Callable.From(() => Main.Instance.Toast("Room lights: " + msg)).CallDeferred();
    }

    /// <summary>Room lights take part (on, and something linked with a room chosen).</summary>
    private static bool LightsOn => Host.Settings is { LightsDown: true, RoomLights: true } && Host.Lights.Any;

    private static double DimLevel => Math.Clamp(Host.Settings.RoomDimLevel, 0, 100) / 100.0;

    private static double FadeSeconds => Math.Clamp(Host.Settings.LightsDownSeconds, 1, 30);

    /// <summary>Movies, plus episodes when that's turned on; never music.</summary>
    private static bool IsFeature(MediaItem item) =>
        item.SourceId != PlayerService.ExtraSource && (item.Kind == MediaKind.Movie || item.Kind == MediaKind.Episode && Host.Settings.RoomLightsEpisodes);

    private void SetLights(string state, double seconds)
    {
        if (state == _lights)
        {
            return;
        }
        var was = _lights;
        _lights = state;
        if (!LightsOn && state != "up")
        {
            return;
        }
        AppLog.Info($"lights: {was} -> {state}");
        _ = state switch
        {
            "preshow" => Host.Lights.DimAsync(Math.Max(DimLevel, 0.35), seconds),
            "down" => Host.Lights.DimAsync(DimLevel, seconds),
            _ => Host.Lights.RestoreAsync(seconds),
        };
    }

    public override void _Process(double delta)
    {
        PreShow.Tick(delta);
        var cur = Svc.Current;
        if (cur == null)
        {
            if (_lights != "up" && !PreShow.Active)
            {
                SetLights("up", 3);
            }
            _for = null;
            TickReview(delta);
            return;
        }
        if (cur.Id != _for)
        {
            _for = cur.Id;
            if (PreShow.Active && cur.SourceId == PlayerService.ExtraSource)
            {
                SetLights("preshow", FadeSeconds);
            }
            else if (IsFeature(cur))
            {
                SetLights("down", FadeSeconds);
            }
            else if (_lights != "up")
            {
                SetLights("up", 3);
            }
        }
        if (!IsFeature(cur) || Svc.Duration is not { } d || d < 600)
        {
            return;
        }
        // The end credits: lights up across them, "Stay seated" if a scene follows, a dip for it.
        if (CinemaLogic.Credits(Host.Library.MarkersOf(cur), d) is not { } credits || credits.Credits.Start < d * 0.6)
        {
            return;
        }
        var pos = Svc.Position;
        var inCredits = pos >= credits.Credits.Start && (credits.SceneAt is not { } at || pos < at);
        if (inCredits)
        {
            if (Host.Settings.CreditsLightsUp && _lights == "down")
            {
                SetLights("credits", Math.Clamp(credits.Credits.End - credits.Credits.Start, 8, 30));
            }
            if (credits.SceneAfter && Host.Settings.PostCreditsHint && _hintFor != cur.Id)
            {
                _hintFor = cur.Id;
                Main.Instance.Toast("Stay seated: there's a scene after the credits");
            }
        }
        else if (_lights == "credits" && (pos < credits.Credits.Start - 5 || credits.SceneAt is { } scene && pos >= scene))
        {
            SetLights("down", 2);  // seeked back into the film, or the post-credits scene starts
        }
    }

    private void OnEnded(MediaItem item, double position, double? duration, bool finished)
    {
        if (item.Kind != MediaKind.Movie || item.SourceId is PlayerService.ExtraSource or "file")
        {
            return;
        }
        var watched = finished || Lightcone.Playback.ResumePolicy.IsWatched(position, duration) ||
                      duration is { } d && d > 600 && CinemaLogic.Credits(Host.Library.MarkersOf(item), d) is { } c && position >= c.Credits.Start;
        if (!watched)
        {
            return;
        }
        var s = Host.Settings;
        Ticket? ticket = null;
        if (s.TicketStubs)
        {
            if (!Host.Tickets.Backfilled)
            {
                Host.Tickets.Backfill(Host.Library);
            }
            ticket = Host.Tickets.Add(item, DateTime.Now);
        }
        if (s.ReviewCard || ticket != null)
        {
            _review = item;
            _reviewTicket = ticket;
            _reviewWait = 0.6;  // once the player is gone
        }
    }

    private void TickReview(double delta)
    {
        if (_review == null || _reviewWait < 0)
        {
            return;
        }
        _reviewWait -= delta;
        if (_reviewWait > 0 || Main.Instance.TopOrNull is PlayerScreen or null)
        {
            return;
        }
        var item = _review;
        var ticket = _reviewTicket;
        _review = null;
        _reviewTicket = null;
        _reviewWait = -1;
        Main.Instance.Push(new ReviewPage(item, ticket, Host.Settings.ReviewCard));
    }

    /// <summary>Settings' Test lights for one link.</summary>
    public static async Task<string?> TestAsync(Lightcone.Host.Lights.LightLink link) =>
        await Host.Lights.TestAsync(link, DimLevel);
}
