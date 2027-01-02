using Lightcone.Host.Library;

namespace Lightcone.Web;

public sealed record SwipeBody(List<string>? People, string? Group = null);
public sealed record SwipeVoteBody(string? ItemId, bool? Yes);
public sealed record SwipePersonBody(string? Id);

/// <summary>Swiping for something to watch together (<see cref="Swipes"/>). The covers come from <see cref="GroupPicks"/>.</summary>
public static class SwipesApi
{
    private const int Deal = 24, Most = 200;
    private const string Over = "This round is over.";

    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    public static void Map(WebApplication app, ServerContext s)
    {
        s.Swipes.Changed += (id, people) =>
        {
            foreach (var p in people)
            {
                s.Live.Send(p, "swipe", me => State(s, me, id, false) ?? new { id, over = true });
            }
        };

        // Rounds you're in or asked to, for the card that leads to them.
        app.MapGet("/api/swipes", (HttpContext ctx) =>
        {
            var me = Me(ctx);
            return Results.Ok(s.Swipes.Mine(me.Id, x => (x.Id, x.Host, In: x.Here.Contains(me.Id), On: x.Party == null && x.Counted.Contains(me.Id) && x.Here.Overlaps(x.Counted)))
                .Where(x => x.On).Select(x => new { x.Id, host = SocialApi.By(s, x.Host), member = x.In }));
        });

        app.MapPost("/api/swipes", async (HttpContext ctx, SwipeBody b) =>
        {
            var me = Me(ctx);
            var people = b.People?.Distinct().ToList() ?? [];
            // From a group it is for everyone in it, with one card there.
            var group = b.Group == null ? null : s.Messages.Group(me.Id, b.Group);
            people = group == null ? people : group.Others(me.Id).ToList();
            if (people.Count == 0)
            {
                return Error("Pick someone to swipe with.");
            }
            if (people.Count >= Parties.Most)
            {
                return Error($"A watch party holds {Parties.Most} people.", 409);
            }
            if (people.Any(p => !MessagesApi.MayAsk(s, me.Id, p, group?.Id)))
            {
                return Error("You can invite people once you follow each other.", 403);
            }
            var deck = await Deck(s, me, people, new HashSet<string>(), ctx.RequestAborted);
            if (deck.Count == 0)
            {
                return Error("There is nothing left in the library to suggest.", 404);
            }
            var id = s.Swipes.Start(me.Id, people, deck);
            foreach (var to in people)
            {
                if (group == null)
                {
                    MessagesApi.Send(s, me, to, null, null, swipe: id);
                }
                s.Live.Send(to, "swipes", _ => new { });
            }
            if (group != null)
            {
                MessagesApi.Send(s, me, group.Id!, null, null, swipe: id);
            }
            return Results.Ok(State(s, me, id, true));
        });

        app.MapGet("/api/swipes/{id}", (HttpContext ctx, string id) => Now(s, ctx, id, true));

        app.MapPost("/api/swipes/{id}/join", (HttpContext ctx, string id) =>
        {
            s.Swipes.Join(id, Me(ctx).Id);
            return Now(s, ctx, id, true);
        });

        app.MapPost("/api/swipes/{id}/vote", (HttpContext ctx, string id, SwipeVoteBody b) =>
        {
            s.Swipes.Vote(id, Me(ctx).Id, b.ItemId ?? "", b.Yes);
            return Now(s, ctx, id, false);
        });

        app.MapPost("/api/swipes/{id}/go-on", (HttpContext ctx, string id, SwipeVoteBody b) =>
        {
            s.Swipes.GoOn(id, Me(ctx).Id, b.ItemId ?? "");
            return Now(s, ctx, id, false);
        });

        app.MapPost("/api/swipes/{id}/without", (HttpContext ctx, string id, SwipePersonBody b) =>
        {
            s.Swipes.Without(id, Me(ctx).Id, b.Id ?? "");
            return Now(s, ctx, id, false);
        });

        app.MapPost("/api/swipes/{id}/more", async (HttpContext ctx, string id) =>
        {
            var me = Me(ctx);
            if (s.Swipes.Read(id, me.Id, x => (People: x.Counted.Where(p => p != me.Id).ToList(), Had: x.Deck.ToHashSet())) is not { Had: not null } now)
            {
                return Error(Over, 404);
            }
            // Someone the one who asks doesn't know, as when the host brought two friends, still counts.
            var news = now.Had.Count >= Most ? [] : await Deck(s, me, now.People, now.Had, ctx.RequestAborted);
            if (news.Count == 0)
            {
                return Error("That was everything there is to suggest.", 404);
            }
            s.Swipes.More(id, me.Id, news);
            return Now(s, ctx, id, true);
        });

        app.MapPost("/api/swipes/{id}/watch", (HttpContext ctx, string id, SwipeVoteBody b) =>
        {
            var me = Me(ctx);
            var item = b.ItemId ?? "";
            var party = s.Swipes.Watch(id, me.Id, item, people => PartiesApi.StartFor(s, me, item, people)?.Party);
            return party == null ? Error("This title can't be played right now.", 409) : Results.Ok(new { party });
        });

        app.MapPost("/api/swipes/{id}/leave", (HttpContext ctx, string id) =>
        {
            s.Swipes.Leave(id, Me(ctx).Id);
            return Results.Ok();
        });
    }

    private static IResult Now(ServerContext s, HttpContext ctx, string id, bool deck) => State(s, Me(ctx), id, deck) is { } now ? Results.Ok(now) : Error(Over, 404);

    private static async Task<List<string>> Deck(ServerContext s, Account me, List<string> people, IReadOnlySet<string> had, CancellationToken ct) =>
        (await GroupPicksApi.For(s, me, people.Where(p => s.Accounts.Get(p) != null).ToList(), ct, Deal, had)).Got.Picks.Select(p => p.Title.Id).ToList();

    /// <summary>
    /// The round as this person sees it. Of the others only how far they are, never what they said to a title.
    /// The reasons for a pick are left out: they are worded for the one who asked.
    /// </summary>
    private static object? State(ServerContext s, Account me, string id, bool deck)
    {
        var got = s.Swipes.Read(id, me.Id, x => new
        {
            x.Host, x.Rev, x.Match, x.Party, Count = x.Deck.Count, Deck = deck || x.Match != null ? x.Deck.ToList() : null,
            People = x.Counted.Select(p => (Id: p, Here: x.Here.Contains(p), Done: x.Votes.GetValueOrDefault(p)?.Count ?? 0)).ToList(),
            Mine = x.Votes.GetValueOrDefault(me.Id)?.ToDictionary(v => v.Key, v => v.Value) ?? [],
        });
        if (got == null)
        {
            return null;
        }
        var h = s.Households.Get(me);
        object? Item(string title) => h.Host.Library.Find(title) is { } i ? h.Map.Item(i) : null;
        return new
        {
            id, me = me.Id, host = got.Host, got.Rev, got.Party, got.Count,
            people = got.People.Select(p => new { who = SocialApi.By(s, p.Id), here = p.Here, done = p.Done }),
            match = got.Match == null ? null : Item(got.Match),
            deck = deck ? got.Deck!.Select(Item).Where(i => i != null) : null,
            votes = got.Mine,
        };
    }
}
