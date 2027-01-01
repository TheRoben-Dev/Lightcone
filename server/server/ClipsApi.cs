using System.Diagnostics;

namespace Lightcone.Web;

public sealed record ClipConnectBody(string? Code, string? App, string? DeviceName);
/// <summary>Only the fields that are sent change; an empty text clears one.</summary>
public sealed record ClipEditBody(string? Title, ClipGame? Game, string? Description, List<string>? Tags, bool? Private = null);
public sealed record ClipLikeBody(bool On);
public sealed record ClipCommentBody(string? Text);
/// <param name="Action">"delete", "restore", "private", "public" or "game" (sets <paramref name="Game"/>, empty clears it).</param>
public sealed record ClipBatchBody(List<string>? Ids, string? Action, string? Game);
public sealed record ClipSettingsBody(bool Enabled, string? Folder, long? MaxBytes);

/// <summary>Game clips over HTTP: the Clips pages, and the receiving side for Savefile (server/docs/clips-api.md).</summary>
public static class ClipsApi
{
    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static ClipKey? Key(HttpContext ctx) => ctx.Items["clipKey"] as ClipKey;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    /// <summary>
    /// A private clip exists only for the person who shared it, and the clips of a private page only for them and the
    /// followers they accepted. For everyone else, admins too, the answers are those of a clip that isn't there.
    /// </summary>
    internal static bool MaySee(ServerContext s, HttpContext ctx, Clip c) => c.AccountId == Me(ctx).Id || !c.Private && s.Social.MaySee(Me(ctx).Id, c.AccountId);

    /// <summary>The person who shared it and, unless it is private, admins; an app only the clips it sent itself.</summary>
    private static bool MayChange(ServerContext s, HttpContext ctx, Clip c) =>
        Key(ctx) is { } k ? c.KeyId == k.Id && c.AccountId == k.AccountId : c.AccountId == Me(ctx).Id || Me(ctx).IsAdmin && MaySee(s, ctx, c);

    /// <summary>People share devices, so a browser asks again before it shows a private clip from its cache.</summary>
    private static string Keep(ServerContext s, Clip c, int seconds) => c.Private || s.Social.Of(c.AccountId).Private ? "private, no-cache" : $"private, max-age={seconds}";

    internal static object Dto(ServerContext s, HttpContext ctx, Clip c)
    {
        var name = Clips.IsMadeUp(c.Title) ? null : c.Title;
        return new
        {
            c.Id,
            url = $"/clips/{c.Id}",
            title = name ?? (c.Game == null ? "Clip" : $"{c.Game} clip"),
            // False when there is no title, or only a file name that says nothing. The site then shows the game and the date.
            named = name != null,
            c.Game,
            c.Description,
            c.Tags,
            c.Private,
            mine = c.AccountId == Me(ctx).Id,
            captured = c.Captured,
            added = c.Added,
            by = SocialApi.By(s, c.AccountId, c.AccountName),
            c.Via,
            c.Size,
            c.Duration,
            c.Width,
            c.Height,
            c.Fps,
            c.Codec,
            c.State,
            c.Error,
            progress = s.Clips.Progress(c.Id),
            c.Original,
            c.Copy,
            c.Thumb,
            fileName = Path.GetFileName(c.File),
            canEdit = MayChange(s, ctx, c),
            likes = c.Likes.Count,
            liked = c.Likes.Contains(Me(ctx).Id),
            // The latest few others by name; the person's own like is in liked.
            likers = c.Likes.Where(x => x != Me(ctx).Id).Reverse().Select(x => s.Accounts.Get(x)?.Name).OfType<string>().Take(2).ToList(),
            comments = c.Comments.Count,
            lately = c.Comments.TakeLast(2).Select(x => CommentDto(s, ctx, c.AccountId, x)).ToList(),
            deleted = c.Deleted,
            goneAt = c.Deleted + Clips.TrashLife,
        };
    }

