using System.Text.Json;
using Lightcone.Host.Library;

namespace Lightcone.Host.Cinema;

/// <summary>
/// The stub a finished movie leaves: title, year, poster, the date it was watched, runtime, a
/// playful seat, a running admission number and (once rated) stars. Titles and posters are kept
/// so a stub still reads right after its source is gone. <c>Marked</c>: printed because the movie
/// was marked watched, not played to the end here. <c>Note</c>: what the person wants to remember.
/// <c>Points</c>: the rating out of ten, half a star each. Stubs from before half stars only have <c>Stars</c>,
/// which stays beside it for versions that know nothing else; read <see cref="Score"/>.
/// </summary>
public sealed record Ticket(string ItemId, string Title, int? Year, string? PosterUrl, DateTime When, double? Runtime, string Seat, int Number,
    int Stars = 0, string? Genre = null, string? Director = null, bool Marked = false, string? Note = null, int Points = 0)
{
    /// <summary>The rating out of ten (0 = none): four whole stars from before are 8.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Score => Rating.Of(Points, Stars);

    public Ticket Rated(int points) => this with { Points = Rating.Clamp(points), Stars = Rating.Stars(points) };
}

/// <summary>Ratings are 0 (none) to 10 points, shown as five stars with halves.</summary>
public static class Rating
{
    public static int Clamp(int points) => Math.Clamp(points, 0, 10);

    /// <summary>In whole stars, rounded up, as it was kept before half stars.</summary>
    public static int Stars(int points) => (Clamp(points) + 1) / 2;

    /// <summary>Points, or the whole stars of something rated (or sent) before there were points.</summary>
    public static int Of(int? points, int stars) => Clamp(points is > 0 ? points.Value : stars * 2);

    /// <summary>The middle one; between two, the half rounds up. Null without any.</summary>
    public static int? Median(IEnumerable<int> points)
    {
        var p = points.Order().ToList();
        return p.Count == 0 ? null : p.Count % 2 == 1 ? p[p.Count / 2] : (p[p.Count / 2 - 1] + p[p.Count / 2] + 1) / 2;
    }
}

/// <summary>Ticket stubs in tickets.json, newest first, plus a one-time backfill from what was already watched.</summary>
public sealed class TicketBox
{
    private readonly string? _file;
    private readonly object _gate = new();
    private State _state;

    private sealed record State(List<Ticket> Tickets, bool Backfilled);

    public TicketBox(string? file)
    {
        _file = file;
        try
        {
            _state = file != null && File.Exists(file) ? JsonSerializer.Deserialize<State>(File.ReadAllText(file)) ?? new([], false) : new([], false);
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            AppLog.Warn($"tickets.json unreadable, starting fresh: {e.Message}");
            _state = new([], false);
        }
    }

    public event Action? Changed;

