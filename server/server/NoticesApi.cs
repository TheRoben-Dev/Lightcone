namespace Lightcone.Web;

public sealed record SeenBody(DateTime Until);

/// <summary>Everyone's notifications: what waits for an answer is counted, what happened is listed.</summary>
public static class NoticesApi
{
    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;

    public static void Map(WebApplication app, ServerContext s)
    {
        app.MapGet("/api/notices", (HttpContext ctx) =>
        {
            var me = Me(ctx);
            var items = s.Notices.Of(me.Id).Select(n => (Notice: n, Dto: Dto(s, me, n))).Where(x => x.Dto != null).ToList();
            return Results.Ok(new
            {
                items = items.Select(x => x.Dto),
                unseen = items.Count(x => !x.Notice.Seen),
                follows = s.Social.Requests(me.Id).Count(id => s.Accounts.Get(id) != null),
                titles = s.Discover.Open(me),
                wishes = s.Discover.Wishes(me),
                polls = PollsApi.Waiting(s, me),
            });
        });

        app.MapPost("/api/notices/seen", (HttpContext ctx, SeenBody b) =>
        {
            s.Notices.See(Me(ctx).Id, b.Until.ToUniversalTime());
            return Results.Ok();
        });
    }

    /// <summary>Null when there is nothing left to tell: the clip is gone, the like was taken back, the person left.</summary>
    private static object? Dto(ServerContext s, Account me, Notice n)
    {
        var people = n.People.Select(s.Accounts.Get).OfType<Account>().ToList();
        string? kind = n.About.StartsWith("clip:", StringComparison.Ordinal) ? "clip" : n.About.StartsWith("review:", StringComparison.Ordinal) ? "review" : null, award = null, asks = null;
        string? title = n.Title, picture = n.Poster, url = null, text = null;
        switch (n.Kind)
        {
            case "like" or "comment":
                List<string> likes;
                List<ClipComment> comments;
                var id = n.About[(n.About.IndexOf(':') + 1)..];
                if (n.About.StartsWith("clip:", StringComparison.Ordinal))
                {
                    if (!s.Clips.Enabled || s.Clips.Get(id) is not { Deleted: null } c || c.AccountId != me.Id)
                    {
                        return null;
                    }
                    (likes, comments, title, picture, url) = (c.Likes, c.Comments, c.Title ?? c.Game, $"/api/clips/{id}/thumb", c.Url);
                    kind = c.IsShot ? "screenshot" : "clip";
                }
                else
                {
                    if (s.Social.Review(id) is not { } r || r.AccountId != me.Id)
                    {
                        return null;
                    }
                    (likes, comments, title, picture, url) = (r.Likes, r.Comments, r.Title, SocialApi.Poster(s, r.PosterUrl), "/social/review/" + id);
                }
                people = people.Where(a => n.Kind == "like" ? likes.Contains(a.Id) : comments.Any(x => x.AccountId == a.Id)).ToList();
                text = n.Kind == "comment" && people.Count > 0 ? comments.Last(x => x.AccountId == people[0].Id).Text : null;
                break;
            case "follow":
                people = people.Where(a => s.Social.Follows(a.Id, me.Id) == true).ToList();
                break;
            case "accepted":
                people = people.Where(a => s.Social.Follows(me.Id, a.Id) == true).ToList();
                break;
            case "joined" when me.IsAdmin:
                url = "/settings/people";
                break;
            case "upload" when me.MayUpload:
                url = "/add";
                break;
            case "poll" when me.IsAdmin:
                url = "/notifications";
                break;
            case "reply" or "mention" or "award" or "tagged":
                if (Talk.Find(s, me.Id, n.About) is not { } spot)
                {
                    return null;
                }
                (title, picture, url) = (spot.Title, spot.Picture, spot.Url);
                kind = spot.Comment != null ? "comment" : spot.Kind;
                if (n.Kind is "reply" or "mention")
                {
                    text = spot.Covered ? null : spot.Comment?.Text;
                }
                else if (n.Kind == "award")
                {
                    var given = s.Awards.Of(n.About);
                    people = people.Where(a => given.Any(g => g.From == a.Id)).ToList();
                    award = people.Count == 0 ? null : given.Last(g => g.From == people[0].Id).Kind;
                    text = spot.Comment?.Text;
                }
                else
                {
                    if (s.Clips.Get(n.About[5..])?.With.FirstOrDefault(t => t.AccountId == me.Id) is not { State: not "off" } tag)
                    {
                        return null;
                    }
                    asks = tag.State == "asked" ? n.About[5..] : null;
                }
                break;
            case "helper" or "listed" or "listfollow":
                if (s.Lists.Get(n.About[5..]) is not { } list || (n.Kind == "helper" ? !list.Helpers.Contains(me.Id) : n.Kind == "listfollow" ? list.By != me.Id : !list.MayAdd(me.Id) && !list.Followers.Contains(me.Id)) || !list.MayAdd(me.Id) && !s.Social.MaySee(me.Id, list.By))
                {
                    return null;
                }
                text = n.Kind == "listed" ? n.Title : null;
                title = list.Name;
                picture = SocialApi.Poster(s, n.Poster ?? list.Titles.LastOrDefault()?.Poster);
                url = "/social/list/" + list.Id;
                break;
            case "sent" when n.Sent is { } t && title != null:
                var here = SocialApi.Here(t.Id, t.Kind, title, t.Year);
                if (here == null && me.Role == Role.Kids)
                {
                    return null;   // not a title for them
                }
                text = n.Note;
                picture = SocialApi.Poster(s, n.Poster);
                url = "/item/" + Uri.EscapeDataString(here?.Id ?? t.Id);
                break;
            case "ready" or "declined":
                url = "/item/" + Uri.EscapeDataString(n.About);
                break;
            default:
                return null;
        }
        if (n.People.Count > 0 && people.Count == 0)
        {
            return null;
        }
        return new
        {
            n.Id, n.Kind, n.At, n.Seen, about = kind, award, asks,
            title, picture, text, url = url ?? "/u/" + people[0].Username,
            people = people.Take(2).Select(a => SocialApi.By(s, a.Id)), others = Math.Max(0, people.Count - 2),
        };
    }
}
