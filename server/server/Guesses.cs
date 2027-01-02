using Lightcone.Host.Cinema;

namespace Lightcone.Web;

/// <summary>What someone thinks a friend will give a title they sent them.</summary>
/// <param name="Points">The guess, out of ten like every rating.</param>
/// <param name="Rating">What the friend gave it; 0 while they haven't.</param>
/// <param name="Passed">The friend keeps their rating to themselves.</param>
public sealed record Guess(string Id, string From, string To, SentTitle Sent, string Title, string? Poster, int Points, DateTime At, int Rating = 0, DateTime? RatedAt = null, bool Passed = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Open => Rating == 0 && !Passed;

    /// <summary>In points: 1 is half a star.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Off => Math.Abs(Rating - Points);

    /// <summary>The same title, whichever server each of them has it from.</summary>
    public bool Is(string id, string kind, string title, int? year) =>
        Sent.Kind == kind && (Sent.Id == id || Sent.Year == year && string.Equals(Title, title, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Guessed ratings (guesses.json): one for each title between two people, settled by the first rating after it.</summary>
public sealed class Guesses(string file, Func<DateTime>? now = null) : Shelf<Guess>(file)
{
    /// <summary>A guess this close is a hit: half a star.</summary>
    public const int Near = 1;

    /// <summary>With fewer than this, a hit rate would say nothing.</summary>
    public const int Least = 3;

    /// <summary>So long a slip of the finger on the stars can still be put right.</summary>
    public static readonly TimeSpan Slip = TimeSpan.FromHours(1);

    private DateTime Now => now?.Invoke() ?? DateTime.UtcNow;

    public sealed record Rate(int Count, int Hits, int Spot);

    public Guess? Get(string? id) => id == null ? null : All.FirstOrDefault(g => g.Id == id);

    public Guess? Between(string from, string to, SentTitle sent, string title) =>
        All.FirstOrDefault(g => g.From == from && g.To == to && g.Is(sent.Id, sent.Kind, title, sent.Year));

    /// <summary>A guess, or a new number for the one still open. Null when it is too late for that.</summary>
    public Guess? Make(string from, string to, SentTitle sent, string title, string? poster, int points)
    {
        lock (Gate)
        {
            if (points is < 1 or > 10 || from == to)
            {
                return null;
            }
            var had = Between(from, to, sent, title);
            if (had is { Open: false })
            {
                return null;
            }
            var g = had == null ? new Guess(Social.NewId(), from, to, sent, title, poster, points, Now) : had with { Points = points };
            Put([.. Rows.Where(x => x.Id != g.Id), g]);
            return g;
        }
    }

    /// <summary>The friend rated it. True in <c>News</c> the first time; a correction soon after only changes the number. Null when nothing changed.</summary>
    public (Guess Guess, bool News)? Settle(string id, int rating)
    {
        lock (Gate)
        {
            var i = Rows.FindIndex(g => g.Id == id);
            if (i < 0 || rating is < 1 or > 10 || Rows[i] is var g && (g.Passed || g.Rating == rating || g.RatedAt is { } at && Now - at > Slip))
            {
                return null;
            }
            var next = Rows[i] with { Rating = rating, RatedAt = Rows[i].RatedAt ?? Now };
            var news = Rows[i].Open;
            Put([.. Rows.Take(i), next, .. Rows.Skip(i + 1)]);
            return (next, news);
        }
    }

    /// <summary>The friend keeps it to themselves. False when it isn't theirs to say, or not any more.</summary>
    public bool Pass(string id, string to)
    {
        lock (Gate)
        {
            if (Rows.FirstOrDefault(g => g.Id == id) is not { Open: true } g || g.To != to)
            {
                return false;
            }
            Put(Rows.Select(x => x.Id == id ? g with { Passed = true } : x).ToList());
            return true;
        }
    }

    /// <summary>The message it went with was taken back. What is settled stays, or bad guesses could be deleted away.</summary>
    public void Withdraw(string id)
    {
        lock (Gate)
        {
            if (Rows.Any(g => g.Id == id && g.Open))
            {
                Put(Rows.Where(g => g.Id != id).ToList());
            }
        }
    }

    public Rate Of(string from)
    {
        var mine = All.Where(g => g.From == from && g.Rating > 0).ToList();
        return new(mine.Count, mine.Count(g => g.Off <= Near), mine.Count(g => g.Off == 0));
    }

    public void ForgetAccount(string accountId)
    {
        lock (Gate)
        {
            Put(Rows.Where(g => g.From != accountId && g.To != accountId).ToList());
        }
    }
}

/// <summary>Guessing what a friend will give a title. Until they rated it they know that there is a guess, never what it is.</summary>
public static class GuessesApi
{
    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    public static void Map(WebApplication app, ServerContext s)
    {
        // Who a guess can be made for, before a title is sent. Only friends who follow each other are in it.
        app.MapGet("/api/guesses", async (HttpContext ctx, string id) =>
        {
            var me = Me(ctx);
            if (await MessagesApi.TitleAsync(s, id, ctx.RequestAborted) is not { } t)
            {
                return Results.Ok(new { });
            }
            return Results.Ok(s.Social.Following(me.Id).Where(x => s.Accounts.Get(x) != null && MessagesApi.MayWrite(s, me.Id, x)).ToDictionary(x => x, x =>
            {
                var had = s.Guesses.Between(me.Id, x, t.Sent, t.Title);
                return new { points = had is { Open: true } ? had.Points : 0, closed = had is { Open: false } ? "guessed" : Known(s, me.Id, x, t) ? "rated" : null };
            }));
        });

        // For the rating screens: who is going to know, before the stars are given.
        app.MapGet("/api/guesses/waiting", (HttpContext ctx, string id) =>
        {
            var (kind, title, year) = Cur.Host.Library.Find(id) is { } i ? (i.Kind == Lightcone.Host.Library.MediaKind.Show ? "show" : "movie", i.Title, i.Year)
                : Cur.Host.Tickets.Of(id) is { } t ? ("movie", t.Title, t.Year) : (id.Contains(":tv:") ? "show" : "movie", "", (int?)null);
            return Results.Ok(About(s, Me(ctx), id, kind, title, year).Where(g => g.Open).Select(g => new { g.Id, by = SocialApi.By(s, g.From) }));
        });

        // "Keep my rating to myself".
        app.MapPost("/api/guesses/{id}/pass", (HttpContext ctx, string id) =>
        {
            if (!s.Guesses.Pass(id, Me(ctx).Id) || s.Guesses.Get(id) is not { } g)
            {
                return Error("That guess isn't here any more.", 404);
            }
            MessagesApi.TellBoth(s, g.From, g.To);
            return Results.Ok();
        });

        // They had rated it before the guess was made, and show it now.
        app.MapPost("/api/guesses/{id}/show", (HttpContext ctx, string id) =>
        {
            var me = Me(ctx);
            if (s.Guesses.Get(id) is not { Open: true } g || g.To != me.Id || !MessagesApi.MayWrite(s, g.From, g.To))
            {
                return Error("That guess isn't here any more.", 404);
            }
            if (Mine(s, me, g) is not (> 0 and var points))
            {
                return Error("Rate it first.");
            }
            Settle(s, me, [g], points);
            return Results.Ok();
        });
    }

    /// <summary>They shared a rating of it where this person can see it: nothing left to guess.</summary>
    private static bool Known(ServerContext s, string me, string friend, MessagesApi.TitleToSend t) =>
        s.Social.MaySee(me, friend) && s.Social.Reviews.Any(r => r.AccountId == friend && r.Shared && r.Season == null && r.Score > 0 && Same(r, t.Sent, t.Title));

    private static bool Same(Review r, SentTitle sent, string title) =>
        r.Kind == sent.Kind && (r.ItemId == sent.Id || r.Year == sent.Year && string.Equals(r.Title, title, StringComparison.OrdinalIgnoreCase));

    /// <summary>Puts the guess down for a title that is being sent. Null when there can't be one.</summary>
    internal static Guess? Make(ServerContext s, Account me, string to, MessagesApi.TitleToSend t, int? points) =>
        points is not { } p || !MessagesApi.MayWrite(s, me.Id, to) || Known(s, me.Id, to, t) ? null : s.Guesses.Make(me.Id, to, t.Sent, t.Title, t.Poster, p);

    /// <summary>What this person, who is the one asking, gave the title. 0 when they haven't rated it.</summary>
    private static int Mine(ServerContext s, Account me, Guess g)
    {
        var here = SocialApi.Here(g.Sent.Id, g.Sent.Kind, g.Title, g.Sent.Year)?.Id;
        if (g.Sent.Kind == "movie" && Cur.Host.Tickets.All.FirstOrDefault(t => t.ItemId == here || g.Is(t.ItemId, "movie", t.Title, t.Year)) is { Score: > 0 } seen)
        {
            return seen.Score;
        }
        return s.Social.Reviews.Where(r => r.AccountId == me.Id && r.Season == null && r.Score > 0 && (r.Kind == g.Sent.Kind && r.ItemId == here || Same(r, g.Sent, g.Title)))
            .OrderByDescending(r => r.Added).FirstOrDefault()?.Score ?? 0;
    }

    /// <summary>The guesses friends made for this person about a title. Those who aren't friends any more don't get to know.</summary>
    private static List<Guess> About(ServerContext s, Account me, string itemId, string kind, string title, int? year) =>
        s.Guesses.All.Where(g => g.To == me.Id && g.Sent.Kind == kind && !g.Passed && s.Accounts.Get(g.From) != null && MessagesApi.MayWrite(s, g.From, me.Id)
            && (g.Is(itemId, kind, title, year) || SocialApi.Here(g.Sent.Id, kind, g.Title, g.Sent.Year)?.Id == itemId)).ToList();

    /// <summary>Someone rated a whole movie or show: what was guessed about it is shown to both.</summary>
    internal static void Rated(ServerContext s, Account me, string itemId, string kind, string title, int? year, int points)
    {
        if (points > 0)
        {
            Settle(s, me, About(s, me, itemId, kind, title, year), points);
        }
    }

    private static void Settle(ServerContext s, Account me, List<Guess> guesses, int points)
    {
        var told = new List<Guess>();
        foreach (var guess in guesses)
        {
            if (s.Guesses.Settle(guess.Id, points) is not var (g, news))
            {
                continue;
            }
            MessagesApi.TellBoth(s, g.From, g.To);
            if (news)
            {
                told.Add(g);
                SocialApi.Tell(s, g.From, "guess", g.Id, me.Id, new PushMessage($"{me.Name} rated {g.Title}", Words(g), "/messages/" + me.Id, "guess:" + g.Id));
            }
            s.Live.Send(g.From, "guessed", _ => new { });
        }
        if (told.Count > 0)
        {
            var who = told.Select(g => new { name = s.Accounts.Get(g.From)!.Name, points = g.Points, rating = g.Rating }).ToList();
            s.Live.Send(me.Id, "guess", _ => new { who });
        }
    }

    /// <summary>"4½ stars. You guessed 4, half a star off."</summary>
    internal static string Words(Guess g) => $"{Stars(g.Rating)}. You guessed {Number(g.Points)}, {(g.Off == 0 ? "spot on" : g.Off == 1 ? "half a star off" : Stars(g.Off) + " off")}.";

    private static string Number(int points) => points == 1 ? "½" : points % 2 == 0 ? $"{points / 2}" : $"{points / 2}½";
    private static string Stars(int points) => points == 1 ? "Half a star" : points == 2 ? "1 star" : $"{Number(points)} stars";

    /// <summary>Under the title in the chat. The friend's side never has the number before they rated it.</summary>
    internal static object? Dto(ServerContext s, Account me, string? id)
    {
        if (s.Guesses.Get(id) is not { } g || g.From != me.Id && g.To != me.Id)
        {
            return null;
        }
        var mine = g.From == me.Id;
        // For the friend: whether they can show the rating they gave it before, or give one from here.
        var had = !mine && g.Open && Mine(s, me, g) > 0;
        var rate = mine || had || !g.Open ? null : SocialApi.Here(g.Sent.Id, g.Sent.Kind, g.Title, g.Sent.Year);
        return new { g.Id, state = g.Passed ? "passed" : g.Open ? "open" : "done", points = mine || g.Rating > 0 ? g.Points : 0, rating = g.Rating, had, rate = rate == null ? null : Cur.Map.Item(rate) };
    }

    /// <summary>On someone's page. Too few say nothing; their own page tells them how many are still to come.</summary>
    internal static object? OnPage(ServerContext s, string owner, bool me)
    {
        var r = s.Guesses.Of(owner);
        return r.Count >= Guesses.Least || me && r.Count > 0 ? new { r.Count, r.Hits, r.Spot, need = Math.Max(0, Guesses.Least - r.Count), percent = (int)Math.Round(100.0 * r.Hits / r.Count) } : null;
    }
}
