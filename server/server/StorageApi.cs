using System.Text.Json;
using Lightcone.Host;

namespace Lightcone.Web;

public sealed record StorageFixBody(string? Path, string? Do);
/// <param name="Files">How many files and bytes the person was shown, so nothing goes that they didn't see.</param>
public sealed record StorageDeleteBody(string? Path, string? Password, int Files, long Size);

/// <summary>A place Lightcone keeps or reads media: a library folder, or a share or disk mounted on the server.</summary>
public sealed record StoragePlace(string Path, IReadOnlyList<string> Uses);

/// <summary>
/// Storage for admins: what Lightcone may really do in every place it uses, why not, how to change that, and
/// a file browser inside those places. Nothing changes unless an admin presses a button.
/// </summary>
public static class StorageApi
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static object? _last;
    /// <summary>Places the last check couldn't write to: on a share, looking at the rights alone doesn't tell.</summary>
    private static volatile IReadOnlyList<string> _shut = [];

    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    public static void Map(WebApplication app, ServerContext s)
    {
        app.MapGet("/api/admin/storage", () => Results.Ok(_last ?? new { at = (DateTimeOffset?)null, places = Array.Empty<object>(), helper = true }));
        app.MapPost("/api/admin/storage/check", async (CancellationToken ct) => Results.Ok(await CheckAsync(s, ct)));

        app.MapPost("/api/admin/storage/fix", async (HttpContext ctx, StorageFixBody b, CancellationToken ct) =>
        {
            var place = (await PlacesAsync(s, ct)).FirstOrDefault(p => p.Path == b.Path);
            if (place == null)
            {
                return Error("That folder isn’t in use any more. Check again.", 404);
            }
            try
            {
                if (b.Do is "folder-read" or "folder-write")
                {
                    await s.Helper.CallAsync("folders.grant", new { path = place.Path, write = b.Do == "folder-write" }, TimeSpan.FromHours(1), ct);
                }
                else if (b.Do is "share-write" or "share-read" or "reconnect")
                {
                    var (origins, _, _) = await OriginsAsync(s, [place.Path], ct);
                    if (!origins.TryGetValue(place.Path, out var o) || o is not { By: "lightcone", Name: { } name })
                    {
                        return Error("That share wasn’t connected by Lightcone, so Lightcone can’t change it.");
                    }
                    await (b.Do == "reconnect" ? s.Helper.CallAsync("mounts.reconnect", new { name }, TimeSpan.FromMinutes(5), ct)
                        : s.Helper.CallAsync("mounts.mode", new { name, readOnly = b.Do == "share-read" }, TimeSpan.FromMinutes(5), ct));
                }
                else
                {
                    return Error("Lightcone doesn’t know how to do that.");
                }
            }
            catch (HostHelperException e)
            {
                return Error(e.Message, 502);
            }
            AppLog.Info($"server: {Me(ctx).Username} changed access on {place.Path}: {b.Do}");
            if (b.Do is "folder-read" or "reconnect")
            {
                try
                {
                    await s.Jellyfin.ScanAllAsync(ct);
                }
                catch (HttpRequestException)
                {
                }
            }
            return Results.Ok(await CheckAsync(s, ct));
        });

        // Shares the server mounts by itself, in /etc/fstab say. Only what Linux knows, so a NAS that is off can't hold it up.
        app.MapGet("/api/admin/storage/shares", () => Results.Ok(StorageCheck.ReadMounts()
            .Where(m => m.Network && Worth(m, s.Server.BrowseRoots) && !StorageCheck.Inside(m.Target, "/mnt/lightcone")).DistinctBy(m => m.Target)
            .Select(m => new { path = m.Target, source = m.Source, kind = m.Smb ? "smb" : m.Nfs ? "nfs" : "network", readOnly = m.ReadOnly })));

        // ---- the file browser
        app.MapGet("/api/admin/storage/files", async (string? path, CancellationToken ct) =>
        {
            var roots = Roots(await PlacesAsync(s, ct));
            if (string.IsNullOrEmpty(path))
            {
                return Results.Ok(new { path = "", parent = (string?)null, free = (long?)null, more = 0, items = roots.Select(r => new FileRow(r, r, "folder", null, null, null, null)) });
            }
            if (Drives.Away(path))
            {
                return Error(Silent, 503);
            }
            if (Locate(path, roots) is not { } full)
            {
                return Error("That is outside the folders Lightcone uses.", 404);
            }
            var look = Task.Factory.StartNew(() => List(full, roots), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            if (await Task.WhenAny(look, Task.Delay(Patience, ct)) != look)
            {
                return Error("The folder doesn’t answer. Is the NAS on?", 504);
            }
            try
            {
                return Results.Ok(await look);
            }
            catch (DirectoryNotFoundException)
            {
                return Error("That folder isn’t there any more.", 404);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Error(e is UnauthorizedAccessException ? "Lightcone isn’t allowed to open this folder." : $"The folder can’t be read: {e.Message}", 409);
            }
        });

        app.MapPost("/api/admin/storage/try", async (PathBody b, CancellationToken ct) =>
        {
            var places = await PlacesAsync(s, ct);
            if (Drives.Away(b.Path))
            {
                return Error(Silent, 503);
            }
            if (Locate(b.Path, Roots(places)) is not { } full)
            {
                return Error("That is outside the folders Lightcone uses.", 404);
            }
            var (origins, addresses, _) = await OriginsAsync(s, [full], ct);
            var r = await LookAsync(s, full, StorageCheck.ReadMounts(), origins.GetValueOrDefault(full), addresses);
            return Results.Ok(new { r.Advice.State, r.Advice.Title, r.Advice.Text });
        });

        app.MapGet("/api/admin/storage/weigh", async (string? path, CancellationToken ct) =>
        {
            var places = await PlacesAsync(s, ct);
            if (MayGo(path, places, StorageCheck.ReadMounts(), out var full) is { } no)
            {
                return Error(no, 409);
            }
            try
            {
                var w = await Task.Run(() => Weigh(full, ct), ct);
                return Results.Ok(new { path = full, w.Folder, w.Files, w.Folders, w.Size, names = w.Names, warn = Warn(s, full) });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Error($"Not everything in there can be seen, so Lightcone won’t delete it: {e.Message}", 409);
            }
        });

        app.MapPost("/api/admin/storage/delete", async (HttpContext ctx, StorageDeleteBody b) =>
        {
            var me = Me(ctx);
            if (me.PasswordHash.Length == 0 || !AccountStore.VerifySecret(b.Password ?? "", me.PasswordHash))
            {
                return Error("That isn’t your password.", 403);
            }
            // Not tied to the request: a closed tab shouldn't leave half a folder.
            var places = await PlacesAsync(s, CancellationToken.None);
            if (MayGo(b.Path, places, StorageCheck.ReadMounts(), out var full) is { } no)
            {
                return Error(no, 409);
            }
            if (s.Mover.Touches(full))
            {
                return Error("It’s being moved, or something in it is. Wait for that, or cancel it.", 409);
            }
            try
            {
                var w = await Task.Run(() => Weigh(full, CancellationToken.None));
                if (w.Files != b.Files || w.Size != b.Size)
                {
                    return Error("What’s in there changed since you looked. Nothing was deleted; look again.", 409);
                }
                var folder = w.Folder;
                if (await ServerApi.OpenFolderAsync(s, folder ? full : Path.GetDirectoryName(full)!, folder, "delete", CancellationToken.None) is { } why)
                {
                    return Error(why, 409);
                }
                await Task.Run(() => Remove(full, folder));
                AppLog.Info($"server: {me.Username} deleted {full} ({w.Files} files, {Ingest.Gb(w.Size)})");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn($"server: deleting {full}: {e.Message}");
                return Error($"Not everything could be deleted: {e.Message}", 409);
            }
            s.Space.Stale();
            try
            {
                await s.Jellyfin.MediaUpdatedAsync([full], CancellationToken.None, "Deleted");
            }
            catch (HttpRequestException e)
            {
                AppLog.Warn($"server: telling Jellyfin about {full}: {e.Message}");
            }
            ServerApi.Later(s, 70);   // Jellyfin takes about a minute to notice
            return Results.Ok(new { });
        });
    }

    /// <summary>Checks both ends of a move from the file browser. No is why it can't be; null when it can.</summary>
    internal static async Task<(string From, string To, string? No)> MayMoveAsync(ServerContext s, string? path, string? to, CancellationToken ct)
    {
        var places = await PlacesAsync(s, ct);
        if (MayGo(path, places, StorageCheck.ReadMounts(), out var from) is { } no)
        {
            return ("", "", no.Replace("deleted", "moved", StringComparison.Ordinal).Replace("delete", "move", StringComparison.Ordinal));
        }
        if (Drives.Away(to))
        {
            return ("", "", Silent);
        }
        if (Locate(to, Roots(places)) is not { } dir || !Drives.Folder(dir))
        {
            return ("", "", "That is outside the folders Lightcone uses.");
        }
        return Path.GetDirectoryName(from) == dir ? ("", "", "It is in that folder already.")
            : !Ingest.Writable(dir) ? ("", "", $"Lightcone may not write in {dir}. Settings › Storage shows why and what to do.") : (from, dir, null);
    }

    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;

    // ------------------------------------------------------------------ places

    /// <summary>Every folder Lightcone uses, and every share and disk it can see that none of those are on.</summary>
    private static async Task<List<StoragePlace>> PlacesAsync(ServerContext s, CancellationToken ct)
    {
        var uses = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        void Add(string? path, string use)
        {
            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith('/') || !s.Server.MayBrowse(path))
            {
                return;
            }
            var p = Path.GetFullPath(path).TrimEnd('/');
            if (!uses.TryGetValue(p, out var list))
            {
                uses[p] = list = [];
            }
            if (use.Length > 0 && !list.Contains(use))
            {
                list.Add(use);
            }
        }

        try
        {
            foreach (var l in (await s.Jellyfin.LibrariesAsync(ct)).EnumerateArray())
            {
                if (l.TryGetProperty("CollectionType", out var k) && k.GetString() == "music" || !l.TryGetProperty("Locations", out var locations))
                {
                    continue;
                }
                foreach (var p in locations.EnumerateArray())
                {
                    Add(p.GetString(), l.GetProperty("Name").GetString() ?? "Library");
                }
            }
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            AppLog.Warn($"storage: libraries: {e.Message}");
        }
        Add(s.Clips.Settings.Folder, "Game clips");
        foreach (var w in s.Ingest.Settings.Watched)
        {
            Add(w, "Watched folder");
        }
        if (Directory.Exists(s.Server.InboxDir))
        {
            Add(s.Server.InboxDir, "Inbox");
        }
        List<string> mounts = [];
        try
        {
            mounts.AddRange((await s.Helper.CallAsync("mounts.list", null, null, ct))["mounts"]?.AsArray().Select(m => m!["path"]!.GetValue<string>()) ?? []);
        }
        catch (HostHelperException)
        {
        }
        mounts.AddRange(StorageCheck.ReadMounts().Where(m => Worth(m, s.Server.BrowseRoots)).Select(m => m.Target));
        foreach (var m in mounts.Distinct().Where(m => !uses.Keys.Any(u => StorageCheck.Inside(u, m))).ToList())
        {
            Add(m, "");
        }
        return uses.Select(u => new StoragePlace(u.Key, u.Value)).ToList();
    }

    private static readonly HashSet<string> Odd = ["autofs", "overlay", "tmpfs", "devtmpfs", "proc", "sysfs", "squashfs", "nsfs", "ramfs", "fuse.portal", "fuse.gvfsd-fuse", "fuse.lxcfs", "cgroup2", "mqueue"];

    /// <summary>A disk or share of its own, not one of the folders the stack always shares.</summary>
    private static bool Worth(MountPoint m, IReadOnlyList<string> roots) =>
        !Odd.Contains(m.Fs) && roots.Any(r => StorageCheck.Inside(m.Target, r)) && m.Target is not ("/srv" or "/mnt" or "/media");

    /// <summary>Where the file browser starts: the places, and the whole share or disk for those on one.</summary>
    private static List<string> Roots(List<StoragePlace> places)
    {
        var mounts = StorageCheck.ReadMounts();
        var all = places.Select(p => StorageCheck.MountOf(p.Path, mounts) is { } m && m.Target is not ("/" or "/srv" or "/mnt" or "/media") ? m.Target : p.Path).Distinct().ToList();
        return all.Where(a => !all.Any(b => b != a && StorageCheck.Inside(a, b))).Order(StringComparer.Ordinal).ToList();
    }

    // ------------------------------------------------------------------ how much room there is

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task<(long Total, long Free)?>> Asked = new();

    /// <summary>Every disk and share Lightcone uses, once each, with its free space. A NAS that is off doesn't hold it up.</summary>
    internal static async Task<List<StatsDisk>> DisksAsync(ServerContext s, CancellationToken ct)
    {
        var places = await PlacesAsync(s, ct);
        var (origins, _, _) = await OriginsAsync(s, places.Select(p => p.Path), ct);
        var mounts = StorageCheck.ReadMounts();
        var found = await Task.WhenAll(places.Select<StoragePlace, Task<(string Key, StatsDisk Disk, string Folder)>>(async p =>
        {
            var (origin, mount) = (origins.GetValueOrDefault(p.Path), StorageCheck.MountOf(p.Path, mounts));
            if (origin is { Mounted: false })
            {
                return (origin.Target, new StatsDisk(origin.Target, 0, 0, true, p.Uses, false), p.Path);
            }
            var path = mount is { Target: not "/" } ? mount.Target : s.Server.BrowseRoots.FirstOrDefault(r => StorageCheck.Inside(p.Path, r)) ?? p.Path;
            // The same disk can be shared into the container in several places, and one share be mounted twice.
            return await RoomAsync(p.Path) is var (total, free)
                ? (mount is { Network: true } ? mount.Source : $"{total}:{free >> 26}", new StatsDisk(path, total, free, mount?.Network ?? false, p.Uses), p.Path)
                : (path, new StatsDisk(path, 0, 0, mount?.Network ?? false, p.Uses, false), p.Path);
        }));
        return found.GroupBy(f => f.Key).Select(g => g.MinBy(f => f.Disk.Path.Length).Disk with { Uses = g.SelectMany(f => f.Disk.Uses).Distinct().ToList(), Folders = g.Select(f => f.Folder).ToList() })
            .OrderBy(d => d.Path, StringComparer.Ordinal).ToList();
    }

    private static async Task<(long Total, long Free)?> RoomAsync(string path)
    {
        // A share that hangs is asked once, not again with every look at the page.
        var ask = Asked.GetOrAdd(path, p => Task.Factory.StartNew<(long, long)?>(() =>
        {
            try
            {
                return Directory.Exists(p) && new DriveInfo(p) is var d ? (d.TotalSize, d.AvailableFreeSpace) : null;
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
            {
                return null;
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
        if (await Task.WhenAny(ask, Task.Delay(TimeSpan.FromSeconds(4))) != ask)
        {
            return null;
        }
        Asked.TryRemove(new(path, ask));
        return await ask;
    }

    // ------------------------------------------------------------------ the check

    private sealed record Looked(MountPoint? Mount, MountOrigin? Origin, FolderTrial Trial, StorageAdvice Advice);

    private static async Task<object> CheckAsync(ServerContext s, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var places = await PlacesAsync(s, ct);
            var mounts = StorageCheck.ReadMounts();
            var (origins, addresses, helper) = await OriginsAsync(s, places.Select(p => p.Path), ct);
            var looked = await Task.WhenAll(places.Select(async p => (Place: p, Found: await LookAsync(s, p.Path, mounts, origins.GetValueOrDefault(p.Path), addresses, inside: p.Uses.Count > 0))));
            _shut = looked.Where(x => x.Found.Trial.Write > 0).Select(x => x.Place.Path).ToList();
            return _last = new
            {
                at = (DateTimeOffset?)DateTimeOffset.UtcNow,
                helper,
                places = looked.Select(x => Show(x.Place, x.Found)).ToArray(),
            };
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<Looked> LookAsync(ServerContext s, string path, List<MountPoint> mounts, MountOrigin? origin, IReadOnlyList<string> addresses, bool inside = false)
    {
        // A share that isn't connected leaves an empty folder on the system disk: trying that would say all is well.
        var trial = origin is { Mounted: false } ? new FolderTrial(true, -1, -1, -1) : await StorageCheck.TryAsync(path, inside, Patience);
        var mount = StorageCheck.MountOf(path, mounts);
        var advice = StorageCheck.Explain(path, trial, mount, origin, StorageCheck.Me(s.Server.MediaGid, addresses));
        return new Looked(mount, origin, trial, advice);
    }

    /// <summary>Tries a folder for real: what is wrong with it, or null.</summary>
    internal static async Task<string?> TroubleAsync(ServerContext s, string path, CancellationToken ct)
    {
        var (origins, addresses, _) = await OriginsAsync(s, [path], ct);
        var a = (await LookAsync(s, path, StorageCheck.ReadMounts(), origins.GetValueOrDefault(path), addresses)).Advice;
        return a.State is "ok" or "risky" ? null : $"{path}: {a.Title}. {a.Text}";
    }

    private static object Show(StoragePlace p, Looked x)
    {
        var a = x.Advice;
        var there = a.State is not ("offline" or "slow");
        return new
        {
            path = p.Path,
            uses = p.Uses,
            kind = x.Mount?.Smb == true ? "smb" : x.Mount?.Nfs == true ? "nfs" : x.Mount?.Network == true ? "network" : x.Origin is { Mounted: false, By: "lightcone" } ? "network" : "disk",
            source = there && x.Mount?.Network == true ? x.Mount.Source : null,
            share = x.Origin is { By: "lightcone" } o ? o.Name : null,
            free = there ? Ingest.FreeBytes(p.Path) : null,
            read = x.Trial.Read == 0,
            write = x.Trial.Write == 0,
            a.State,
            a.Title,
            a.Text,
            a.Steps,
            a.Guides,
            a.Fix,
        };
    }

    private static async Task<(Dictionary<string, MountOrigin> Origins, IReadOnlyList<string> Addresses, bool Helper)> OriginsAsync(ServerContext s, IEnumerable<string> paths, CancellationToken ct)
    {
        var found = new Dictionary<string, MountOrigin>(StringComparer.Ordinal);
        try
        {
            var r = await s.Helper.CallAsync("storage.origin", new { paths }, null, ct);
            foreach (var (path, o) in r["paths"]!.AsObject())
            {
                found[path] = o.Deserialize<MountOrigin>(Json.Options)!;
            }
            return (found, r["addresses"]?.AsArray().Select(a => a!.GetValue<string>()).ToList() ?? [], true);
        }
        catch (HostHelperException e)
        {
            AppLog.Warn($"storage: {e.Message}");
            return (found, [], false);
        }
    }

    // ------------------------------------------------------------------ the file browser

    /// <param name="Kind">"folder", "file" or "link". Links aren't followed: they can lead anywhere.</param>
    public sealed record FileRow(string Name, string Path, string Kind, long? Size, DateTime? Changed, bool? Read, bool? Write);

    private const int Most = 3000;

    private const string Silent = "The NAS or disk with this folder isn’t answering right now.";

    /// <summary>The path when it's inside one of the places and no link leads to it, else null.</summary>
    internal static string? Locate(string? path, IReadOnlyList<string> roots)
    {
        if (string.IsNullOrEmpty(path) || !path.StartsWith('/') || path.Contains('\0'))
        {
            return null;
        }
        var full = Path.GetFullPath(path).TrimEnd('/');
        if (roots.FirstOrDefault(r => StorageCheck.Inside(full, r)) is not { } root)
        {
            return null;
        }
        for (var at = Path.GetDirectoryName(full); at != null && at.Length > root.Length; at = Path.GetDirectoryName(at))
        {
            if (StorageCheck.IsLink(at))
            {
                return null;
            }
        }
        return full;
    }

    private static object List(string full, IReadOnlyList<string> roots)
    {
        if (!roots.Contains(full) && StorageCheck.IsLink(full))
        {
            throw new DirectoryNotFoundException();
        }
        var shut = _shut.Any(p => StorageCheck.Inside(full, p)) || StorageCheck.MountOf(full, StorageCheck.ReadMounts())?.ReadOnly == true;
        var rows = new List<FileRow>();
        var total = 0;
        foreach (var e in new DirectoryInfo(full).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 }))
        {
            if (++total > Most)
            {
                continue;
            }
            var link = e.LinkTarget != null;
            var folder = !link && e is DirectoryInfo;
            long? size = null;
            DateTime? changed = null;
            try
            {
                size = !link && e is FileInfo f ? f.Length : null;
                changed = e.LastWriteTimeUtc;
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException)
            {
            }
            rows.Add(new FileRow(e.Name, e.FullName, link ? "link" : folder ? "folder" : "file", size, changed,
                link ? null : Ingest.May(e.FullName, folder ? 5 : 4), folder ? !shut && Ingest.May(e.FullName, 3) : null));
        }
        rows = rows.OrderBy(r => r.Kind == "folder" ? 0 : 1).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return new
        {
            path = full,
            parent = roots.Contains(full) ? "" : Path.GetDirectoryName(full),
            free = Ingest.FreeBytes(full),
            read = (bool?)true,
            write = (bool?)(!shut && Ingest.May(full, 3)),
            more = Math.Max(0, total - Most),
            items = rows,
        };
    }

    /// <summary>Null when this may be deleted, else why it may not.</summary>
    private static string? MayGo(string? path, List<StoragePlace> places, List<MountPoint> mounts, out string full)
    {
        full = "";
        if (Drives.Away(path))
        {
            return Silent;
        }
        var roots = Roots(places);
        if (Locate(path, roots) is not { } p)
        {
            return "That is outside the folders Lightcone uses.";
        }
        full = p;
        if (roots.Contains(p) || places.Any(x => StorageCheck.Inside(x.Path, p)))
        {
            return "Lightcone uses this folder itself, or one inside it, so it stays. You can delete what is in it.";
        }
        if (mounts.Any(m => StorageCheck.Inside(m.Target, p)))
        {
            return "Another disk or share is connected inside this folder. Disconnect that first.";
        }
        return new FileInfo(p) is { LinkTarget: null, Exists: false } && !Directory.Exists(p) ? "That isn’t there any more." : null;
    }

    private sealed record Weight(bool Folder, int Files, int Folders, long Size, List<string> Names);

    private static Weight Weigh(string full, CancellationToken ct)
    {
        if (StorageCheck.IsLink(full) || !Directory.Exists(full))
        {
            return new Weight(false, 1, 0, StorageCheck.IsLink(full) ? 0 : new FileInfo(full).Length, [Path.GetFileName(full)]);
        }
        int files = 0, folders = 0;
        long size = 0;
        var names = new List<string>();
        // Links inside count as a file of nothing; neither this nor the delete goes through them.
        var todo = new Stack<string>([full]);
        while (todo.TryPop(out var dir))
        {
            ct.ThrowIfCancellationRequested();
            foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 }))
            {
                if (e is DirectoryInfo && e.LinkTarget == null)
                {
                    folders++;
                    todo.Push(e.FullName);
                    continue;
                }
                files++;
                size += e is FileInfo f && e.LinkTarget == null ? f.Length : 0;
                if (names.Count < 200)
                {
                    names.Add(Path.GetRelativePath(full, e.FullName));
                }
            }
        }
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return new Weight(true, files, folders, size, names);
    }

    private static void Remove(string full, bool folder)
    {
        if (folder)
        {
            Directory.Delete(full, recursive: true);   // takes links away without following them
        }
        else
        {
            File.Delete(full);
        }
    }

    private static string? Warn(ServerContext s, string full)
    {
        if (s.Clips.Settings.Folder is { } clips && StorageCheck.Inside(full, clips))
        {
            return "Game clips are kept here. Deleting a clip on its own page also takes its post and comments away; this only takes the file.";
        }
        return full.Split('/').Contains(Ingest.StagingName) ? "Uploads wait here until they’re sorted. One that is still on its way would break." : null;
    }
}
