using Lightcone.Web;
using Xunit;

public sealed class GuessesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lc-guesses-").FullName;
    private static readonly SentTitle Dune = new("tmdb:movie:1", "movie", 2021);
    private DateTime _now = new(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);

    public void Dispose() => Directory.Delete(_dir, true);

    private Guesses Make() => new(Path.Combine(_dir, "guesses.json"), () => _now);

    [Fact]
    public void One_guess_for_a_title_that_changes_until_it_is_rated()
    {
        var g = Make();
        var first = g.Make("ann", "bo", Dune, "Dune", null, 7)!;
        // Bo's library may call it something else; it is the same film.
        Assert.Equal(first.Id, g.Make("ann", "bo", new("jf:9", "movie", 2021), "dune", null, 9)!.Id);
        Assert.Equal((first.Id, true), (g.Settle(first.Id, 8)!.Value.Guess.Id, Assert.Single(g.All).Rating == 8));
        Assert.Null(g.Make("ann", "bo", Dune, "Dune", null, 8));
        Assert.Equal(9, Assert.Single(Make().All).Points);
        // A show by the same name, and someone else, are guesses of their own.
        Assert.NotNull(g.Make("ann", "bo", new("x", "show", 2021), "Dune", null, 8));
        Assert.NotNull(g.Make("ann", "cy", Dune, "Dune", null, 8));
        Assert.Null(g.Make("ann", "cy", Dune, "Dune", null, 11));
        Assert.Null(g.Make("ann", "ann", Dune, "Dune", null, 8));
    }

    [Fact]
    public void A_slip_can_be_put_right_for_an_hour_and_is_news_once()
    {
        var g = Make();
        var id = g.Make("ann", "bo", Dune, "Dune", null, 7)!.Id;
        Assert.True(g.Settle(id, 2)!.Value.News);
        Assert.Null(g.Settle(id, 2));
        _now += TimeSpan.FromMinutes(5);
        Assert.False(g.Settle(id, 8)!.Value.News);
        _now += TimeSpan.FromHours(1);
        Assert.Null(g.Settle(id, 1));
        Assert.Equal(8, g.Get(id)!.Rating);
    }

    [Fact]
    public void Kept_to_themselves_it_is_never_told_or_counted()
    {
        var g = Make();
        var id = g.Make("ann", "bo", Dune, "Dune", null, 7)!.Id;
        Assert.False(g.Pass(id, "ann"));
        Assert.True(g.Pass(id, "bo"));
        Assert.Null(g.Settle(id, 7));
        Assert.Null(g.Make("ann", "bo", Dune, "Dune", null, 7));
        Assert.Equal(0, g.Of("ann").Count);
    }

    [Fact]
    public void The_hit_rate_counts_what_is_rated_and_a_deleted_message_does_not_clean_it_up()
    {
        var g = Make();
        foreach (var (who, guess, rating) in new[] { ("bo", 8, 8), ("cy", 8, 9), ("di", 8, 4), ("ed", 8, 0) })
        {
            var id = g.Make("ann", who, Dune, "Dune", null, guess)!.Id;
            g.Settle(id, rating);
            g.Withdraw(id);
        }
        Assert.Equal(new Guesses.Rate(3, 2, 1), g.Of("ann"));
        Assert.Equal(3, g.All.Count);
        g.ForgetAccount("bo");
        Assert.Equal(new Guesses.Rate(2, 1, 0), g.Of("ann"));
    }

    [Theory]
    [InlineData(8, 9, "4½ stars. You guessed 4, half a star off.")]
    [InlineData(1, 1, "Half a star. You guessed ½, spot on.")]
    [InlineData(10, 2, "1 star. You guessed 5, 4 stars off.")]
    public void It_reads_well(int guess, int rating, string words) =>
        Assert.Equal(words, GuessesApi.Words(new Guess("g", "ann", "bo", Dune, "Dune", null, guess, _now, rating)));

    [Fact]
    public void Sent_again_without_a_guess_the_message_keeps_the_one_it_had()
    {
        var m = new Messages(Path.Combine(_dir, "messages"));
        m.Add("ann", "bo", "See it", Dune, "Dune", guess: "g1");
        m.Add("ann", "bo", "Tonight!", Dune, "Dune");
        Assert.Equal("g1", Assert.Single(m.Between("ann", "bo").Messages).Guess);
        Assert.True(m.HasGuess("bo", "ann", "g1"));
    }
}