    internal static object CommentDto(ServerContext s, HttpContext ctx, string ownerId, ClipComment x)
    {
        return new
        {
            x.Id,
            x.Text,
            x.At,
            by = SocialApi.By(s, x.AccountId, x.AccountName),
            mine = x.AccountId == Me(ctx).Id,
            canDelete = MayUncomment(ctx, ownerId, x),
        };
    }

    /// <summary>Whoever wrote it, the person whose clip or review it is, and admins.</summary>
    internal static bool MayUncomment(HttpContext ctx, string ownerId, ClipComment x) => x.AccountId == Me(ctx).Id || ownerId == Me(ctx).Id || Me(ctx).IsAdmin;

    private static async Task<IResult> Guard(Func<Task<IResult>> f)
    {
        try
        {
            return await f();
        }
        catch (ClipException e)
        {
            return Error(e.Message, e.Status);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Error("Writing the clip failed: " + e.Message, 507);
        }
    }

    private static IResult Guard(Func<IResult> f) => Guard(() => Task.FromResult(f())).GetAwaiter().GetResult();

    public static void Map(WebApplication app, ServerContext s)
    {
        MapSending(app, s);
        MapWatching(app, s);
        MapSettings(app, s);
    }

    // ------------------------------------------------------------------ sending (Savefile and the browser)

    private static void MapSending(WebApplication app, ServerContext s)
    {
        app.MapPost("/api/clips/connect", (HttpContext ctx, ClipConnectBody b) =>
        {
            var r = s.ClipKeys.Connect(b.Code, b.App, b.DeviceName, out var secret, out var key);
            if (r != Pairing.PairResult.Ok)
            {
                return r == Pairing.PairResult.Locked
                    ? Error("Too many wrong codes. Wait a minute and try again.", 429)
                    : Error("That code isn't right, or it has expired. Make a new one in Lightcone under Settings › Game clips.");
            }
            if (s.Accounts.Get(key!.AccountId) is not { } a)
            {
                s.ClipKeys.Revoke(key.Id);
                return Error("That code isn't right, or it has expired.");
            }
            ctx.Response.Headers.CacheControl = "no-store";
            Lightcone.Host.AppLog.Info($"clips: {key.App} on {key.Device} connected for {a.Username}");
            return Results.Ok(new { key = secret, server = "Lightcone Server", account = new { a.Id, name = a.Name } });
        });

        app.MapGet("/api/clips/connection", (HttpContext ctx) =>
        {
            var set = s.Clips.Settings;
            return Results.Ok(new
            {
                enabled = s.Clips.Enabled,
                account = new { Me(ctx).Id, name = Me(ctx).Name },
                maxBytes = set.MaxBytes,
                freeBytes = set.Folder is { } f && Clips.Online(f) ? Ingest.FreeBytes(f) : null,
                extensions = Clips.Extensions,
                // Older servers don't know private clips and would show them to everyone, so an app looks here first.
                privateClips = true,
            });
        });

        app.MapPost("/api/clips/uploads", (HttpContext ctx, ClipUploadBody b) => Guard(() =>
        {
            var (up, clip) = s.Clips.StartUpload(b, Me(ctx), Key(ctx));
            return clip != null
                ? Results.Ok(new { clip = Dto(s, ctx, clip) })
                : Results.Ok(new { id = up!.Id, offset = s.Clips.Offset(up), chunkBytes = Clips.ChunkBytes });
        }));

        app.MapGet("/api/clips/uploads/{id}", (HttpContext ctx, string id) =>
            s.Clips.Upload(id) is { } u && u.AccountId == Me(ctx).Id
                ? Results.Ok(new { id, offset = s.Clips.Offset(u), size = u.Body.Size, chunkBytes = Clips.ChunkBytes })
                : Error("That upload is gone. Start it again.", 404));

        app.MapPatch("/api/clips/uploads/{id}", (HttpContext ctx, string id, long offset) => Guard(async () =>
        {
            if (s.Clips.Upload(id) is not { } u || u.AccountId != Me(ctx).Id)
            {
                return Error("That upload is gone. Start it again.", 404);
            }
            var (now, clip) = await s.Clips.AppendAsync(u, offset, ctx.Request.Body, ctx.RequestAborted);
            return Results.Ok(new { offset = now, clip = clip == null ? null : Dto(s, ctx, clip) });
        }));

        app.MapDelete("/api/clips/uploads/{id}", async (HttpContext ctx, string id) =>
        {
            if (s.Clips.Upload(id) is { } u && u.AccountId == Me(ctx).Id)
            {
                await s.Clips.CancelAsync(u);
            }
            return Results.Ok();
        });

        app.MapPatch("/api/clips/{id}", (HttpContext ctx, string id, ClipEditBody b) =>
        {
            if (s.Clips.Get(id) is not { Deleted: null } c || !MaySee(s, ctx, c))
            {
                return Error("That clip isn't here any more.", 404);
            }
            if (!MayChange(s, ctx, c))
            {
                return Error("Only the person who shared a clip, or an admin, can change it.", 403);
            }
            if (b.Private is { } hide && hide != c.Private && c.AccountId != Me(ctx).Id)
            {
                return Error("Only the person who shared a clip can make it private or public.", 403);
            }
            var game = b.Game == null ? c.Game : s.Clips.GameName(b.Game.Name);
            var done = s.Clips.Update(id, x => x with
            {
                Title = b.Title == null ? x.Title : Clips.Clean(b.Title, 140),
                Game = game,
                SteamAppId = b.Game == null ? x.SteamAppId : b.Game.SteamAppId,
                Description = b.Description == null ? x.Description : Clips.Clean(b.Description, 2000),
                Tags = b.Tags == null ? x.Tags : Clips.CleanTags(b.Tags),
                Private = b.Private ?? x.Private,
            });
            return done == null ? Error("That clip isn't here any more.", 404) : Results.Ok(Dto(s, ctx, done));
        });

        app.MapDelete("/api/clips/{id}", (HttpContext ctx, string id, bool? forever) => Guard(() =>
        {
            if (s.Clips.Get(id) is not { } c || !MaySee(s, ctx, c))
            {
                return Results.Ok();
            }
            if (!MayChange(s, ctx, c))
            {
                return Error("Only the person who shared a clip, or an admin, can delete it.", 403);
            }
            s.Clips.Delete(id);
            if (forever == true && Key(ctx) == null && !s.Clips.Purge(id))
            {
                return Error("The clips drive isn't connected right now, so the file is still there. Try again later.", 503);
            }
            return Results.Ok();
        }));
    }

