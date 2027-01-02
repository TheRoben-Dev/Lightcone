using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <param name="Session">The stream it is picked in: its subtitles are read from there.</param>
/// <param name="Subtitle">The subtitle that is showing, drawn into the picture.</param>
/// <param name="Share">In the Social feed.</param>
/// <param name="To">Friends who get it as a message.</param>
public sealed record SceneBody(string ItemId, double Start, double End, string? Text, bool Spoiler, bool Share, List<string>? To, string? Session = null, int? Audio = null, int? Subtitle = null, double SubDelay = 0, double AudioDelay = 0);

/// <summary>
/// Sharing a few seconds of a film: cut by the server, then posted to Social, sent to friends, or both. One that was
/// only sent is for those people alone; admins are no exception. It plays on the site and is never offered as a file.
/// </summary>
public static class ScenesApi
{
    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);
    private static IResult Gone() => Error("That scene isn't here any more.", 404);

    // ------------------------------------------------------------------ who sees what

    /// <summary>The title in the library of the person looking: the movie, or the show.</summary>
    private static MediaItem? Title(Scene x) => SocialApi.Here(x.Kind == "show" ? x.ShowId ?? x.ItemId : x.ItemId, x.Kind, x.Title, x.Year);

    /// <summary>In the feed, for someone who may see that person's page.</summary>
    internal static bool Posted(ServerContext s, Account me, Scene x) =>
        x.Ready && x.Shared && s.Social.MaySee(me.Id, x.AccountId) && (me.Role != Role.Kids || x.AccountId == me.Id || Title(x) != null);

    /// <summary>Also when it was only sent to them. The message is what opens it: taken back, the scene is closed again.</summary>
    internal static bool MaySee(ServerContext s, Account me, Scene x) =>
        x.Ready && (x.AccountId == me.Id || Posted(s, me, x)
            || s.Messages.Between(x.AccountId, me.Id).Messages.Any(m => m.Scene == x.Id && m.From == x.AccountId) && (me.Role != Role.Kids || Title(x) != null));

    /// <summary>A spoiler, and they haven't watched it: for an episode that episode, not the show.</summary>
    internal static bool Covered(Account me, Scene x)
    {
        if (!x.Spoiler || x.AccountId == me.Id)
        {
            return false;
        }
        var lib = Cur.Host.Library;
        if (Title(x) is not { } item)
        {
            return x.Kind != "movie" || Cur.Host.Tickets.Of(x.ItemId) == null;
        }
        return x.Kind == "movie"
            ? !lib.Seen(item) && (Cur.Host.Tickets.Of(x.ItemId) ?? Cur.Host.Tickets.Of(item.Id)) == null
            : !(lib.Children(item.Id).FirstOrDefault(e => (e.Season ?? 1) == x.Season && e.Index == x.Number) is { } e && lib.IsWatched(e));
    }

    internal static object Dto(ServerContext s, HttpContext ctx, Scene x)
    {
        var me = Me(ctx);
        var about = "scene:" + x.Id;
        return new
        {
            x.Id, x.Kind, x.Title, x.Year, x.Season, x.Number, x.Episode, x.Length, x.Width, x.Height, x.Text, x.Spoiler, x.Added,
            mine = x.AccountId == me.Id,
            cover = Covered(me, x),
            page = Title(x)?.Id,
            by = SocialApi.By(s, x.AccountId),
            likes = x.Likes.Count,
            liked = x.Likes.Contains(me.Id),
            likers = x.Likes.Where(l => l != me.Id).Reverse().Select(l => s.Accounts.Get(l)?.Name).OfType<string>().Take(2).ToList(),
            comments = x.Comments.Count,
            lately = x.Comments.TakeLast(2).Select(c => Talk.CommentDto(s, ctx, x.AccountId, about, c)).ToList(),
            awards = Talk.AwardsDto(s, about, me.Id),
            pinned = x.AccountId == me.Id && s.Social.Of(me.Id).Shelf.Contains(about),
        };
    }

    /// <summary>The scene itself, without what people made of it: all a message needs.</summary>
    internal static object Brief(Account me, Scene x) => new
    {
        x.Id, x.Kind, x.Title, x.Year, x.Season, x.Number, x.Episode, x.Length, x.Width, x.Height, x.Spoiler,
        cover = Covered(me, x),
        page = Title(x)?.Id,
    };

    // ------------------------------------------------------------------ making one

    public static void Map(WebApplication app, ServerContext s)
    {
        app.MapPost("/api/social/scenes", async (HttpContext ctx, SceneBody b) =>
        {
            var me = Me(ctx);
            if (Cur.Host.Library.Find(b.ItemId) is not { Kind: MediaKind.Movie or MediaKind.Episode, PlayUrl: { } url } item)
            {
                return Error("Only movies and episodes have scenes to share.", 404);
            }
            var to = (b.To ?? []).Distinct().Where(x => x != me.Id).ToList();
            if (!b.Share && to.Count == 0)
            {
                return Error("Pick where it goes: Social, or a friend.");
            }
            if (to.Count > 20 || to.Any(x => s.Accounts.Get(x) == null || !MessagesApi.MayWrite(s, me.Id, x)))
            {
                return Error("You can send scenes to people who follow you back.");
            }
            // (A frame of slack: the handles on the page round.)
            if (!double.IsFinite(b.Start) || !double.IsFinite(b.End) || b.Start < 0 || b.End - b.Start < Scenes.MinLength - 0.05 || b.End - b.Start > Scenes.MaxLength + 0.05)
            {
                return Error("A scene is 1 to 15 seconds long.");
            }
            if (b.Text?.Trim().Length > Scenes.MaxText)
            {
                return Error($"Keep it under {Scenes.MaxText} characters.");
            }
            if (await Cur.Streams.ProbeAsync(item, ctx.RequestAborted) is not { VideoCodec.Length: > 0 } probe)
            {
                return Error("The server can't read this file right now.", 502);
            }
            if (probe.Duration > 0 && b.End > probe.Duration + 1)
            {
                return Error("That is past the end.");
            }
            if (probe is { DolbyVision: true, Hdr: false })
            {
                // Its colours only make sense to a Dolby Vision screen: a cut would come out green and purple.
                return Error("This file is in a kind of Dolby Vision that can’t be made into a scene.", 422);
            }
            var cut = new SceneCut(url, b.Start, Math.Min(b.End - b.Start, Scenes.MaxLength), probe, Streams.PickAudio(probe, b.Audio, [])?.Index, AudioDelay: Math.Clamp(b.AudioDelay, -10, 10));
            if (b.Subtitle is { } n)
            {
                if (Cur.Streams.Get(b.Session ?? "") is not { } stream || stream.ItemId != item.Id || stream.Subtitles.FirstOrDefault(t => t.Index == n) is not { } track)
                {
                    return Error("The subtitles couldn't be read. Turn them off and on again, or share it without.", 409);
                }
                var delay = Math.Clamp(b.SubDelay, -600, 600);
                if (track.Image)
                {
                    cut = cut with { ImageSub = n, SubDelay = delay };
                }
                else if (await Cur.Streams.SubtitleTextAsync(stream, n, ctx.RequestAborted) is { } text)
                {
                    cut = cut with { Ass = SubtitleStyling.Apply(text, Cur.Host.Settings, track.Index < 1000 && track.Codec is "ass" or "ssa", delay - b.Start) };
                }
                else
                {
                    return Error("The subtitles couldn't be read. Turn them off and on again, or share it without.", 502);
                }
            }
            var show = item.Kind == MediaKind.Episode && item.ParentId != null ? Cur.Host.Library.Find(item.ParentId) : null;
            var scene = new Scene
            {
                Id = Social.NewId(), AccountId = me.Id, ItemId = item.Id, Kind = item.Kind == MediaKind.Movie ? "movie" : "show",
                Title = show?.Title ?? item.ParentTitle ?? item.Title, Year = show?.Year ?? item.Year, PosterUrl = show?.PosterUrl ?? item.PosterUrl,
                ShowId = show?.Id, Season = item.Kind == MediaKind.Episode ? item.Season ?? 1 : null, Number = item.Kind == MediaKind.Episode ? item.Index ?? 0 : null, Episode = item.Kind == MediaKind.Episode ? item.Title : null,
                Start = b.Start, Length = cut.Length, Text = Clips.Clean(b.Text, Scenes.MaxText), Spoiler = b.Spoiler, Shared = b.Share,
            };
            try
            {
                s.Scenes.Add(scene);
            }
            catch (ClipException e)
            {
                return Error(e.Message, e.Status);
            }
            // The film goes on meanwhile: whoever shared it hears when it is done.
            _ = Task.Run(() => MakeAsync(s, me, scene, cut, to));
            return Results.Accepted(null, new { scene.Id });
        });

        // Only for the site's own player. Opened as a page by itself, a browser would put a download button on it.
        app.MapGet("/api/social/scenes/{id}/video", (HttpContext ctx, string id) =>
        {
            if (s.Scenes.Get(id) is not { } x || !MaySee(s, Me(ctx), x) || !File.Exists(s.Scenes.VideoPath(id))
                || ctx.Request.Headers["Sec-Fetch-Dest"].ToString() is not ("" or "video"))
            {
                return Gone();
            }
            ctx.Response.Headers.CacheControl = "private, no-cache";
            ctx.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
            return Results.File(s.Scenes.VideoPath(id), "video/mp4", lastModified: File.GetLastWriteTimeUtc(s.Scenes.VideoPath(id)), enableRangeProcessing: true);
        });

        app.MapGet("/api/social/scenes/{id}/thumb", (HttpContext ctx, string id) =>
        {
            if (s.Scenes.Get(id) is not { } x || !MaySee(s, Me(ctx), x) || !File.Exists(s.Scenes.ThumbPath(id)))
            {
                return Gone();
            }
            ctx.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.File(s.Scenes.ThumbPath(id), "image/jpeg");
        });

        // ---- what people make of one in the feed
        IResult On(HttpContext ctx, string id, Func<Scene, IResult> f)
        {
            try
            {
                return s.Scenes.Get(id) is { } x && Posted(s, Me(ctx), x) ? f(x) : Gone();
            }
            catch (ClipException e)
            {
                return Error(e.Message, e.Status);
            }
        }
        IResult Now(HttpContext ctx, Scene? x) => x == null ? Gone() : Results.Ok(Dto(s, ctx, x));

        app.MapGet("/api/social/scenes/{id}", (HttpContext ctx, string id) => On(ctx, id, x => Now(ctx, x)));
        app.MapDelete("/api/social/scenes/{id}", (HttpContext ctx, string id) =>
        {
            var me = Me(ctx);
            if (s.Scenes.Get(id) is not { } x || !MaySee(s, me, x))
            {
                return Results.Ok();
            }
            if (x.AccountId != me.Id && !(me.IsAdmin && Posted(s, me, x)))
            {
                return Error("Only the person who shared a scene, or an admin, can delete it.", 403);
            }
            s.Scenes.Remove(id);
            MessagesApi.DropScene(s, id);
            return Results.Ok();
        });
        app.MapPost("/api/social/scenes/{id}/like", (HttpContext ctx, string id, ClipLikeBody b) => On(ctx, id, x =>
        {
            var now = s.Scenes.Like(id, Me(ctx).Id, b.On);
            if (b.On && now != null)
            {
                SocialApi.Liked(s, Me(ctx), x.AccountId, "scene:" + id);
            }
            return Now(ctx, now);
        }));
        app.MapGet("/api/social/scenes/{id}/comments", (HttpContext ctx, string id) =>
            On(ctx, id, x => Results.Ok(x.Comments.AsEnumerable().Reverse().Select(c => Talk.CommentDto(s, ctx, x.AccountId, "scene:" + id, c)))));
        app.MapPost("/api/social/scenes/{id}/comments", (HttpContext ctx, string id, ClipCommentBody b) => On(ctx, id, x =>
        {
            var now = s.Scenes.Comment(id, Me(ctx), b.Text, b.To);
            if (now != null)
            {
                Talk.Said(s, Me(ctx), "scene:" + id, x.AccountId, "/social/scene/" + id, now.Comments, now.Comments[^1], x.Spoiler);
            }
            return Now(ctx, now);
        }));
        app.MapDelete("/api/social/scenes/{id}/comments/{cid}", (HttpContext ctx, string id, string cid) => On(ctx, id, x =>
            x.Comments.FirstOrDefault(c => c.Id == cid) is { } c && !ClipsApi.MayUncomment(ctx, x.AccountId, c)
                ? Error("You can only delete your own comments.", 403)
                : Now(ctx, s.Scenes.Uncomment(id, cid))));
    }

    private static async Task MakeAsync(ServerContext s, Account me, Scene scene, SceneCut cut, List<string> to)
    {
        Scene? made = null;
        try
        {
            made = await s.Scenes.CutAsync(scene.Id, cut);
        }
        catch (Exception e)
        {
            AppLog.Warn($"scenes: {scene.Id}: {e.GetType().Name}: {e.Message}");
        }
        if (made == null)
        {
            s.Scenes.Remove(scene.Id);
            s.Live.Send(me.Id, "scene", _ => new { scene.Id, ok = false, shared = scene.Shared, sent = 0 });
            return;
        }
        // They may have stopped following each other, or been removed, in the meantime.
        var sent = to.Count(x => s.Accounts.Get(x) != null && MessagesApi.MayWrite(s, me.Id, x) && MessagesApi.Send(s, me, x, made.Text, null, scene: made) != null);
        if (!made.Shared && sent == 0)
        {
            s.Scenes.Remove(made.Id);
        }
        s.Live.Send(me.Id, "scene", _ => new { made.Id, ok = made.Shared || sent > 0, shared = made.Shared, sent });
    }
}
