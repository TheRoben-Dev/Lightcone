using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <param name="Collection">A collection of your own to make it from. The list takes its place.</param>
public sealed record ListBody(string? Name, string? About, List<string>? Helpers = null, string? Collection = null);
public sealed record ListTitleBody(string ItemId, bool On);

/// <summary>Lists of movies and shows that friends can follow or add to.</summary>
public static class ListsApi
{
    private const string Gone = "That list isn't here any more.";

    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    private static bool MaySee(ServerContext s, string me, SharedList l) => l.MayAdd(me) || s.Social.MaySee(me, l.By);

    private static object Dto(ServerContext s, HttpContext ctx, SharedList l, bool whole = false)
    {
        var me = Me(ctx).Id;
        return new
        {
            l.Id, l.Name, l.About, by = SocialApi.By(s, l.By), mine = l.By == me, mayAdd = l.MayAdd(me), l.Changed,
            count = l.Titles.Count, followers = l.Followers.Count, follows = l.Followers.Contains(me),
            helpers = l.Helpers.Where(x => s.Accounts.Get(x) != null).Select(x => SocialApi.By(s, x)),
            covers = l.Titles.AsEnumerable().Reverse().Select(t => SocialApi.Poster(s, t.Poster)).OfType<string>().Take(4),
            titles = !whole ? null : l.Titles.Select(t =>
            {
                var here = SocialApi.Here(t.ItemId, t.Kind, t.Title, t.Year);
                return new
                {
                    t.ItemId, t.Kind, t.Title, t.Year, poster = SocialApi.Poster(s, t.Poster), by = SocialApi.By(s, t.By), t.At,
                    item = here == null ? null : Cur.Map.Item(here), page = here?.Id ?? (Discover.IsDatabaseId(t.ItemId) ? t.ItemId : null),
                    mayRemove = l.By == me || t.By == me,
                };
            }),
        };
    }