    // ------------------------------------------------------------------ watching

    private static void MapWatching(WebApplication app, ServerContext s)
    {
        app.MapGet("/api/clips", (HttpContext ctx) => Results.Ok(new
        {
            enabled = s.Clips.Enabled,
            mayShare = s.Clips.Enabled,
            maxBytes = s.Clips.Settings.MaxBytes,
            extensions = Clips.Extensions,
            clips = s.Clips.Enabled ? s.Clips.All.Where(c => c.Deleted == null && MaySee(s, ctx, c)).OrderByDescending(c => c.Added).Select(c => Dto(s, ctx, c)) : [],
        }));

        app.MapGet("/api/clips/deleted", (HttpContext ctx) =>
            Results.Ok(s.Clips.All.Where(c => c.Deleted != null && MayChange(s, ctx, c)).OrderByDescending(c => c.Deleted).Select(c => Dto(s, ctx, c))));

        app.MapGet("/api/clips/{id}", (HttpContext ctx, string id) =>
            s.Clips.Enabled && s.Clips.Get(id) is { Deleted: null } c && MaySee(s, ctx, c) ? Results.Ok(Dto(s, ctx, c)) : Error("That clip isn't here any more.", 404));

        app.MapPost("/api/clips/{id}/restore", (HttpContext ctx, string id) => Guard(() =>
        {
            if (s.Clips.Get(id) is not { } c || !MayChange(s, ctx, c))
            {
                return Error("That clip isn't here any more.", 404);
            }
            return Results.Ok(Dto(s, ctx, s.Clips.Restore(id)!));
        }));

        MapTalking(app, s);

        // Several at once, from the Clips page. Clips that aren't the person's own are left alone and counted as skipped;
        // only restoring follows the Recently deleted list, where admins find other people's public clips too.
        app.MapPost("/api/clips/batch", (HttpContext ctx, ClipBatchBody b) => Guard(() =>
        {
            if (b.Action is not ("delete" or "restore" or "private" or "public" or "game"))
            {
                return Error("Unknown action.");
            }
            var ids = (b.Ids ?? []).Distinct().ToList();
            var mine = ids.Select(s.Clips.Get).OfType<Clip>()
                .Where(c => b.Action == "restore" ? c.Deleted != null && MayChange(s, ctx, c) : c.Deleted == null && c.AccountId == Me(ctx).Id)
                .Select(c => c.Id).ToHashSet();
            string? problem = null;
            if (b.Action is "delete" or "restore")
            {
                foreach (var id in mine.ToList())
                {
                    try
                    {
                        _ = b.Action == "delete" ? s.Clips.Delete(id) : s.Clips.Restore(id);
                    }
                    catch (ClipException e)
                    {
                        // One drive can be away while the others answer: do what can be done, and say what couldn't.
                        problem = e.Message;
                        mine.Remove(id);
                    }
                }
            }
            else
            {
                var game = b.Action == "game" ? s.Clips.GameName(b.Game) : null;
                s.Clips.UpdateMany(mine, c => b.Action switch
                {
                    "game" => c with { Game = game, SteamAppId = game == c.Game ? c.SteamAppId : null },
                    _ => c with { Private = b.Action == "private" },
                });
            }
            return Results.Ok(new { done = mine, skipped = ids.Count - mine.Count, problem });
        }));

        // ?copy=true: the version that plays everywhere. ?download=true: the original as a download.
        app.MapGet("/api/clips/{id}/video", (HttpContext ctx, string id, bool? copy, bool? download) =>
        {
            if (!s.Clips.Enabled || s.Clips.Get(id) is not { Deleted: null } c || !MaySee(s, ctx, c) || copy == true && !c.Copy)
            {
                return Error("That clip isn't here any more.", 404);
            }
            var file = copy == true ? s.Clips.CopyPath(c) : s.Clips.PathOf(c);
            if (!File.Exists(file))
            {
                return Clips.Online(c.Root) ? Error("The clip's file is gone from the clips folder.", 404) : Error("The clips drive isn't connected right now.", 503);
            }
            ctx.Response.Headers.CacheControl = Keep(s, c, 3600);
            return Results.File(file, Clips.ContentType(file), download == true ? Path.GetFileName(c.File) : null, File.GetLastWriteTimeUtc(file), enableRangeProcessing: true);
        });

        app.MapGet("/api/clips/{id}/thumb", (HttpContext ctx, string id) =>
        {
            if (s.Clips.Get(id) is not { } c || !MaySee(s, ctx, c) || !s.Clips.Enabled && !Me(ctx).IsAdmin || c.Deleted != null && !MayChange(s, ctx, c) || !File.Exists(s.Clips.ThumbPath(c)))
            {
                return Results.NotFound();
            }
            ctx.Response.Headers.CacheControl = Keep(s, c, 604800);
            return Results.File(s.Clips.ThumbPath(c), "image/jpeg");
        });
    }

