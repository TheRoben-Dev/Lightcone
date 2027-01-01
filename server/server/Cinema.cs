using Lightcone.Host;
using Lightcone.Host.Cinema;
using Lightcone.Host.Library;
using Lightcone.Host.Lights;
using Lightcone.Playback;

namespace Lightcone.Web;

/// <summary>
/// The cinema around playback, run on the server (the desktop's CinemaDirector): room lights go
/// down as a film starts (halfway for the pre-show), come up over the end credits and dip again
/// for a scene after them, and are put back whenever playback stops or the device goes quiet.
/// "Stay seated" when the markers show a post-credits scene; a ticket stub for each finished movie.
/// Driven by the player's progress reports, so it works the same from every device.
/// </summary>
public sealed class Cinema
{
    private readonly AppHost _host;
    private readonly object _gate = new();
    private string _lights = "up";            // "up", "preshow", "down", "credits"
    private string? _device;                  // the device the lights follow (the last to start a film)
    private string? _for;                     // item the lights were last set for
    private string? _hintFor;
    private DateTime _lastReport = DateTime.MinValue;
    private readonly Timer _watchdog;

    public string? LastError { get; private set; }

    public Cinema(AppHost host)
    {
        _host = host;
        host.Lights.Failed += msg => LastError = msg;
        // A phone locked mid-film stops reporting: bring the lights back up after a while.
        _watchdog = new Timer(_ =>
        {
            lock (_gate)
            {
                if (_lights != "up" && DateTime.UtcNow - _lastReport > TimeSpan.FromMinutes(3))
                {
                    SetLights("up", 3);
                    _for = null;
                }
            }
        }, null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    private AppSettings S => _host.Settings;
    private bool LightsOn => S is { LightsDown: true, RoomLights: true } && _host.Lights.Any;
    private double DimLevel => Math.Clamp(S.RoomDimLevel, 0, 100) / 100.0;
    private double FadeSeconds => Math.Clamp(S.LightsDownSeconds, 1, 30);
    private bool IsFeature(MediaItem item) => item.Kind == MediaKind.Movie || item.Kind == MediaKind.Episode && S.RoomLightsEpisodes;

    public string Lights => _lights;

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
        AppLog.Info($"web lights: {was} -> {state}");
        _ = state switch
        {
            "preshow" => _host.Lights.DimAsync(Math.Max(DimLevel, 0.35), seconds),
            "down" => _host.Lights.DimAsync(DimLevel, seconds),
            _ => _host.Lights.RestoreAsync(seconds),
        };
    }

    /// <summary>What the player should show after a report.</summary>
    public sealed record ReportResult(string? Hint, Ticket? Ticket, bool Review);

    /// <summary>A progress report from a player: drives the lights, the credits and the stubs.</summary>
    public ReportResult Report(string device, MediaItem item, double position, double? duration, string state, bool trailer = false)
    {
        lock (_gate)
        {
            _lastReport = DateTime.UtcNow;
            if (state == "stopped")
            {
                if (_device == device || _device == null)
                {
                    SetLights("up", 3);
                    _for = null;
                }
                return trailer || Extras.Is(item.Id) ? new(null, null, false) : Ended(item, position, duration);
            }
            if (item.Id != _for || _device != device)
            {
                _device = device;
                _for = item.Id;
                if (trailer)
                {
                    SetLights("preshow", FadeSeconds);
                }
                else if (IsFeature(item) && !Extras.Is(item.Id))
                {
                    SetLights("down", FadeSeconds);
                }
                else
                {
                    SetLights("up", 3);
                }
            }
            if (trailer || Extras.Is(item.Id) || !IsFeature(item) || duration is not { } d || d < 600)
            {
                return new(null, null, false);
            }
            string? hint = null;
            if (CinemaLogic.Credits(_host.Library.MarkersOf(item), d) is { } credits && credits.Credits.Start >= d * 0.6)
            {
                var inCredits = position >= credits.Credits.Start && (credits.SceneAt is not { } at || position < at);
                if (inCredits)
                {
                    if (S.CreditsLightsUp && _lights == "down")
                    {
                        SetLights("credits", Math.Clamp(credits.Credits.End - credits.Credits.Start, 8, 30));
                    }
                    if (credits.SceneAfter && S.PostCreditsHint && _hintFor != item.Id)
                    {
                        _hintFor = item.Id;
                        hint = "Stay seated: there's a scene after the credits";
                    }
                }
                else if (_lights == "credits" && (position < credits.Credits.Start - 5 || credits.SceneAt is { } scene && position >= scene))
                {
                    SetLights("down", 2);
                }
            }
            return new(hint, null, false);
        }
    }

    private ReportResult Ended(MediaItem item, double position, double? duration)
    {
        if (item.Kind != MediaKind.Movie)
        {
            return new(null, null, false);
        }
        var watched = ResumePolicy.IsWatched(position, duration) ||
                      duration is { } d && d > 600 && CinemaLogic.Credits(_host.Library.MarkersOf(item), d) is { } c && position >= c.Credits.Start;
        if (!watched)
        {
            return new(null, null, false);
        }
        Ticket? ticket = null;
        if (S.TicketStubs)
        {
            // One stub per film per evening, however many times the player reports the end.
            var last = _host.Tickets.Of(item.Id);
            if (last != null && DateTime.Now - last.When < TimeSpan.FromHours(6))
            {
                return new(null, null, false);
            }
            if (!_host.Tickets.Backfilled)
            {
                _host.Tickets.Backfill(_host.Library);
            }
            ticket = _host.Tickets.Add(item, DateTime.Now);
        }
        return new(null, ticket, S.ReviewCard);
    }

    /// <summary>
    /// The watched mark set by hand. Marking a movie watched counts like finishing it here: its stub
    /// is printed and the player's Review card is asked for. Unmarking takes that stub back.
    /// </summary>
    public ReportResult Mark(MediaItem item, bool on)
    {
        lock (_gate)
        {
            var asks = on && item.Kind == MediaKind.Movie && !_host.Library.IsWatched(item);
            // Older films first, so this one isn't taken for one of them.
            if (asks && S.TicketStubs && !_host.Tickets.Backfilled)
            {
                _host.Tickets.Backfill(_host.Library);
            }
            _host.Library.SetWatched(item, on);
            if (on)
            {
                OffWatchlist(item);
            }
            if (!on)
            {
                _host.Tickets.UndoMarked(item.Id, DateTime.Now);
            }
            if (!asks)
            {
                return new(null, null, false);
            }
            return new(null, S.TicketStubs ? _host.Tickets.Add(item, DateTime.Now, marked: true) : null, S.ReviewCard);
        }
    }

    /// <summary>
    /// A movie or a whole show marked seen is done with: it leaves the watchlist, also where it was saved
    /// before the library had it. One episode leaves its show there. Unmarking doesn't bring it back.
    /// </summary>
    private void OffWatchlist(MediaItem item)
    {
        if (item.Kind is not (MediaKind.Movie or MediaKind.Show))
        {
            return;
        }
        if (_host.Library.OnWatchlist(item))
        {
            _host.Library.SetWatchlist(item, false);
        }
        if (item.TmdbId is { Length: > 0 } number)
        {
            _host.Library.Lists.SetWatchlist(Discover.IdOf(item.Kind, number), false);
        }
    }

    /// <summary>Takes off what was marked seen after it was saved, before marking did that by itself.</summary>
    public void TidyWatchlist()
    {
        lock (_gate)
        {
            var lists = _host.Library.Lists;
            foreach (var id in lists.Watchlist())
            {
                var item = _host.Library.Find(id);
                var seen = item != null ? _host.Library.Progress.WatchedAt(id) : _host.Tickets.Of(id)?.When.ToUniversalTime();
                if (seen > lists.AddedToWatchlist(id))
                {
                    if (item != null)
                    {
                        OffWatchlist(item);
                    }
                    lists.SetWatchlist(id, false);
                }
            }
        }
    }

    /// <summary>
    /// A film Lightcone doesn't have, seen somewhere else on <paramref name="when"/>. Its ticket is
    /// the only record of it, so it's printed whether or not Ticket stubs is on.
    /// </summary>
    public ReportResult Seen(MediaItem film, DateTime when)
    {
        lock (_gate)
        {
            if (!_host.Tickets.Backfilled)
            {
                _host.Tickets.Backfill(_host.Library);
            }
            _host.Library.Lists.SetWatchlist(film.Id, false);
            return new(null, _host.Tickets.Add(film, when, marked: true), S.ReviewCard);
        }
    }

    /// <summary>Puts the lights back (the player closed without a final report, or a test).</summary>
    public void Up()
    {
        lock (_gate)
        {
            SetLights("up", 3);
            _for = null;
        }
    }

    /// <summary>Settings' Test lights for one link, at the chosen dim level.</summary>
    public Task<string?> TestAsync(LightLink link) => _host.Lights.TestAsync(link, DimLevel);

    private readonly UsherDesk _usher = new();

    /// <summary>Usher's pick for a viewer whose clock says <paramref name="now"/> (the server may run in another time zone).</summary>
    public (UsherCard Card, UsherLineup? Lineup)? Usher(DateTime now, UsherChoice choice, bool another = false, bool anotherLineup = false)
    {
        lock (_gate)
        {
            return _usher.Card(_host.Library, S, now, choice, another, Random.Shared) is { } card
                ? (card, _usher.LineupFor(_host.Library, S, now, card, anotherLineup, Random.Shared)) : null;
        }
    }
}
