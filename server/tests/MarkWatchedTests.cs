using Lightcone.Host;
using Lightcone.Host.Library;
using Lightcone.Web;
using Xunit;

public sealed class MarkWatchedTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lc-mark-" + Guid.NewGuid().ToString("N"));
    private readonly AppHost _host;
    private readonly Cinema _cinema;
    private readonly MediaItem _movie;

    public MarkWatchedTests()
    {
        // A fresh AppHost starts on the sample library.
        _host = new AppHost(new WebOptions { DataDir = _dir, WebRoot = _dir }.AppPaths());
        _cinema = new Cinema(_host);
        _movie = _host.Library.Section(MediaKind.Movie).First(m => !_host.Library.IsWatched(m));
    }

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Marking_a_movie_prints_a_ticket_asks_for_stars_and_counts_in_the_stats()
    {
        var before = WatchStats.Compute(_host.Library);
        var r = _cinema.Mark(_movie, true);
        Assert.True(r.Review);
        Assert.Equal(_movie.Id, r.Ticket!.ItemId);
        Assert.Single(_host.Tickets.All, t => t.ItemId == _movie.Id);
        var after = WatchStats.Compute(_host.Library);
        Assert.Equal(before.MoviesWatched + 1, after.MoviesWatched);
        Assert.True(after.HoursThisWeek > before.HoursThisWeek);

        // Already watched: nothing more to ask, and no second ticket.
        var again = _cinema.Mark(_movie, true);
        Assert.False(again.Review);
        Assert.Null(again.Ticket);
        Assert.Single(_host.Tickets.All, t => t.ItemId == _movie.Id);
    }

    [Fact]
    public void Unmarking_takes_back_only_the_marked_ticket()
    {
        _cinema.Mark(_movie, true);
        _cinema.Mark(_movie, false);
        Assert.False(_host.Library.IsWatched(_movie));
        Assert.Null(_host.Tickets.Of(_movie.Id));

        // Played to the end here: that ticket stays.
        _host.Tickets.Add(_movie, DateTime.Now);
        _cinema.Mark(_movie, true);
        _cinema.Mark(_movie, false);
        Assert.NotNull(_host.Tickets.Of(_movie.Id));
    }

    [Fact]
    public void Episodes_and_switched_off_settings_stay_quiet()
    {
        var episode = _host.Library.All.First(i => i.Kind == MediaKind.Episode && !_host.Library.IsWatched(i));
        var e = _cinema.Mark(episode, true);
        Assert.False(e.Review);
        Assert.Null(e.Ticket);
        Assert.True(_host.Library.IsWatched(episode));

        _host.SaveSettings(_host.Settings with { TicketStubs = false, ReviewCard = false });
        var m = _cinema.Mark(_movie, true);
        Assert.False(m.Review);
        Assert.Null(m.Ticket);
        Assert.True(_host.Library.IsWatched(_movie));
    }
}
