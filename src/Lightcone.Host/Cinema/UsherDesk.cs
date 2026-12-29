using Lightcone.Host.Library;

namespace Lightcone.Host.Cinema;

/// <summary>When the film has to be over: a moment, any length, or (neither) the usual for this time of day.</summary>
public sealed record UsherChoice(DateTime? By = null, bool Any = false)
{
    public static readonly UsherChoice Usual = new();
    public static readonly UsherChoice AnyLength = new(null, true);
}

/// <summary>
/// Usher's pick as Home shows it. <see cref="Film"/> is null when nothing unwatched is short enough;
/// <see cref="ShortestEndsAt"/> then says when the shortest film would end. <see cref="By"/> is null for any length.
/// </summary>
public sealed record UsherCard(MediaItem? Film, DateTime? EndsAt, DateTime? By, bool LateShow, bool Evening,
    IReadOnlyList<DateTime> Times, DateTime? ShortestEndsAt = null);

/// <summary>A line-up with its timetable, breaks included.</summary>
public sealed record UsherLineup(string Title, string Why, IReadOnlyList<UsherSlot> Slots, DateTime EndsAt);

public sealed record UsherSlot(MediaItem Film, DateTime StartsAt, DateTime EndsAt);

/// <summary>
/// Usher's pick: one unwatched film that is over in time. By day any length goes until a time is
/// chosen; in the evening the usual end applies, and past it a short film (the late show). The pick
/// holds for an hour so Home doesn't reshuffle, but its end time always counts from now, and a pick
/// that no longer fits is replaced. All times are on the viewer's clock.
/// </summary>
public sealed class UsherDesk
{
    /// <summary>Getting settled before the film starts.</summary>
    public const int SettleMinutes = 5;

    /// <summary>A trailer in the pre-show, roughly.</summary>
    public const double TrailerMinutes = 2.5;

    /// <summary>Between the films of a line-up.</summary>
    public const int BreakMinutes = 10;

    /// <summary>A window this long gets a line-up as well as a film.</summary>
    public const int LineupMinutes = 210;

    private const int LateMinutes = 100;

    /// <summary>Spare minutes wanted when picking, so the pick still fits a while later.</summary>
    private const int SlackMinutes = 10;

    private string? _film;
    private string _key = "";
    private DateTime _pickedAt;
    private readonly List<string> _skips = [];

    public static bool IsEvening(DateTime now) => now.Hour is >= 17 or < 5;

    /// <summary>Whether a time chosen now says when evenings usually end (rather than when this film has to).</summary>
    public static bool IsEveningHabit(DateTime now, DateTime by) => IsEvening(now) && (by.Hour is >= 20 or < 5);

    /// <summary>Times worth offering: half-hours from an hour ahead, then whole hours, up to twelve hours away.</summary>
    public static IReadOnlyList<DateTime> Times(DateTime now)
    {
        var half = TimeSpan.FromMinutes(30).Ticks;
        var t = new DateTime((now.AddHours(1).Ticks + half - 1) / half * half);
        var times = new List<DateTime>();
        for (; t <= now.AddHours(12); t = t.AddMinutes(30))
        {
            if (t <= now.AddHours(5) || t.Minute == 0)
            {
                times.Add(t);
            }
        }
        return times;
    }

    /// <summary>When a film started now is over: settling in, trailers (not when resuming) and what's left of it. Null without a running time.</summary>
    public static DateTime? EndsAt(MediaLibrary library, MediaItem film, DateTime now, int trailers)
    {
        if (film.Duration is not { } length || length <= 0)
        {
            return null;
        }
        var position = library.PositionOf(film);
        var before = SettleMinutes + (position == null ? Math.Clamp(trailers, 0, 3) * TrailerMinutes : 0);
        return now.AddMinutes(before).AddSeconds(Math.Max(0, length - (position ?? 0)));
    }

    public UsherCard? Card(MediaLibrary library, AppSettings settings, DateTime now, UsherChoice choice, bool another, Random rng)
    {
        var evening = IsEvening(now);
        DateTime? by = null;
        var late = false;
        if (choice.By is { } chosen && chosen > now)
        {
            by = chosen;
        }
        else if (!choice.Any && evening)
        {
            var end = CinemaLogic.ParseEndBy(settings.UsherEndBy);
            var minutes = CinemaLogic.MinutesUntil(now, end);
            by = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0).AddMinutes(now.Second > 0 ? minutes + 1 : minutes);
            late = minutes <= 0;
        }

