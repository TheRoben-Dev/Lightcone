using System.Text.RegularExpressions;
using Lightcone.Host.Library;

namespace Lightcone.Web;

public sealed record AwardBody(string About, string Kind);
public sealed record EpisodeSayBody(string Id, string? Text, string? To = null);

/// <summary>What clips, reviews and episodes have in common: comments with replies and @mentions, and awards on all of them.</summary>
public static partial class Talk
{
    private const int MostMentions = 10;

    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    [GeneratedRegex(@"(?<![\w@.])@([a-z0-9][a-z0-9._-]*)", RegexOptions.IgnoreCase)]
    private static partial Regex Mention();

    /// <summary>The people named with @ in a text. A full stop that ends the sentence isn't part of the name.</summary>
    internal static List<(string Word, Account Who)> Mentions(AccountStore accounts, string text) =>
        Mention().Matches(text).Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(w => accounts.ByName(w) is { } a ? (w, a) : (w.TrimEnd('.', '-', '_'), accounts.ByName(w.TrimEnd('.', '-', '_'))))
            .Where(x => x.Item2 != null).Select(x => (x.Item1, x.Item2!)).Take(MostMentions).ToList();

    /// <summary>Something that can get comments and awards, as one person sees it.</summary>
    /// <param name="Owner">Whose it is; empty for an episode.</param>
    /// <param name="Comment">The comment, when it is about one.</param>
    /// <param name="Covered">They haven't seen it yet, and the words may give it away.</param>
    internal sealed record Spot(string About, string Owner, string Title, string? Picture, string Url, bool Covered, List<ClipComment> Comments, ClipComment? Comment)
    {
        public string To => Comment?.AccountId ?? Owner;
        public string Kind { get; init; } = About[..About.IndexOf(':')];
    }

    /// <summary>Null when it is gone, or not for them.</summary>
    internal static Spot? Find(ServerContext s, string me, string about)
    {
        var p = about.Split(':');
        if (p.Length is not (2 or 3))
        {
            return null;
        }
        Spot? spot = null;
        switch (p[0])
        {
            case "clip" when s.Clips.Enabled && s.Clips.Get(p[1]) is { Deleted: null } c && (c.AccountId == me || !c.Private && s.Social.MaySee(me, c.AccountId)):
                spot = new Spot(about, c.AccountId, c.Title ?? c.Game ?? "", $"/api/clips/{c.Id}/thumb", c.Url, false, c.Comments, null) { Kind = c.IsShot ? "screenshot" : "clip" };
                break;
            case "review" when s.Social.Review(p[1]) is { } r && (r.AccountId == me || r.Shared && s.Social.MaySee(me, r.AccountId)):
                spot = new Spot(about, r.AccountId, r.Name, SocialApi.Poster(s, r.PosterUrl), "/social/review/" + r.Id, r.AccountId != me && SocialApi.Covered(r), r.Comments, null);
                break;
            case "scene" when s.Scenes.Get(p[1]) is { } x && s.Accounts.Get(me) is { } viewer && ScenesApi.Posted(s, viewer, x):
                var covered = ScenesApi.Covered(viewer, x);
                spot = new Spot(about, x.AccountId, x.Name, covered ? SocialApi.Poster(s, x.PosterUrl) : $"/api/social/scenes/{x.Id}/thumb", "/social/scene/" + x.Id, covered, x.Comments, null);
                break;
            case "episode" when p.Length == 3 && s.Episodes.Get(p[1]) is { } t:
                var here = Episode(t);
                spot = new Spot(about, "", $"{t.Show} · S{t.Season} E{t.Number}", SocialApi.Poster(s, t.Poster), "/item/" + Uri.EscapeDataString(here?.Id ?? t.ItemId), here == null || !Cur.Host.Library.IsWatched(here),
                    t.Comments.Where(c => s.Social.MaySee(me, c.AccountId)).ToList(), null);
                break;
        }
        return p.Length == 2 || spot == null ? spot : spot.Comments.FirstOrDefault(c => c.Id == p[2]) is { } said ? spot with { Comment = said } : null;
    }

    /// <summary>The episode in the library of the person looking.</summary>
    private static MediaItem? Episode(EpisodeTalk t)
    {
        var lib = Cur.Host.Library;
        return lib.Find(t.ItemId) ?? lib.All.Where(x => x.Kind == MediaKind.Show && t.IsShow(x))
            .SelectMany(x => lib.Children(x.Id)).FirstOrDefault(e => (e.Season ?? 1) == t.Season && e.Index == t.Number);
    }

