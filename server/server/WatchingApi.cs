using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <summary>Only what is sent changes.</summary>
/// <param name="Hide">A title friends shouldn't see being watched. An episode stands for its show.</param>
/// <param name="Show">The other way.</param>
public sealed record WatchingBody(bool? On, string? Hide, string? Show);
public sealed record LetInBody(bool Yes, double? Position);

/// <summary>
/// Watching now: what friends have on at this moment, for people who turned that on, and asking to join them,
/// which makes it a watch party. Friends are people who follow each other, as with messages.
/// </summary>
public static class WatchingApi
{
    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    /// <summary>What hiding goes by.</summary>
    internal static string About(MediaItem i) => i.Kind == MediaKind.Episode && i.ParentId != null ? i.ParentId : i.Id;

    /// <summary>A player's report, on its way to the friends who may see it.</summary>
    internal static void Heard(ServerContext s, string accountId, string device, MediaItem item, double position, double duration, string state, bool cast = false)
    {
        // Remembered whether they share it or not, so turning it on in the middle of a film works. Shown() decides who is told.
        if (s.Watching.Report(accountId, device, item.Id, About(item), position, duration, state, cast) && s.Social.Of(accountId).Watching)
        {
            TellFriends(s, accountId);
        }
    }

    /// <summary>The people who follow them and whom they follow.</summary>
    internal static IEnumerable<string> Friends(ServerContext s, string accountId) => s.Social.Following(accountId).Where(x => s.Social.Follows(x, accountId) == true && s.Accounts.Get(x) != null);

    private static void TellFriends(ServerContext s, string accountId)
    {
        foreach (var f in Friends(s, accountId))
        {
            s.Live.Send(f, "watching", _ => new { });
        }
    }

    /// <summary>What someone has on, as far as friends may know.</summary>
    private static WatchingNow? Shown(ServerContext s, string accountId) =>
        s.Social.Of(accountId) is { Watching: true } p && s.Watching.Of(accountId) is { } w && p.Unseen.All(x => x.ItemId != w.About) ? w : null;

    /// <summary>It in the library of the person looking. Null when they can't play it, as with an age limit.</summary>
    private static MediaItem? Here(WatchingNow w) => Cur.Host.Library.Find(w.ItemId) is { Playable: true, Kind: MediaKind.Movie or MediaKind.Episode } i ? i : null;