    // ------------------------------------------------------------------ likes and comments

    private static void MapTalking(WebApplication app, ServerContext s)
    {
        // Whoever can watch a clip can like it and say something about it.
        IResult On(HttpContext ctx, string id, Func<Clip, IResult> f) => Guard(() =>
            s.Clips.Enabled && s.Clips.Get(id) is { Deleted: null } c && MaySee(s, ctx, c) ? f(c) : Error("That clip isn't here any more.", 404));

        app.MapPost("/api/clips/{id}/like", (HttpContext ctx, string id, ClipLikeBody b) =>
            On(ctx, id, c =>
            {
                var now = s.Clips.Like(id, Me(ctx).Id, b.On)!;
                if (b.On)
                {
                    SocialApi.Liked(s, Me(ctx), c.AccountId, "clip:" + id);
                }
                return Results.Ok(Dto(s, ctx, now));
            }));

        // Newest first, as the site shows them.
        app.MapGet("/api/clips/{id}/comments", (HttpContext ctx, string id) =>
            On(ctx, id, c => Results.Ok(c.Comments.AsEnumerable().Reverse().Select(x => CommentDto(s, ctx, c.AccountId, x)))));

        app.MapPost("/api/clips/{id}/comments", (HttpContext ctx, string id, ClipCommentBody b) =>
            On(ctx, id, c =>
            {
                var now = s.Clips.Comment(id, Me(ctx), b.Text)!;
                SocialApi.Commented(s, Me(ctx), c.AccountId, "clip:" + id, "/clips/" + id, b.Text);
                return Results.Ok(Dto(s, ctx, now));
            }));

        app.MapDelete("/api/clips/{id}/comments/{cid}", (HttpContext ctx, string id, string cid) => On(ctx, id, c =>
            c.Comments.FirstOrDefault(x => x.Id == cid) is { } x && !MayUncomment(ctx, c.AccountId, x)
                ? Error("You can only delete your own comments.", 403)
                : Results.Ok(Dto(s, ctx, s.Clips.Uncomment(id, cid)!))));
    }