    /// <param name="about">What it stands under, as in <see cref="Award.About"/>.</param>
    internal static object CommentDto(ServerContext s, HttpContext ctx, string ownerId, string about, ClipComment x) => new
    {
        x.Id,
        about = $"{about}:{x.Id}",
        x.Text,
        x.At,
        x.To,
        by = SocialApi.By(s, x.AccountId, x.AccountName),
        mine = x.AccountId == Me(ctx).Id,
        canDelete = ClipsApi.MayUncomment(ctx, ownerId, x),
        mentions = Mentions(s.Accounts, x.Text).Select(m => new { word = m.Word, name = m.Who.Name, username = m.Who.Username }),
        awards = AwardsDto(s, $"{about}:{x.Id}", Me(ctx).Id),
    };

    /// <summary>Each kind once, with how many and who gave them. The most given first.</summary>
    internal static List<object> AwardsDto(ServerContext s, string about, string me) =>
        s.Awards.Of(about).GroupBy(a => a.Kind).OrderByDescending(g => g.Count()).ThenBy(g => g.Min(a => a.At))
            .Select(g => (object)new { kind = g.Key, count = g.Count(), mine = g.Any(a => a.From == me), by = g.OrderByDescending(a => a.At).Select(a => s.Accounts.Get(a.From)?.Name).OfType<string>().Take(5) }).ToList();

    /// <summary>
    /// Tells people about a new comment, each of them once: whoever is answered, then whoever is named, then whose
    /// clip or review it is. Nobody hears about something they can't see.
    /// </summary>
    internal static void Said(ServerContext s, Account me, string about, string owner, string url, List<ClipComment> comments, ClipComment now, bool spoiler)
    {
        var told = new HashSet<string> { me.Id };
        var body = spoiler ? "Open Lightcone to read it." : now.Text.Length > 140 ? now.Text[..139] + "…" : now.Text;
        bool Sees(string id) => owner.Length == 0 ? s.Social.MaySee(id, me.Id) : id == owner || s.Clips.Get(about[(about.IndexOf(':') + 1)..]) is not { Private: true } && s.Social.MaySee(id, owner);
        if (now.To != null && comments.FirstOrDefault(c => c.Id == now.To) is { } parent && s.Accounts.Get(parent.AccountId) != null && Sees(parent.AccountId) && told.Add(parent.AccountId))
        {
            SocialApi.Tell(s, parent.AccountId, "reply", $"{about}:{now.Id}", me.Id, new PushMessage($"{me.Name} answered you", body, url, "comment:" + about));
        }
        foreach (var (_, who) in Mentions(s.Accounts, now.Text))
        {
            if (Sees(who.Id) && told.Add(who.Id))
            {
                SocialApi.Tell(s, who.Id, "mention", $"{about}:{now.Id}", me.Id, new PushMessage($"{me.Name} mentioned you", body, url, "comment:" + about));
            }
        }
        if (owner.Length > 0 && told.Add(owner))
        {
            SocialApi.Tell(s, owner, "comment", about, me.Id, new PushMessage($"{me.Name} commented", now.Text.Length > 140 ? now.Text[..139] + "…" : now.Text, url, "comment:" + about));
        }
    }

    public static void Map(WebApplication app, ServerContext s)
    {
        object Mine(HttpContext ctx) => new { left = s.Awards.Left(Me(ctx).Id), each = Awards.PerWeek, next = s.Awards.Next };

        app.MapGet("/api/awards", (HttpContext ctx) => Results.Ok(Mine(ctx)));

        // The ones you were given, for your Scrapbook. Only your own.
        app.MapGet("/api/awards/got", (HttpContext ctx) =>
        {
            var me = Me(ctx).Id;
            return Results.Ok(s.Awards.All.Where(a => a.To == me).OrderByDescending(a => a.At).Select(a => new { a.Id, a.Kind, a.At, by = s.Accounts.Get(a.From)?.Name }));
        });

        app.MapPost("/api/awards", (HttpContext ctx, AwardBody b) =>
        {
            var me = Me(ctx);
            if (Find(s, me.Id, b.About) is not { } spot || spot.Kind == "episode" && spot.Comment == null || s.Accounts.Get(spot.To) == null)
            {
                return Error("That isn't here any more.", 404);
            }
            try
            {
                s.Awards.Give(b.Kind, me.Id, spot.To, b.About);
            }
            catch (ClipException e)
            {
                return Error(e.Message, e.Status);
            }
            SocialApi.Tell(s, spot.To, "award", b.About, me.Id, new PushMessage($"{me.Name} gave you an award", spot.Title, spot.Url, "award:" + b.About));
            // Their open windows look at their notifications and show it.
            s.Live.Send(spot.To, "award", _ => new { });
            return Results.Ok(new { given = Mine(ctx), awards = AwardsDto(s, b.About, me.Id) });
        });

        MapEpisodes(app, s);
    }