    public static void Map(WebApplication app, ServerContext s)
    {
        LibraryApi.Shared = id => s.Lists.Get(id) is { } l && MaySee(s, Cur.Account.Id, l)
            ? l.Titles.Select(t => SocialApi.Here(t.ItemId, t.Kind, t.Title, t.Year)).OfType<MediaItem>().ToList() : [];

        IResult On(HttpContext ctx, string id, Func<SharedList, IResult> f)
        {
            try
            {
                return s.Lists.Get(id) is { } l && MaySee(s, Me(ctx).Id, l) ? f(l) : Error(Gone, 404);
            }
            catch (ClipException e)
            {
                return Error(e.Message, e.Status);
            }
        }
        // Helpers are people you know: they follow you or you follow them, and they can see your page.
        List<string> Helpers(string me, List<string>? ids, List<string> had) => (ids ?? had).Distinct()
            .Where(x => x != me && s.Accounts.Get(x) != null && (had.Contains(x) || Friends(s, me, x)) && s.Social.MaySee(x, me)).Take(50).ToList();
        void Asked(Account me, SharedList l, IEnumerable<string> people)
        {
            foreach (var x in people)
            {
                SocialApi.Tell(s, x, "helper", "list:" + l.Id, me.Id, new PushMessage("A list to add to", $"{me.Name} asked you to add to {l.Name}.", "/social/list/" + l.Id, "list:" + l.Id));
            }
        }

        // ?who=<account>: the lists on their page. Without it: yours, those you help with or follow, and new ones from people you follow.
        app.MapGet("/api/social/lists", (HttpContext ctx, string? who) =>
        {
            var me = Me(ctx).Id;
            var following = s.Social.Following(me).ToHashSet();
            var all = s.Lists.All.Where(l => MaySee(s, me, l)).OrderByDescending(l => l.Changed).ToList();
            return Results.Ok(all.Where(l => who != null ? l.By == who && s.Social.MaySee(me, who) : l.MayAdd(me) || l.Followers.Contains(me) || following.Contains(l.By) && l.Titles.Count > 0).Select(l => Dto(s, ctx, l)));
        });

        app.MapGet("/api/social/lists/{id}", (HttpContext ctx, string id) => On(ctx, id, l => Results.Ok(Dto(s, ctx, l, true))));

        app.MapPost("/api/social/lists", (HttpContext ctx, ListBody b) =>
        {
            var me = Me(ctx);
            var lists = Cur.Host.Library.Lists;
            var from = b.Collection == null ? null : lists.Collections.FirstOrDefault(c => c.Id == b.Collection);
            if (b.Collection != null && from == null)
            {
                return Error("That collection isn't here any more.", 404);
            }
            if (Clips.Clean((b.Name ?? from?.Name)?.ReplaceLineEndings(" "), 80) is not { } name)
            {
                return Error("Give the list a name.");
            }
            var now = DateTime.UtcNow;
            var titles = (from?.Items ?? []).Select(Cur.Host.Library.Find).OfType<MediaItem>().Where(i => i.Kind is MediaKind.Movie or MediaKind.Show)
                .Select(i => Title(i, me.Id, now)).Take(SharedLists.MaxTitles).ToList();
            try
            {
                var l = s.Lists.Add(new SharedList { Id = Social.NewId(), By = me.Id, Name = name, About = Clips.Clean(b.About, 300), Helpers = Helpers(me.Id, b.Helpers, []), Titles = titles });
                // Only when everything in it came along.
                if (from != null && titles.Count == from.Items.Count)
                {
                    lists.DeleteCollection(from.Id);
                }
                Asked(me, l, l.Helpers);
                return Results.Ok(Dto(s, ctx, l, true));
            }
            catch (ClipException e)
            {
                return Error(e.Message, e.Status);
            }
        });

        app.MapPut("/api/social/lists/{id}", (HttpContext ctx, string id, ListBody b) => On(ctx, id, l =>
        {
            var me = Me(ctx);
            if (l.By != me.Id)
            {
                return Error("Only the person who made a list can change it.", 403);
            }
            var now = s.Lists.Update(id, x => x with
            {
                Name = Clips.Clean(b.Name?.ReplaceLineEndings(" "), 80) ?? x.Name, About = b.About == null ? x.About : Clips.Clean(b.About, 300), Helpers = Helpers(me.Id, b.Helpers, x.Helpers),
            });
            if (now == null)
            {
                return Error(Gone, 404);
            }
            Asked(me, now, now.Helpers.Except(l.Helpers));
            return Results.Ok(Dto(s, ctx, now, true));
        }));

        // ?keep=true: it becomes a collection of your own again.
        app.MapDelete("/api/social/lists/{id}", (HttpContext ctx, string id, bool? keep) => On(ctx, id, l =>
        {
            if (l.By != Me(ctx).Id && !Me(ctx).IsAdmin)
            {
                return Error("Only the person who made a list, or an admin, can delete it.", 403);
            }
            if (keep == true && l.By == Me(ctx).Id)
            {
                Cur.Host.Library.Lists.CreateCollection(l.Name, l.Titles.Select(t => SocialApi.Here(t.ItemId, t.Kind, t.Title, t.Year)?.Id).OfType<string>());
            }
            s.Lists.Remove(id);
            return Results.Ok();
        }));

        app.MapPost("/api/social/lists/{id}/follow", (HttpContext ctx, string id, FollowBody b) => On(ctx, id, l =>
        {
            var me = Me(ctx).Id;
            if (l.MayAdd(me) && b.On)
            {
                return Results.Ok(Dto(s, ctx, l, true));
            }
            var now = s.Lists.Update(id, x => x.Followers.Contains(me) == b.On ? x : x with { Followers = b.On ? [.. x.Followers, me] : x.Followers.Where(f => f != me).ToList() });
            if (b.On)
            {
                SocialApi.Tell(s, l.By, "listfollow", "list:" + id, me, null, once: true);
            }
            return now == null ? Error(Gone, 404) : Results.Ok(Dto(s, ctx, now, true));
        }));

        // Stops helping with a list.
        app.MapPost("/api/social/lists/{id}/leave", (HttpContext ctx, string id) => On(ctx, id, l =>
        {
            s.Lists.Update(id, x => x with { Helpers = x.Helpers.Where(h => h != Me(ctx).Id).ToList() });
            return Results.Ok();
        }));

        app.MapPost("/api/social/lists/{id}/titles", async (HttpContext ctx, string id, ListTitleBody b) =>
        {
            var me = Me(ctx);
            ListTitle? title = null;
            if (b.On)
            {
                title = Cur.Host.Library.Find(b.ItemId) is { Kind: MediaKind.Movie or MediaKind.Show } i ? Title(i, me.Id, DateTime.UtcNow)
                    : await s.Discover.NameAsync(b.ItemId, ctx.RequestAborted) is { } w ? new ListTitle(b.ItemId, w.Kind, w.Title, w.Year, w.Poster, me.Id, DateTime.UtcNow) : null;
                if (title == null)
                {
                    return Error("Only movies and shows can be in a list.");
                }
            }
            return On(ctx, id, l =>
            {
                if (!l.MayAdd(me.Id) || !b.On && l.By != me.Id && l.Titles.Any(t => t.ItemId == b.ItemId && t.By != me.Id))
                {
                    return Error(b.On ? "You can’t add to this list." : "Only the person who added a title, or made the list, can remove it.", 403);
                }
                var news = title != null && !l.Titles.Any(t => t.ItemId == title.ItemId || Same(t, title));
                var now = s.Lists.Update(id, x =>
                    title == null ? x with { Titles = x.Titles.Where(t => t.ItemId != b.ItemId).ToList() }
                    : x.Titles.Any(t => t.ItemId == title.ItemId || Same(t, title)) ? x
                    : x.Titles.Count >= SharedLists.MaxTitles ? throw new ClipException("This list has all the titles it can hold.")
                    : x with { Titles = [.. x.Titles, title], Changed = DateTime.UtcNow });
                if (now == null)
                {
                    return Error(Gone, 404);
                }
                if (news)
                {
                    // Quiet: it waits under Notifications, one line per list.
                    foreach (var x in now.Followers.Concat(now.Helpers).Append(now.By).Distinct().Where(x => x != me.Id && s.Accounts.Get(x) != null && MaySee(s, x, now)))
                    {
                        s.Notices.Add(x, "listed", "list:" + id, me.Id, title!.Title, title.Poster);
                    }
                }
                return Results.Ok(Dto(s, ctx, now, true));
            });
        });
    }

    private static ListTitle Title(MediaItem i, string by, DateTime at) => new(i.Id, i.Kind == MediaKind.Show ? "show" : "movie", i.Title, i.Year, i.PosterUrl, by, at);
    private static bool Same(ListTitle a, ListTitle b) => a.Kind == b.Kind && a.Year == b.Year && string.Equals(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);

    /// <summary>One of them follows the other.</summary>
    internal static bool Friends(ServerContext s, string a, string b) => s.Social.Follows(a, b) == true || s.Social.Follows(b, a) == true;
}