    // ------------------------------------------------------------------ settings

    private static void MapSettings(WebApplication app, ServerContext s)
    {
        // Counts leave out what the person asking can't see.
        object KeyDto(HttpContext ctx, ClipKey k) => new { k.Id, k.App, k.Device, account = s.Accounts.Get(k.AccountId)?.Name, k.Created, k.LastUsed, sent = s.Clips.All.Count(c => c.KeyId == k.Id && c.Deleted == null && MaySee(s, ctx, c)) };

        app.MapPost("/api/clips/code", (HttpContext ctx) =>
            !s.Clips.Enabled ? Error("Game clips are turned off on this server.", 403)
            : Results.Ok(new { code = s.ClipKeys.NewCode(Me(ctx).Id), minutes = 15 }));

        // Your own connected apps; admins see everyone's.
        app.MapGet("/api/clips/keys", (HttpContext ctx) =>
            Results.Ok(s.ClipKeys.All.Where(k => Me(ctx).IsAdmin || k.AccountId == Me(ctx).Id).OrderByDescending(k => k.Created).Select(k => KeyDto(ctx, k))));

        app.MapDelete("/api/clips/keys/{id}", (HttpContext ctx, string id) =>
        {
            if (s.ClipKeys.All.FirstOrDefault(k => k.Id == id) is not { } k || !Me(ctx).IsAdmin && k.AccountId != Me(ctx).Id)
            {
                return Results.NotFound();
            }
            s.ClipKeys.Revoke(id);
            return Results.Ok();
        });

        app.MapGet("/api/admin/clips", async (HttpContext ctx, CancellationToken ct) => Results.Ok(await AdminAsync(s, ctx, ct)));

        app.MapPut("/api/admin/clips", (HttpContext ctx, ClipSettingsBody b, CancellationToken ct) => Guard(async () =>
        {
            if (b.Folder is { Length: > 0 } folder && folder.TrimEnd('/') != s.Clips.Settings.Folder)
            {
                await CheckFolderAsync(s, Path.GetFullPath(folder).TrimEnd('/'), ct);
            }
            s.Clips.Configure(b.Enabled, b.Folder ?? s.Clips.Settings.Folder, b.MaxBytes ?? s.Clips.Settings.MaxBytes);
            return Results.Ok(await AdminAsync(s, ctx, ct));
        }));
    }

