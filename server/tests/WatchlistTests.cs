using Lightcone.Host.Library;
using Lightcone.Web;
using Xunit;

public sealed class WatchlistTests : IDisposable
{
    private static readonly DateTime Now = new(2027, 1, 2, 20, 0, 0, DateTimeKind.Utc);
    private readonly string _dir = Directory.CreateTempSubdirectory("lc-watchlist-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static ItemDto Film(string id, DateTime? added, bool here = true) =>
        new(id, id, "movie", null, 2020, null, [], 6000, null, null, null, null, null, null, null, "s", "S", here, false, null, null, true, null, null, !here, [], [], added?.ToString("O"));

    private static WatchlistNote Note(ItemDto i, DateTime? saved, Message? sent = null, int? votes = null) =>
        WatchlistNotes.For([i], _ => saved, _ => votes, sent == null ? new Dictionary<string, Message>() : new() { [i.Id] = sent }, who => who, Now)[i.Id];

    [Fact]
    public void Arrived_means_after_it_was_saved_and_not_long_ago()
    {
        Assert.True(Note(Film("a", Now.AddDays(-1)), Now.AddDays(-9)).Arrived);
        Assert.False(Note(Film("a", Now.AddDays(-9)), Now.AddDays(-1)).Arrived);
        Assert.False(Note(Film("a", Now.AddDays(-40)), Now.AddDays(-90)).Arrived);
        Assert.False(Note(Film("a", Now.AddDays(-1)), null).Arrived);
        Assert.False(Note(Film("a", null), Now.AddDays(-9)).Arrived);
    }

    [Fact]
    public void Says_who_sent_it_and_how_many_want_it()
    {
        var sent = new Message { Id = "1", From = "mia", Text = "Lights off" };
        var n = Note(Film("a", null), Now, sent, 3);
        Assert.Equal(("mia", "Lights off", null), (n.From as string, n.Note, n.Votes));
        Assert.Equal(3, Note(Film("b", null, here: false), Now, votes: 3).Votes);
    }

    [Fact]
    public void A_title_that_lands_in_the_library_keeps_the_day_it_was_saved()
    {
        var file = Path.Combine(_dir, "lists.json");
        var lists = new UserLists(file);
        lists.SetWatchlist("tmdb:movie:1", true);
        var saved = lists.AddedToWatchlist("tmdb:movie:1");
        Thread.Sleep(5);
        lists.SetWatchlist("local:1", true);
        lists.MoveOnWatchlist("tmdb:movie:1", "local:1");
        Assert.Equal(["local:1"], lists.Watchlist());
        Assert.Equal(saved, new UserLists(file).AddedToWatchlist("local:1"));
    }
}