    /// <summary>Every stub, newest first.</summary>
    public IReadOnlyList<Ticket> All
    {
        get
        {
            lock (_gate)
            {
                return _state.Tickets.OrderByDescending(t => t.When).ToList();
            }
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _state.Tickets.Count;
            }
        }
    }

    /// <summary>The latest stub for a movie.</summary>
    public Ticket? Of(string itemId)
    {
        lock (_gate)
        {
            return _state.Tickets.Where(t => t.ItemId == itemId).MaxBy(t => t.When);
        }
    }

    /// <summary>"Row F · Seat 12": the same for a film on a given day, different on a rewatch.</summary>
    public static string SeatFor(string itemId, DateTime when)
    {
        var h = 17;
        foreach (var c in itemId + when.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))
        {
            h = unchecked(h * 31 + c);
        }
        h = Math.Abs(h % 10000);
        return $"Row {(char)('A' + h % 12)} · Seat {h / 12 % 22 + 1}";
    }

    /// <summary>
    /// A stub for <paramref name="item"/> watched at <paramref name="when"/>. Finishing the same
    /// film twice on one day keeps one stub (stopping in the credits, then letting them run).
    /// </summary>
    public Ticket Add(MediaItem item, DateTime when, bool marked = false)
    {
        Ticket t;
        lock (_gate)
        {
            var day = when.ToLocalTime().Date;
            if (_state.Tickets.FirstOrDefault(x => x.ItemId == item.Id && x.When.ToLocalTime().Date == day) is { } same)
            {
                return same;
            }
            t = Make(item, when, _state.Tickets.Select(x => x.Number).DefaultIfEmpty(0).Max() + 1) with { Marked = marked };
            _state.Tickets.Add(t);
            Save();
        }
        AppLog.Info($"ticket: {item.Id} '{item.Title}' {t.Seat}");
        Changed?.Invoke();
        return t;
    }

    /// <summary>
    /// Takes back the stub a "mark watched" printed in the last day, when the mark is undone (a
    /// mis-tap). Stubs of films played here, and older ones, stay in the collection.
    /// </summary>
    public bool UndoMarked(string itemId, DateTime now)
    {
        lock (_gate)
        {
            var i = _state.Tickets.FindIndex(t => t.ItemId == itemId && t.Marked && now - t.When < TimeSpan.FromDays(1));
            if (i < 0)
            {
                return false;
            }
            _state.Tickets.RemoveAt(i);
            Save();
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>Takes one stub out of the collection for good.</summary>
    public bool Remove(string itemId, int number)
    {
        lock (_gate)
        {
            if (_state.Tickets.RemoveAll(t => t.ItemId == itemId && t.Number == number) == 0)
            {
                return false;
            }
            Save();
        }
        Changed?.Invoke();
        return true;
    }

    private static Ticket Make(MediaItem item, DateTime when, int number) =>
        new(item.Id, item.Title, item.Year, item.PosterUrl, when, item.Duration, SeatFor(item.Id, when), number,
            Genre: item.Genres.FirstOrDefault(), Director: item.Directors.FirstOrDefault());

    /// <summary>Titles have other ids now (see <see cref="Renamed"/>).</summary>
    public void Rename(IReadOnlyDictionary<string, string> ids)
    {
        lock (_gate)
        {
            if (Renamed.In(_state, ids) is not { } next)
            {
                return;
            }
            _state = next;
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Puts stars on a movie's latest stub (0 = none).</summary>
    public void Rate(string itemId, int stars)
    {
        if (Of(itemId) is { } latest)
        {
            Edit(itemId, latest.Number, stars: stars);
        }
    }

    /// <summary>
    /// Changes one stub: its rating (<paramref name="points"/>, or whole <paramref name="stars"/>), its note ("" clears it) or the day it was watched. Null leaves
    /// a part as it is. Returns the stub, or null when there is no such one.
    /// </summary>
    public Ticket? Edit(string itemId, int number, int? stars = null, string? note = null, DateTime? when = null, int? points = null)
    {
        Ticket t;
        lock (_gate)
        {
            var i = _state.Tickets.FindIndex(x => x.ItemId == itemId && x.Number == number);
            if (i < 0)
            {
                return null;
            }
            t = _state.Tickets[i];
            if ((points ?? stars * 2) is { } p)
            {
                t = t.Rated(p);
            }
            if (note != null)
            {
                var text = note.Trim();
                t = t with { Note = text.Length == 0 ? null : text[..Math.Min(text.Length, MaxNote)] };
            }
            if (when is { } w)
            {
                t = t with { When = w };
            }
            _state.Tickets[i] = t;
            Save();
        }
        Changed?.Invoke();
        return t;
    }

    /// <summary>Longest note kept on a stub.</summary>
    public const int MaxNote = 1000;

    /// <summary>
    /// Stubs for movies watched somewhere else since the backfill (Plex on another device, say), so
    /// the collection has everything the library knows was watched. A film that already has a stub,
    /// under this id or the same title and year on another server, gets no second one.
    /// </summary>
    public int CatchUp(MediaLibrary library)
    {
        if (!Backfilled)
        {
            return Backfill(library);
        }
        static string Key(string title, int? year) => $"{title.Trim().ToLowerInvariant()}|{year}";
        var watched = library.All.Where(i => i.Kind == MediaKind.Movie && library.IsWatched(i)).DistinctBy(i => i.Id)
            .Select(i => (Item: i, When: library.LastViewed(i))).Where(x => x.When != null).OrderBy(x => x.When).ToList();
        var added = 0;
        lock (_gate)
        {
            var ids = _state.Tickets.Select(t => t.ItemId).ToHashSet();
            var films = _state.Tickets.Select(t => Key(t.Title, t.Year)).ToHashSet();
            var number = _state.Tickets.Select(t => t.Number).DefaultIfEmpty(0).Max();
            foreach (var (item, when) in watched)
            {
                if (ids.Contains(item.Id) || !films.Add(Key(item.Title, item.Year)))
                {
                    continue;
                }
                _state.Tickets.Add(Make(item, when!.Value, ++number));
                added++;
            }
            if (added > 0)
            {
                Save();
            }
        }
        if (added > 0)
        {
            AppLog.Info($"tickets: {added} caught up from films watched elsewhere");
            Changed?.Invoke();
        }
        return added;
    }

    public bool Backfilled
    {
        get
        {
            lock (_gate)
            {
                return _state.Backfilled;
            }
        }
    }

    /// <summary>
    /// Once: stubs for movies watched before Ticket stubs existed, dated by the finish in
    /// Lightcone's history or the server's last-viewed date, numbered oldest first.
    /// </summary>
    public int Backfill(MediaLibrary library)
    {
        if (!library.All.Any(i => i.Kind == MediaKind.Movie))
        {
            return 0;  // sources not loaded yet: try again later
        }
        var made = new List<(MediaItem Item, DateTime When)>();
        var finished = library.History.Entries.Where(e => e.Kind == MediaKind.Movie && e.Finished > 0)
            .GroupBy(e => e.ItemId).ToDictionary(g => g.Key, g => g.Max(e => e.Day));
        foreach (var movie in library.All.Where(i => i.Kind == MediaKind.Movie).DistinctBy(i => i.Id))
        {
            DateTime? when = finished.TryGetValue(movie.Id, out var day) ? day.ToDateTime(new TimeOnly(21, 0), DateTimeKind.Local) : null;
            if (when == null && library.IsWatched(movie))
            {
                when = library.LastViewed(movie);
            }
            if (when is { } w)
            {
                made.Add((movie, w));
            }
        }
        lock (_gate)
        {
            if (_state.Backfilled)
            {
                return 0;
            }
            var have = _state.Tickets.Select(t => t.ItemId).ToHashSet();
            var add = made.Where(m => !have.Contains(m.Item.Id)).OrderBy(m => m.When).ToList();
            var list = add.Select((m, i) => Make(m.Item, m.When, i + 1)).ToList();
            // Stubs printed so far keep their place after the older ones.
            list.AddRange(_state.Tickets.OrderBy(t => t.When).Select((t, i) => t with { Number = list.Count + i + 1 }));
            _state = new State(list, true);
            Save();
            AppLog.Info($"tickets: backfilled {add.Count} stubs");
        }
        Changed?.Invoke();
        return made.Count;
    }

    private void Save()
    {
        if (_file == null)
        {
            return;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file + ".tmp", JsonSerializer.Serialize(_state));
            File.Move(_file + ".tmp", _file, overwrite: true);
        }
        catch (IOException e)
        {
            AppLog.Warn($"couldn't save tickets: {e.Message}");
        }
    }
}
