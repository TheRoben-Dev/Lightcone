using System.Diagnostics;

namespace Lightcone.Web;

public sealed record ClipConnectBody(string? Code, string? App, string? DeviceName);
/// <summary>Only the fields that are sent change; an empty text clears one.</summary>
public sealed record ClipEditBody(string? Title, ClipGame? Game, string? Description, List<string>? Tags);
public sealed record ClipSettingsBody(bool Enabled, string? Folder, long? MaxBytes);

/// <summary>Game clips over HTTP: the Clips pages, and the receiving side for Savefile (server/docs/clips-api.md).</summary>
public static class ClipsApi
{
    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static ClipKey? Key(HttpContext ctx) => ctx.Items["clipKey"] as ClipKey;
    private static bool MayShare(Account a) => a.IsAdmin || a.MayUpload;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    /// <summary>The person who shared it and admins; an app only the clips it sent itself.</summary>
    private static bool MayChange(HttpContext ctx, Clip c) =>
        Key(ctx) is { } k ? c.KeyId == k.Id && c.AccountId == k.AccountId : Me(ctx).IsAdmin || c.AccountId == Me(ctx).Id;

    private static object Dto(ServerContext s, HttpContext ctx, Clip c)
    {
        var by = s.Accounts.Get(c.AccountId);
        return new
        {
            c.Id,
            url = $"/clips/{c.Id}",
            title = c.Title ?? (c.Game == null ? "Clip" : $"{c.Game} clip"),
            named = c.Title != null,
            c.Game,
            c.Description,
            c.Tags,
            captured = c.Captured,
            added = c.Added,
            by = new { id = c.AccountId, name = by?.Name ?? c.AccountName, color = by?.Color ?? 7 },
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
            canEdit = MayChange(ctx, c),
            deleted = c.Deleted,
            goneAt = c.Deleted + Clips.TrashLife,
        };
    }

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
                enabled = s.Clips.Enabled && MayShare(Me(ctx)),
                account = new { Me(ctx).Id, name = Me(ctx).Name },
                maxBytes = set.MaxBytes,
                freeBytes = set.Folder is { } f && Clips.Online(f) ? Ingest.FreeBytes(f) : null,
                extensions = Clips.Extensions,
            });
        });

        app.MapPost("/api/clips/uploads", (HttpContext ctx, ClipUploadBody b) => Guard(() =>
        {
            if (!MayShare(Me(ctx)))
            {
                return Error("Your account can't share clips. Ask the server's owner.", 403);
            }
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
            if (s.Clips.Get(id) is not { Deleted: null } c)
            {
                return Error("That clip isn't here any more.", 404);
            }
            if (!MayChange(ctx, c))
            {
                return Error("Only the person who shared a clip, or an admin, can change it.", 403);
            }
            var game = b.Game == null ? c.Game : s.Clips.GameName(b.Game.Name);
            var done = s.Clips.Update(id, x => x with
            {
                Title = b.Title == null ? x.Title : Clips.Clean(b.Title, 140),
                Game = game,
                SteamAppId = b.Game == null ? x.SteamAppId : b.Game.SteamAppId,
                Description = b.Description == null ? x.Description : Clips.Clean(b.Description, 2000),
                Tags = b.Tags == null ? x.Tags : Clips.CleanTags(b.Tags),
            });
            return done == null ? Error("That clip isn't here any more.", 404) : Results.Ok(Dto(s, ctx, done));
        });

        app.MapDelete("/api/clips/{id}", (HttpContext ctx, string id, bool? forever) => Guard(() =>
        {
            if (s.Clips.Get(id) is not { } c)
            {
                return Results.Ok();
            }
            if (!MayChange(ctx, c))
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
            mayShare = s.Clips.Enabled && MayShare(Me(ctx)),
            maxBytes = s.Clips.Settings.MaxBytes,
            extensions = Clips.Extensions,
            clips = s.Clips.Enabled ? s.Clips.All.Where(c => c.Deleted == null).OrderByDescending(c => c.Added).Select(c => Dto(s, ctx, c)) : [],
        }));

        app.MapGet("/api/clips/deleted", (HttpContext ctx) =>
            Results.Ok(s.Clips.All.Where(c => c.Deleted != null && MayChange(ctx, c)).OrderByDescending(c => c.Deleted).Select(c => Dto(s, ctx, c))));

        app.MapGet("/api/clips/{id}", (HttpContext ctx, string id) =>
            s.Clips.Enabled && s.Clips.Get(id) is { Deleted: null } c ? Results.Ok(Dto(s, ctx, c)) : Error("That clip isn't here any more.", 404));

        app.MapPost("/api/clips/{id}/restore", (HttpContext ctx, string id) => Guard(() =>
        {
            if (s.Clips.Get(id) is not { } c || !MayChange(ctx, c))
            {
                return Error("That clip isn't here any more.", 404);
            }
            return Results.Ok(Dto(s, ctx, s.Clips.Restore(id)!));
        }));

        // ?copy=true: the version that plays everywhere. ?download=true: the original as a download.
        app.MapGet("/api/clips/{id}/video", (HttpContext ctx, string id, bool? copy, bool? download) =>
        {
            if (!s.Clips.Enabled || s.Clips.Get(id) is not { Deleted: null } c || copy == true && !c.Copy)
            {
                return Error("That clip isn't here any more.", 404);
            }
            var file = copy == true ? s.Clips.CopyPath(c) : s.Clips.PathOf(c);
            if (!File.Exists(file))
            {
                return Clips.Online(c.Root) ? Error("The clip's file is gone from the clips folder.", 404) : Error("The clips drive isn't connected right now.", 503);
            }
            ctx.Response.Headers.CacheControl = "private, max-age=3600";
            return Results.File(file, Clips.ContentType(file), download == true ? Path.GetFileName(c.File) : null, File.GetLastWriteTimeUtc(file), enableRangeProcessing: true);
        });

        app.MapGet("/api/clips/{id}/thumb", (HttpContext ctx, string id) =>
        {
            if (s.Clips.Get(id) is not { } c || !s.Clips.Enabled && !Me(ctx).IsAdmin || c.Deleted != null && !MayChange(ctx, c) || !File.Exists(s.Clips.ThumbPath(c)))
            {
                return Results.NotFound();
            }
            ctx.Response.Headers.CacheControl = "private, max-age=604800";
            return Results.File(s.Clips.ThumbPath(c), "image/jpeg");
        });
    }

    // ------------------------------------------------------------------ settings

    private static void MapSettings(WebApplication app, ServerContext s)
    {
        object KeyDto(ClipKey k) => new { k.Id, k.App, k.Device, account = s.Accounts.Get(k.AccountId)?.Name, k.Created, k.LastUsed, sent = s.Clips.All.Count(c => c.KeyId == k.Id && c.Deleted == null) };

        app.MapPost("/api/clips/code", (HttpContext ctx) =>
            !s.Clips.Enabled ? Error("Game clips are turned off on this server.", 403)
            : !MayShare(Me(ctx)) ? Error("Your account can't share clips. Ask the server's owner.", 403)
            : Results.Ok(new { code = s.ClipKeys.NewCode(Me(ctx).Id), minutes = 15 }));

        // Your own connected apps; admins see everyone's.
        app.MapGet("/api/clips/keys", (HttpContext ctx) =>
            Results.Ok(s.ClipKeys.All.Where(k => Me(ctx).IsAdmin || k.AccountId == Me(ctx).Id).OrderByDescending(k => k.Created).Select(KeyDto)));

        app.MapDelete("/api/clips/keys/{id}", (HttpContext ctx, string id) =>
        {
            if (s.ClipKeys.All.FirstOrDefault(k => k.Id == id) is not { } k || !Me(ctx).IsAdmin && k.AccountId != Me(ctx).Id)
            {
                return Results.NotFound();
            }
            s.ClipKeys.Revoke(id);
            return Results.Ok();
        });

        app.MapGet("/api/admin/clips", async (CancellationToken ct) => Results.Ok(await AdminAsync(s, ct)));

        app.MapPut("/api/admin/clips", (ClipSettingsBody b, CancellationToken ct) => Guard(async () =>
        {
            if (b.Folder is { Length: > 0 } folder && folder.TrimEnd('/') != s.Clips.Settings.Folder)
            {
                await CheckFolderAsync(s, Path.GetFullPath(folder).TrimEnd('/'), ct);
            }
            s.Clips.Configure(b.Enabled, b.Folder ?? s.Clips.Settings.Folder, b.MaxBytes ?? s.Clips.Settings.MaxBytes);
            return Results.Ok(await AdminAsync(s, ct));
        }));
    }

    private static async Task<object> AdminAsync(ServerContext s, CancellationToken ct)
    {
        var set = s.Clips.Settings;
        var all = s.Clips.All;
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