    private static async Task<object> AdminAsync(ServerContext s, HttpContext ctx, CancellationToken ct)
    {
        var set = s.Clips.Settings;
        // The space used counts every clip; the numbers only those the admin can see.
        var all = s.Clips.All.Where(c => MaySee(s, ctx, c)).ToList();
        return new
        {
            set.Enabled,
            set.Folder,
            set.MaxBytes,
            online = set.Folder != null && Clips.Online(set.Folder),
            free = set.Folder is { } f && Clips.Online(f) ? Ingest.FreeBytes(f) : null,
            used = s.Clips.Used(),
            count = all.Count(c => c.Deleted == null),
            deleted = all.Count(c => c.Deleted != null),
            // Worth a warning: filling the system disk stops the whole server.
            systemDisk = set.Folder != null && Device(set.Folder) is { } d && d == Device(s.Options.DataDir),
            suggestions = await SuggestionsAsync(s, ct),
        };
    }

    private static async Task<List<string>> LibraryPathsAsync(ServerContext s, CancellationToken ct)
    {
        var list = new List<string>();
        foreach (var l in (await s.Jellyfin.LibrariesAsync(ct)).EnumerateArray())
        {
            if (l.TryGetProperty("Locations", out var locs))
            {
                list.AddRange(locs.EnumerateArray().Select(p => p.GetString()).OfType<string>().Select(p => p.TrimEnd('/')));
            }
        }
        return list;
    }

    private static bool Inside(string path, string dir) => path == dir || path.StartsWith(dir + "/", StringComparison.Ordinal);

    /// <summary>Clips must never sit in a movie or show folder, or in one the sorter files from.</summary>
    private static async Task CheckFolderAsync(ServerContext s, string folder, CancellationToken ct)
    {
        if (!s.Server.MayBrowse(folder) || s.Server.BrowseRoots.Contains(folder))
        {
            throw new ClipException("Pick a folder inside the ones Lightcone Server can see.");
        }
        var taken = (await LibraryPathsAsync(s, ct)).Append(s.Ingest.InboxDir.TrimEnd('/')).Concat(s.Ingest.Settings.Watched.Select(w => w.TrimEnd('/')));
        if (taken.FirstOrDefault(t => Inside(folder, t) || Inside(t, folder)) is { } hit)
        {
            throw new ClipException($"{folder} overlaps with {hit}, which holds movies, shows or music. Clips need a folder of their own.");
        }
    }

    /// <summary>A "Clips" folder next to each library folder, one per drive, roomiest first. Never on the system disk.</summary>
    private static async Task<IEnumerable<object>> SuggestionsAsync(ServerContext s, CancellationToken ct)
    {
        List<string> libs;
        try
        {
            libs = await LibraryPathsAsync(s, ct);
        }
        catch (HttpRequestException)
        {
            return [];
        }
        var system = Device(s.Options.DataDir);
        return libs.Where(Directory.Exists)
            .Select(l => (Lib: l, Parent: Path.GetDirectoryName(l), Drive: Device(l)))
            .Where(x => x.Parent != null && x.Drive != null && x.Drive != system && Device(x.Parent) == x.Drive && Ingest.Writable(x.Parent))
            .Select(x => (Path: Path.Combine(x.Parent!, "Clips"), x.Drive))
            .Where(x => s.Server.MayBrowse(x.Path) && !libs.Any(l => Inside(x.Path, l)))
            .DistinctBy(x => x.Drive)
            .Select(x => (x.Path, Free: Ingest.FreeBytes(Path.GetDirectoryName(x.Path)!)))
            .OrderByDescending(x => x.Free ?? 0)
            .Select(x => (object)new { path = x.Path, free = x.Free, network = ServerApi.IsNetwork(Path.GetDirectoryName(x.Path)!) })
            .ToList();
    }

    /// <summary>The number of the drive a path is on (stat's st_dev, the same through bind mounts).</summary>
    private static string? Device(string path)
    {
        try
        {
            var psi = new ProcessStartInfo("stat") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in new[] { "-c", "%d", path })
            {
                psi.ArgumentList.Add(a);
            }
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit();
            return p.ExitCode == 0 && o.Length > 0 ? o : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
