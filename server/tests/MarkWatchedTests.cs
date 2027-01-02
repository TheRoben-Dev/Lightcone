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

    private (MediaItem Show, List<MediaItem> Episodes) Unseen()
    {
        var lib = _host.Library;
        var show = lib.Section(MediaKind.Show).First(s => lib.Children(s.Id).Count(e => e.Playable && e.Season != 0) > 1);
        var eps = lib.Children(show.Id).Where(e => e.Playable && e.Season != 0).ToList();
        foreach (var e in lib.Children(show.Id))
        {
            lib.SetWatched(e, false);
        }
        lib.SetWatched(show, false);
        return (show, eps);
    }

    private Cinema.ReportResult Play(MediaItem e)
    {
        Assert.False(_cinema.Watch("tv", e, 5, 1500, "playing").Review);
        Assert.False(_cinema.Watch("tv", e, 1490, 1500, "playing").Review); // watched by now, but still on screen
        return _cinema.Watch("tv", e, 1495, 1500, "stopped");
    }

    [Fact]
    public void The_last_episode_asks_about_the_show_once_and_prints_no_ticket()
    {
        var (show, eps) = Unseen();
        foreach (var e in eps.SkipLast(1))
        {
            Assert.False(Play(e).Review);
        }
        var r = Play(eps[^1]);
        Assert.True(r.Review);
        Assert.Equal(show.Id, r.Show!.Id);
        Assert.Null(r.Ticket);
        Assert.False(_cinema.Watch("tv", eps[^1], 1495, 1500, "stopped").Review);
        Assert.False(Play(eps[0]).Review);   // seeing one again
        Assert.False(Play(eps[^1]).Review);
    }

    [Fact]
    public void Marking_a_show_or_its_last_episode_asks_about_the_show()
    {
        var (show, eps) = Unseen();
        var r = _cinema.Mark(show, true);
        Assert.True(r.Review);
        Assert.Equal(show.Id, r.Show!.Id);
        Assert.Null(r.Ticket);
        Assert.All(eps, e => Assert.True(_host.Library.IsWatched(e)));
        Assert.False(_cinema.Mark(show, true).Review);

        Unseen();
        Assert.False(_cinema.Mark(eps[^1], true).Review);
        foreach (var e in eps.Skip(1).SkipLast(1))
        {
            Assert.False(_cinema.Mark(e, true).Review);
        }
        Assert.Equal(show.Id, _cinema.Mark(eps[0], true).Show!.Id);

        Unseen();
        _host.SaveSettings(_host.Settings with { ReviewCard = false });
        Assert.False(_cinema.Mark(show, true).Review);
    }

    [Theory]
    [InlineData("null", false)]                                                                               // it ended
    [InlineData("""{"season_number":2,"episode_number":4,"air_date":"2027-01-09"}""", true)]                   // next week's
    [InlineData("""{"season_number":2,"episode_number":3,"air_date":"2027-01-02","episode_type":"finale"}""", false)] // today's, seen already
    [InlineData("""{"season_number":2,"episode_number":3,"air_date":"2027-01-02"}""", true)]                   // today's, more after it
    [InlineData("""{"season_number":3,"episode_number":1,"air_date":"2027-09-01"}""", false)]                  // a season far off
    [InlineData("""{"season_number":3,"episode_number":1,"air_date":"2027-01-08"}""", true)]                   // numbered otherwise, out soon
    public void A_season_still_coming_out_waits_for_its_last_episode(string next, bool more)
    {
        using var d = System.Text.Json.JsonDocument.Parse($$"""{"next_episode_to_air":{{next}},"seasons":[{"season_number":2,"episode_count":8}]}""");
        Assert.Equal(more, Discover.MoreToCome(d.RootElement, [(1, 1), (2, 1), (2, 2), (2, 3)], new DateTime(2027, 1, 2)));
    }

    [Fact]
    public void Marking_a_title_seen_takes_it_off_the_watchlist()
    {
        var lib = _host.Library;
        var show = lib.Section(MediaKind.Show).First();
        var episode = lib.Seasons(show)[0].Episodes[0];
        lib.SetWatchlist(_movie, true);
        lib.SetWatchlist(show, true);
        _cinema.Mark(_movie, true);
        Assert.False(lib.OnWatchlist(_movie));
        _cinema.Mark(_movie, false);
        Assert.False(lib.OnWatchlist(_movie)); // unmarking doesn't put it back
        _cinema.Mark(episode, true);
        Assert.True(lib.OnWatchlist(show)); // one episode isn't the show
        _cinema.Mark(show, true);
        Assert.False(lib.OnWatchlist(show));

        // Saved again to see it again: it stays until it's marked anew.
        lib.SetWatchlist(show, true);
        _cinema.TidyWatchlist();
        Assert.True(lib.OnWatchlist(show));

        // A film Lightcone doesn't have.
        var film = new MediaItem { Id = "tmdb:movie:9002", Title = "Somewhere Else", Kind = MediaKind.Movie, SourceId = "tmdb", SourceName = "TMDB" };
        lib.Lists.SetWatchlist(film.Id, true);
        _cinema.Seen(film, DateTime.Now.AddDays(-3));
        Assert.False(lib.Lists.OnWatchlist(film.Id));

        // Marked before marking cleared the list by itself: gone the next time it's opened.
        lib.Lists.SetWatchlist("tmdb:movie:9003", true);
        _host.Tickets.Add(film with { Id = "tmdb:movie:9003" }, DateTime.Now.AddSeconds(1), marked: true);
        _cinema.TidyWatchlist();
        Assert.False(lib.Lists.OnWatchlist("tmdb:movie:9003"));
    }

    [Fact]
    public void Films_watched_elsewhere_get_a_ticket_once()
    {
        var tickets = _host.Tickets;
        tickets.CatchUp(_host.Library); // first run: the backfill
        Assert.True(tickets.Backfilled);
        var before = tickets.Count;
        _host.Library.SetWatched(_movie, true);
        Assert.Equal(1, tickets.CatchUp(_host.Library));
        Assert.Equal(0, tickets.CatchUp(_host.Library));
        Assert.Equal(before + 1, tickets.Count);
        Assert.Equal(tickets.Count, tickets.All.Select(t => t.Number).Distinct().Count());
    }

    [Fact]
    public void A_memory_keeps_its_note_stars_and_day()
    {
        var t = _cinema.Mark(_movie, true).Ticket!;
        var day = new DateTime(2019, 5, 4, 20, 30, 0, DateTimeKind.Local);
        Assert.NotNull(_host.Tickets.Edit(t.ItemId, t.Number, stars: 5, note: "  With Alex, in the rain. ", when: day));
        // A later viewing of the same film is its own memory.
        var again = _host.Tickets.Add(_movie, DateTime.Now);
        Assert.NotEqual(t.Number, again.Number);
        var old = _host.Tickets.Edit(t.ItemId, t.Number)!;
        Assert.Equal((5, "With Alex, in the rain.", day), (old.Stars, old.Note, old.When));
        Assert.Equal(0, again.Stars);
        Assert.Null(_host.Tickets.Edit(t.ItemId, t.Number, note: " ")!.Note);
        Assert.Null(_host.Tickets.Edit("nope", 1, stars: 3));
    }

    [Fact]
    public void A_film_seen_at_the_cinema_counts_like_the_others()
    {
        var film = new MediaItem { Id = "tmdb:movie:9001", Title = "Doomsday Test", Kind = MediaKind.Movie, Year = 2026, SourceId = "tmdb", SourceName = "TMDB", Duration = 9600, Genres = ["Testing"] };
        // Its ticket is the only record, so it prints with stubs switched off too.
        _host.SaveSettings(_host.Settings with { TicketStubs = false });
        var before = WatchStats.Compute(_host.Library);
        var r = _cinema.Seen(film, DateTime.Now);
        Assert.True(r.Review);
        Assert.True(r.Ticket!.Marked);
        _host.Tickets.Rate(film.Id, 4);
        Assert.Equal(4, _host.Tickets.Of(film.Id)!.Stars);
        Assert.Equal(r.Ticket.Number, _cinema.Seen(film, DateTime.Now).Ticket!.Number); // twice in a day: one ticket

        var after = WatchStats.Compute(_host.Library, elsewhere: [r.Ticket]);
        Assert.Equal(before.MoviesWatched + 1, after.MoviesWatched);
        Assert.Equal(before.HoursWatched + 9600 / 3600.0, after.HoursWatched, 3);
        Assert.True(after.HoursThisWeek > before.HoursThisWeek);

        // Once the library has it and it's watched there, it isn't counted twice.
        _host.Library.SetWatched(_movie, true);
        var same = r.Ticket with { Title = _movie.Title.ToUpperInvariant(), Year = _movie.Year };
        Assert.Equal(WatchStats.Compute(_host.Library).MoviesWatched, WatchStats.Compute(_host.Library, elsewhere: [same]).MoviesWatched);

        Assert.True(_host.Tickets.Remove(film.Id, r.Ticket.Number));
        Assert.False(_host.Tickets.Remove(film.Id, r.Ticket.Number));
        Assert.Null(_host.Tickets.Of(film.Id));
    }
}