        DateTime? Ends(MediaItem film) => EndsAt(library, film, now, settings.PreShowTrailers);
        var limit = late ? now.AddMinutes(LateMinutes + SettleMinutes) : by;
        bool Fits(MediaItem film, int slack = 0) => limit is not { } l || Ends(film) is { } e && e.AddMinutes(slack) <= l;
        MediaItem? Pick(ICollection<string> skip) =>
            library.Surprise(rng, movies: true, shows: false, skip: skip, fits: f => Fits(f, SlackMinutes))
            ?? library.Surprise(rng, movies: true, shows: false, skip: skip, fits: f => Fits(f));

        var key = late ? "late" : by?.ToString("s") ?? "any";
        var held = _film != null ? library.Find(_film) : null;
        if (another && held != null)
        {
            _skips.Add(held.Id);
        }
        if (another || held == null || key != _key || now - _pickedAt > TimeSpan.FromHours(1) || now < _pickedAt ||
            library.IsWatched(held) || !Fits(held))
        {
            var last = held?.Id;
            held = Pick(_skips);
            if (held == null && _skips.Count > 0)
            {
                _skips.Clear();  // went round them all: start over, with the current one last
                held = (last != null ? Pick([last]) : null) ?? Pick([]);
            }
            _film = held?.Id;
            _key = key;
            _pickedAt = now;
        }

        var times = Times(now).ToList();
        if (by is { } b && !late && !times.Contains(b))
        {
            times.Add(b);
            times.Sort();
        }
        if (held != null)
        {
            return new UsherCard(held, Ends(held), by, late, evening, times);
        }
        // Nothing fits: say so and keep the choice of times, unless there's nothing to watch at all.
        var shortest = library.All.Where(i => i.Kind == MediaKind.Movie && i.Playable && !library.IsWatched(i))
            .Select(Ends).Where(e => e != null).Min();
        return shortest == null ? null : new UsherCard(null, null, by, late, evening, times, shortest);
    }

    private Lineup? _lineup;
    private string _lineupKey = "";
    private readonly List<string> _lineupSkips = [];

    /// <summary>
    /// Films to fill a long window with, in order; null when the window is short or open-ended, or
    /// nothing good fits. Held until it no longer fits or its films are watched, not by the hour:
    /// back on Home after the first film, the rest is still there.
    /// </summary>
    public UsherLineup? LineupFor(MediaLibrary library, AppSettings settings, DateTime now, UsherCard card, bool another, Random rng)
    {
        if (card.By is not { } by || card.LateShow)
        {
            return null;
        }
        IReadOnlyList<UsherSlot> Timetable(IReadOnlyList<MediaItem> films)
        {
            var slots = new List<UsherSlot>();
            var t = now;
            foreach (var film in films)
            {
                // Trailers only run before the first film; the later ones follow a break.
                var end = slots.Count == 0 ? EndsAt(library, film, now, settings.PreShowTrailers) ?? now : t.AddSeconds(film.Duration ?? 0);
                slots.Add(new UsherSlot(film, t, end));
                t = end.AddMinutes(BreakMinutes);
            }
            return slots;
        }

        var key = by.ToString("s");
        var left = _lineupKey == key && _lineup != null
            ? _lineup.Films.Where(f => library.Find(f.Id) != null && !library.IsWatched(f)).ToList() : [];
        if (another && _lineup != null)
        {
            _lineupSkips.Add(_lineup.Key);
        }
        if (another || left.Count < 2 || Timetable(left)[^1].EndsAt > by)
        {
            _lineup = null;
            if ((by - now).TotalMinutes < LineupMinutes)
            {
                return null;
            }
            var room = (by - now).TotalSeconds - 60 * (SettleMinutes + SlackMinutes + Math.Clamp(settings.PreShowTrailers, 0, 3) * TrailerMinutes);
            _lineup = library.SuggestLineup(rng, room, BreakMinutes * 60, _lineupSkips);
            if (_lineup == null && _lineupSkips.Count > 0)
            {
                _lineupSkips.Clear();
                _lineup = library.SuggestLineup(rng, room, BreakMinutes * 60);
            }
            _lineupKey = key;
            if (_lineup == null)
            {
                return null;
            }
            left = [.. _lineup.Films];
        }
        var slots = Timetable(left);
        return new UsherLineup(_lineup!.Title, _lineup.Why, slots, slots[^1].EndsAt);
    }
}
