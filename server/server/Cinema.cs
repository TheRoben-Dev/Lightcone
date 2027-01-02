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
/// "Stay seated" when the markers show a post-credits scene; a ticket stub for each finished movie,
/// and the question how it was after a movie or the last episode of a show.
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
    /// <param name="Show">The show to review when its last episode is what ended; null when it's about the title itself.</param>
    /// <param name="Season">The season of it that ended, in a show with more than one.</param>
    /// <param name="Whole">With a season: the show ended with it, so the question is about the show (and may be turned to the season).</param>
    public sealed record ReportResult(string? Hint, Ticket? Ticket, bool Review, MediaItem? Show = null, SeasonOf? Season = null, bool Whole = false);

    /// <summary>A numbered season of a show in the library. Specials, and episodes without a season, aren't one.</summary>
    public sealed record SeasonOf(int Number, string Title, [property: System.Text.Json.Serialization.JsonIgnore] string? Poster = null)
    {
        public static List<SeasonOf> All(MediaLibrary library, MediaItem show) =>
            library.Seasons(show).Where(x => x.Number > 0 && x.Episodes.Any(e => e.Playable)).Select(x => new SeasonOf(x.Number!.Value, x.Title, x.PosterUrl)).ToList();

        public static SeasonOf? Find(MediaLibrary library, MediaItem show, int number) => All(library, show).FirstOrDefault(x => x.Number == number);
    }

    /// <summary>Episodes that left nothing more to watch of their show, until the player closes on them.</summary>
    private readonly HashSet<string> _completing = [];

    /// <summary>When a show was last asked about, so a player that reports the end twice asks once.</summary>
    private readonly Dictionary<string, DateTime> _askedAbout = [];

    /// <summary>A progress report from a player: kept in the library, then <see cref="Report"/>.</summary>
    public ReportResult Watch(string device, MediaItem item, double position, double? duration, string state)
    {
        lock (_gate)
        {
            var open = item.Kind == MediaKind.Episode && !_host.Library.IsWatched(item);
            _host.Library.Report(item, Counted(item, position, duration, state), duration, state switch { "paused" => PlaybackState.Paused, "stopped" => PlaybackState.Stopped, _ => PlaybackState.Playing });
            // An episode counts as watched a little before it ends; the question waits for the end.
            if (open && _host.Library.IsWatched(item) && (CompletedBy(item) != null || SeasonBy(item) != null))
            {
                _completing.Add(item.Id);
            }
            return Report(device, item, position, duration, state);
        }
    }

    /// <summary>Left during the end credits, an episode is seen, however long those are. In a short one they can start before 90%.</summary>
    private double Counted(MediaItem item, double position, double? duration, string state) =>
        state == "stopped" && item.Kind == MediaKind.Episode && duration is { } d && !ResumePolicy.IsWatched(position, d)
            && _host.Library.MarkersOf(item).Any(m => m is { Kind: Marker.Credits, Final: true } && m.Start >= d * 0.7 && position >= m.Start) ? d : position;

    /// <summary>
    /// The show this episode is the last unseen one of, or null. Specials, and filler someone has
    /// Lightcone pass over, don't hold a show open.
    /// </summary>
    private MediaItem? CompletedBy(MediaItem episode)
    {
        var lib = _host.Library;
        if (episode.Kind != MediaKind.Episode || episode.ParentId == null || lib.Find(episode.ParentId) is not { Kind: MediaKind.Show } show)
        {
            return null;
        }
        var all = lib.Children(show.Id).Where(e => e.Playable).ToList();
        if (episode.Season == 0 && all.Any(e => e.Season != 0))
        {
            return null;
        }
        return all.All(e => e.Id == episode.Id || e.Season == 0 && episode.Season != 0 || !lib.Wanted(e) || lib.IsWatched(e)) ? show : null;
    }

    /// <summary>
    /// The season this episode is the last unseen one of, or null. A show with a single season has none:
    /// that is the show.
    /// </summary>
    private SeasonOf? SeasonBy(MediaItem episode)
    {
        var lib = _host.Library;
        return episode is { Kind: MediaKind.Episode, Season: > 0, ParentId: not null } && lib.Find(episode.ParentId) is { Kind: MediaKind.Show } show
            && lib.Children(show.Id).Where(e => e.Playable && e.Season == episode.Season).All(e => e.Id == episode.Id || !lib.Wanted(e) || lib.IsWatched(e))
            && SeasonOf.All(lib, show) is { Count: > 1 } all ? all.FirstOrDefault(x => x.Number == episode.Season) : null;
    }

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
        var inCredits = duration is { } d && d > 600 && CinemaLogic.Credits(_host.Library.MarkersOf(item), d) is { } c && position >= c.Credits.Start;
        if (item.Kind == MediaKind.Episode)
        {
            // Seen again, an episode of a finished show asks nothing.
            var ended = _completing.Remove(item.Id) || inCredits && !_host.Library.IsWatched(item);
            if (!ended || !S.ReviewCard || item.ParentId == null || _host.Library.Find(item.ParentId) is not { } show)
            {
                return new(null, null, false);
            }
            // One question at a time: the end of the show is asked about as the show.
            var (whole, season) = (CompletedBy(item) != null, SeasonBy(item));
            var about = whole ? show.Id : $"{show.Id}|{season?.Number}";
            if (!whole && season == null || _askedAbout.TryGetValue(about, out var at) && DateTime.UtcNow - at < TimeSpan.FromHours(6))
            {
                return new(null, null, false);
            }
            _askedAbout[about] = DateTime.UtcNow;
            return new(null, null, true, show, season, whole);
        }
        if (item.Kind != MediaKind.Movie)
        {
            return new(null, null, false);
        }
        var watched = ResumePolicy.IsWatched(position, duration) || inCredits;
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
    /// A whole show or season, or the last unseen episode of one, asks for the Review card too, without a stub.
    /// </summary>
    /// <param name="season">Only this season of a show (<see cref="ShowSeason.Key"/>).</param>
    public ReportResult Mark(MediaItem item, bool on, int? season = null)
    {
        lock (_gate)
        {
            if (!on)
            {
                Unmark(item, season);
                _host.Tickets.UndoMarked(item.Id, DateTime.Now);
                return new(null, null, false);
            }
            if (item.Kind == MediaKind.Show)
            {
                return MarkShow(item, season);
            }
            var fresh = !_host.Library.IsWatched(item);
            var asks = fresh && item.Kind == MediaKind.Movie;
            var (show, ended) = fresh ? (CompletedBy(item), SeasonBy(item)) : (null, null);
            // Older films first, so this one isn't taken for one of them.
            if (asks && S.TicketStubs && !_host.Tickets.Backfilled)
            {
                _host.Tickets.Backfill(_host.Library);
            }
            _host.Library.SetWatched(item, true);
            OffWatchlist(item);
            if (!asks)
            {
                return show == null && ended == null ? new(null, null, false)
                    : new(null, null, S.ReviewCard, show ?? _host.Library.Find(item.ParentId!), ended, show != null);
            }
            return new(null, S.TicketStubs ? _host.Tickets.Add(item, DateTime.Now, marked: true) : null, S.ReviewCard);
        }
    }

    private ReportResult MarkShow(MediaItem show, int? key)
    {
        var lib = _host.Library;
        var was = lib.Seen(show);
        var part = key is { } k ? lib.Seasons(show).FirstOrDefault(x => x.Key == k) : null;
        if (key != null && part == null)
        {
            return new(null, null, false);
        }
        // What was seen already keeps the day it was.
        var fresh = (part?.Episodes ?? lib.Children(show.Id)).Where(e => !lib.IsWatched(e)).ToList();
        foreach (var e in fresh)
        {
            lib.SetWatched(e, true);
        }
        if (part == null)
        {
            lib.SetWatched(show, true);
        }
        var whole = !was && lib.Seen(show);
        if (part == null || whole)
        {
            OffWatchlist(show);
        }
        var season = part is { Number: > 0 } && fresh.Any(e => e.Playable) && SeasonOf.All(lib, show) is { Count: > 1 } all ? all.FirstOrDefault(x => x.Number == part.Number) : null;
        return whole || season != null ? new(null, null, S.ReviewCard, show, season, whole) : new(null, null, false);
    }

    /// <summary>Not seen and not started: a title, every episode of a show, or those of one season.</summary>
    private void Unmark(MediaItem item, int? season)
    {
        var lib = _host.Library;
        var episodes = item.Kind != MediaKind.Show ? [item]
            : season is { } k ? lib.Seasons(item).FirstOrDefault(x => x.Key == k)?.Episodes ?? [] : lib.Children(item.Id);
        foreach (var e in episodes)
        {
            _completing.Remove(e.Id);
            if (e == item || lib.IsWatched(e) || lib.PositionOf(e) != null)
            {
                lib.SetWatched(e, false);
            }
        }
        if (item.Kind == MediaKind.Show && season == null)
        {
            lib.SetWatched(item, false);
        }
        else if ((item.Kind == MediaKind.Show ? item : item.ParentId == null ? null : lib.Find(item.ParentId)) is { Kind: MediaKind.Show } show)
        {
            lib.ForgetMark(show);
        }
    }

    /// <summary>Back to the start: a movie or episode that was begun, or all of a show or season. No ticket goes with it.</summary>
    public void Reset(MediaItem item, int? season = null)
    {
        lock (_gate)
        {
            Unmark(item, season);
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
