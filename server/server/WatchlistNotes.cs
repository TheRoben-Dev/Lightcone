namespace Lightcone.Web;

/// <param name="Saved">When it went on the watchlist. Null when only a media server's own list has it.</param>
/// <param name="From">The friend who sent it last, with their words in <paramref name="Note"/>.</param>
/// <param name="Votes">For a title Lightcone doesn't have: how many people asked for it.</param>
/// <param name="Arrived">It came to the library after it was saved, and not long ago.</param>
public sealed record WatchlistNote(DateTime? Saved, object? From, string? Note, int? Votes, bool Arrived);

/// <summary>What the Watchlist page says about its titles besides what they are.</summary>
public static class WatchlistNotes
{
    /// <summary>After this many days a title that arrived is an ordinary one.</summary>
    public const int NewDays = 30;

    public static IReadOnlyDictionary<string, WatchlistNote> For(IReadOnlyList<ItemDto> items, Func<string, DateTime?> saved, Func<string, int?> votes,
        IReadOnlyDictionary<string, Message> sent, Func<string, object> by, DateTime? now = null)
    {
        var since = (now ?? DateTime.UtcNow).AddDays(-NewDays);
        return items.DistinctBy(i => i.Id).ToDictionary(i => i.Id, i =>
        {
            var at = saved(i.Id);
            var m = sent.GetValueOrDefault(i.Id);
            var added = DateTime.TryParse(i.Added, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d.ToUniversalTime() : (DateTime?)null;
            return new WatchlistNote(at, m == null ? null : by(m.From), m?.Text, i.NotInLibrary ? votes(i.Id) : null, !i.NotInLibrary && added > since && added > at);
        });
    }
}