    public static void Map(WebApplication app, ServerContext s)
    {
        app.MapGet("/api/watching", (HttpContext ctx) =>
        {
            var me = Me(ctx).Id;
            var now = s.Watching.Now;
            var seen = Friends(s, me).Select(x => (Id: x, What: Shown(s, x))).Where(x => x.What != null)
                .Select(x => (x.Id, What: x.What!, Item: Here(x.What!), Party: x.What!.Cast ? null : PartiesApi.In(s, x.Id))).Where(x => x.Item != null);
            return Results.Ok(new
            {
                on = s.Social.Of(me).Watching,
                // Friends in the same party are one card. Others in it who don't share this aren't mentioned.
                now = seen.GroupBy(x => x.Party ?? x.Id).Select(g => (All: g.ToList(), First: g.First())).OrderBy(x => x.First.What.Paused).ThenByDescending(x => x.First.What.Since).Select(x =>
                {
                    var (id, w, item, party) = x.First;
                    return new
                    {
                        who = x.All.Select(f => SocialApi.By(s, f.Id)),
                        item = Cur.Map.Item(item!),
                        position = w.Place(now), w.Duration, w.Paused, w.Cast,
                        together = party != null,
                        // One you were asked to, or are in: straight back in.
                        party = party != null && s.Parties.Read(party, me, _ => true) ? party : null,
                        ask = x.All.Select(f => s.Watching.Between(me, f.Id)).FirstOrDefault(a => a != null) is { } a ? a.No == null ? "asked" : "no" : null,
                    };
                }),
            });
        });

        app.MapGet("/api/watching/mine", (HttpContext ctx) => Results.Ok(Mine(s, Me(ctx).Id)));

        app.MapPut("/api/watching/mine", (HttpContext ctx, WatchingBody b) =>
        {
            var me = Me(ctx).Id;
            Favorite? hide = null;
            if (b.Hide != null)
            {
                if (Cur.Host.Library.Find(b.Hide) is not { Kind: MediaKind.Movie or MediaKind.Show or MediaKind.Episode } i || Cur.Host.Library.Find(About(i)) is not { } about)
                {
                    return Error("Only movies and shows can be hidden.", 404);
                }
                hide = new(about.Id, about.Title, about.Year, about.PosterUrl);
            }
            var show = b.Show == null ? null : Cur.Host.Library.Find(b.Show) is { } j ? About(j) : b.Show;
            s.Social.Change(me, p => p with
            {
                Watching = b.On ?? p.Watching,
                Unseen = [.. hide == null ? [] : new[] { hide }, .. p.Unseen.Where(x => x.ItemId != hide?.ItemId && x.ItemId != show)],
            });
            TellFriends(s, me);
            return Results.Ok(Mine(s, me));
        });

        // Sent by a player's page that is closing.
        app.MapPost("/api/watching/closed", (HttpContext ctx) =>
        {
            var me = Me(ctx).Id;
            if (s.Watching.Close(me, ((PairedDevice)ctx.Items["device"]!).Id) && s.Social.Of(me).Watching)
            {
                TellFriends(s, me);
            }
            return Results.Ok();
        });

        app.MapPost("/api/watching/{id}/ask", (HttpContext ctx, string id) =>
        {
            var me = Me(ctx);
            if (s.Accounts.Get(id) is not { } friend || !MessagesApi.MayWrite(s, me.Id, id) || Shown(s, id) is not { } w || Here(w) == null)
            {
                return Error("They’ve stopped watching.", 404);
            }
            if (w.Cast)
            {
                return Error($"{friend.Name} is watching on a TV, and a watch party can’t be there.", 409);
            }
            var (ask, news) = s.Watching.Ask(me.Id, id);
            if (ask.No != null)
            {
                return Error($"{friend.Name} can’t have company right now.", 409);
            }
            if (news)
            {
                s.Live.Send(id, "company", _ => new { });
            }
            return Results.Ok(new { ask = "asked" });
        });

        app.MapDelete("/api/watching/{id}/ask", (HttpContext ctx, string id) =>
        {
            if (s.Watching.Withdraw(Me(ctx).Id, id) != null)
            {
                s.Live.Send(id, "company", _ => new { });
            }
            return Results.Ok();
        });

        // Who wants to watch with you, for the card over your film.
        app.MapGet("/api/watching/asks", (HttpContext ctx) =>
            Results.Ok(s.Watching.For(Me(ctx).Id).Where(a => MessagesApi.MayWrite(s, a.From, a.To)).Select(a => new { a.Id, who = SocialApi.By(s, a.From) })));

        app.MapPost("/api/watching/asks/{id}", (HttpContext ctx, string id, LetInBody b) =>
        {
            var me = Me(ctx);
            if (!b.Yes)
            {
                if (s.Watching.Answer(id, me.Id, false) is { } no)
                {
                    s.Live.Send(no.From, "letin", _ => new { who = me.Id, name = me.Name, party = (string?)null });
                }
                return Results.Ok(new { });
            }
            if (s.Watching.For(me.Id).FirstOrDefault(a => a.Id == id) is not { } ask || s.Accounts.Get(ask.From) is not { } guest || !MessagesApi.MayWrite(s, me.Id, ask.From))
            {
                return Error("They’ve changed their mind.", 404);
            }
            if (s.Watching.Of(me.Id) is not { Cast: false } w || Here(w) is not { } item)
            {
                return Error("Play something first, and let them in then.", 409);
            }
            if (PartiesApi.LetIn(s, me, guest, item, b.Position ?? w.Place(s.Watching.Now)) is not { } party)
            {
                return PartiesApi.Full();
            }
            s.Watching.Answer(id, me.Id, true);
            // The window that asked goes there by itself.
            s.Live.Send(guest.Id, "letin", _ => new { who = me.Id, name = me.Name, party });
            TellFriends(s, me.Id);
            return Results.Ok(new { party, item = item.Id });
        });
    }

    private static object Mine(ServerContext s, string accountId)
    {
        var p = s.Social.Of(accountId);
        return new { on = p.Watching, hidden = p.Unseen.Select(x => new { id = x.ItemId, x.Title, x.Year, poster = SocialApi.Poster(s, x.Poster) }) };
    }
}