    // ------------------------------------------------------------------ episodes

    private static void MapEpisodes(WebApplication app, ServerContext s)
    {
        static (MediaItem Show, MediaItem Episode)? Both(string id) =>
            Cur.Host.Library.Find(id) is { Kind: MediaKind.Episode, ParentId: { } p } e && Cur.Host.Library.Find(p) is { } show ? (show, e) : null;

        // Comments of people on a private page show to their followers only.
        List<ClipComment> Seen(HttpContext ctx, EpisodeTalk? t) => t?.Comments.Where(c => s.Social.MaySee(Me(ctx).Id, c.AccountId)).ToList() ?? [];

        IResult Answer(HttpContext ctx, MediaItem episode, EpisodeTalk? t, bool open)
        {
            var list = Seen(ctx, t);
            var about = "episode:" + t?.Id;
            return Results.Ok(new
            {
                episode = episode.Id, t?.Id, comments = list.Count,
                // Not watched yet: nothing that could give it away leaves the server, only how much there is.
                open,
                lately = open ? list.Select(x => CommentDto(s, ctx, "", about, x)).ToList() : [],
            });
        }

        app.MapGet("/api/social/episode", (HttpContext ctx, string id, bool? anyway) =>
            Both(id) is not { } x ? Error("That episode isn't here any more.", 404)
            : Answer(ctx, x.Episode, s.Episodes.Of(x.Show, x.Episode), anyway == true || Cur.Host.Library.IsWatched(x.Episode)));

        // How much there is to read, per episode, for a show's page.
        app.MapGet("/api/social/episodes", (HttpContext ctx, string show) =>
        {
            if (Cur.Host.Library.Find(show) is not { Kind: MediaKind.Show } x)
            {
                return Results.Ok(new Dictionary<string, int>());
            }
            var talks = s.Episodes.All.Where(t => t.IsShow(x)).ToList();
            return Results.Ok(talks.Count == 0 ? [] : Cur.Host.Library.Children(x.Id)
                .Select(e => (e.Id, Count: Seen(ctx, talks.FirstOrDefault(t => t.Season == (e.Season ?? 1) && t.Number == (e.Index ?? 0))).Count)).Where(e => e.Count > 0).ToDictionary(e => e.Id, e => e.Count));
        });

        app.MapPost("/api/social/episode", (HttpContext ctx, EpisodeSayBody b) =>
        {
            if (Both(b.Id) is not { } x)
            {
                return Error("That episode isn't here any more.", 404);
            }
            try
            {
                var t = s.Episodes.Comment(x.Show, x.Episode, Me(ctx), b.Text, b.To);
                Said(s, Me(ctx), "episode:" + t.Id, "", "/item/" + Uri.EscapeDataString(x.Episode.Id), t.Comments, t.Comments[^1], spoiler: true);
                return Answer(ctx, x.Episode, t, true);
            }
            catch (ClipException e)
            {
                return Error(e.Message, e.Status);
            }
        });

        app.MapDelete("/api/social/episode/{cid}", (HttpContext ctx, string cid, string id) =>
        {
            if (Both(id) is not { } x || s.Episodes.Of(x.Show, x.Episode) is not { } t)
            {
                return Error("That episode isn't here any more.", 404);
            }
            if (t.Comments.FirstOrDefault(c => c.Id == cid) is { } had)
            {
                if (!ClipsApi.MayUncomment(ctx, "", had))
                {
                    return Error("You can only delete your own comments.", 403);
                }
                s.Episodes.Uncomment(t.Id, cid);
            }
            return Answer(ctx, x.Episode, s.Episodes.Get(t.Id), true);
        });
    }
}
