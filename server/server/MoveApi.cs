using System.Text.Json;
using System.Text.Json.Nodes;
using Lightcone.Host;

namespace Lightcone.Web;

/// <param name="To">The library folder for the movies and the one for the shows among them.</param>
public sealed record MoveBody(List<string>? Titles, Dictionary<string, string>? To);
public sealed record MoveFilesBody(string? Path, string? To);
public sealed record MoveIds(List<string>? Ids);

/// <summary>Admins move titles to another library folder, and files and folders from Settings › Files.</summary>
public static class MoveApi
{
    public const int MostTitles = 200;

    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    public static void Map(WebApplication app, ServerContext s)
    {
        app.MapGet("/api/admin/moves", () => Results.Ok(State(s)));

        app.MapPost("/api/admin/moves/plan", async (MoveBody b, CancellationToken ct) =>
        {
            if (b.Titles is not { Count: > 0 and <= MostTitles })
            {
                return Error($"Pick between 1 and {MostTitles} titles.");
            }
            try
            {
                var shelf = await ShelfAsync(s, ct);
                var titles = new List<object>();
                foreach (var id in b.Titles.Distinct())
                {
                    if (await TitleAsync(s, shelf, id, ct) is { } t)
                    {
                        titles.Add(new { t.Id, t.Name, kind = t.Show ? "show" : "movie", from = t.Roots, t.Size, t.Files, t.Why });
                    }
                }
                return Results.Ok(new
                {
                    titles,
                    places = (await s.Ingest.DestinationsAsync(ct)).Select(d => new { kind = d.Type == "tvshows" ? "show" : "movie", d.Path, d.Free, d.Total, d.Network, d.Writable }),
                });
            }
            catch (Exception e) when (e is HttpRequestException or JsonException)
            {
                return Error("Jellyfin didn’t answer. Try again in a moment.", 502);
            }
        });

        app.MapPost("/api/admin/moves", async (HttpContext ctx, MoveBody b, CancellationToken ct) =>
        {
            if (b.Titles is not { Count: > 0 and <= MostTitles } || b.To == null)
            {
                return Error($"Pick between 1 and {MostTitles} titles, and where they go.");
            }
            try
            {
                var shelf = await ShelfAsync(s, ct);
                var places = await s.Ingest.DestinationsAsync(ct);
                var jobs = new List<MoveJob>();
                var no = new List<string>();
                foreach (var id in b.Titles.Distinct())
                {
                    if (await TitleAsync(s, shelf, id, ct) is not { } t)
                    {
                        no.Add("One of the titles isn’t on the server any more.");
                        continue;
                    }
                    if (places.FirstOrDefault(p => p.Type == (t.Show ? "tvshows" : "movies") && p.Path.TrimEnd('/') == b.To.GetValueOrDefault(t.Show ? "show" : "movie")?.TrimEnd('/')) is not { } place)
                    {
                        return Error(t.Show ? "Pick a folder for the shows." : "Pick a folder for the movies.");
                    }
                    if (!place.Writable)
                    {
                        return Error($"Lightcone may not write in {place.Path}. Settings › Storage shows why and what to do.", 409);
                    }
                    var root = place.Path.TrimEnd('/');
                    if (t.Why != null)
                    {
                        no.Add($"{t.Name}: {t.Why}");
                        continue;
                    }
                    var trees = t.Parts.Where(x => x.Root != root).Select(x => new MoveTree(x.From, Path.Combine(root, Path.GetRelativePath(x.Root, x.From)))).ToList();
                    if (trees.Count == 0)
                    {
                        continue;   // it is there already
                    }
                    if (Bad(s, trees) is { } bad)
                    {
                        no.Add($"{t.Name}: {bad}");
                        continue;
                    }
                    jobs.Add(Job(t.Id, t.Name, t.Show, trees, root, Me(ctx).Id, t.Size, t.Files));
                }
                if (jobs.Count == 0)
                {
                    return Error(no.FirstOrDefault() ?? "Everything you picked is in that folder already.", 409);
                }
                foreach (var g in jobs.GroupBy(j => j.Root))
                {
                    if (Room(g.Key, g.SelectMany(j => j.Trees).Select(t => t.From), g.Sum(j => j.Size)) is { } full)
                    {
                        return Error(full, 409);
                    }
                }
                s.Mover.Add(jobs);
                AppLog.Info($"move: {Me(ctx).Username} asked for {jobs.Count} titles");
                return Results.Ok(new { state = State(s), left = no });
            }
            catch (Exception e) when (e is HttpRequestException or JsonException)
            {
                return Error("Jellyfin didn’t answer. Try again in a moment.", 502);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Error($"Not everything can be read: {e.Message}", 409);
            }
        });

        // What would happen, for the folder picker: why not, and what to know before.
        app.MapPost("/api/admin/moves/files/plan", async (MoveFilesBody b, CancellationToken ct) =>
        {
            var (from, to, no) = await StorageApi.MayMoveAsync(s, b.Path, b.To, ct);
            if (no == null)
            {
                no = Bad(s, [new(from, Path.Combine(to, Path.GetFileName(from)))]);
            }
            string? warn = null;
            if (no == null)
            {
                try
                {
                    var libraries = (await s.Jellyfin.LibrariesAsync(ct)).EnumerateArray().Where(l => l.TryGetProperty("Locations", out _)).Select(l => (Type: MoveWorld.Str(l, "CollectionType"),
                        Roots: l.GetProperty("Locations").EnumerateArray().Select(x => x.GetString()?.TrimEnd('/') ?? "/").ToList())).ToList();
                    string? Kind(string p) => libraries.SelectMany(l => l.Roots.Where(r => StorageCheck.Inside(p, r)).Select(r => (l.Type, r))).OrderByDescending(x => x.r.Length).Select(x => x.Type ?? "").FirstOrDefault();
                    warn = (Kind(from), Kind(to)) switch
                    {
                        (null, _) => null,
                        (_, null) => "None of your libraries look in that folder, so what’s in this disappears from Lightcone.",
                        ("movies", "tvshows") => "That folder is for TV shows, and this one is for movies.",
                        ("tvshows", "movies") => "That folder is for movies, and this one is for TV shows.",
                        _ => null,
                    };
                }
                catch (Exception e) when (e is HttpRequestException or JsonException)
                {
                }
            }
            return Results.Ok(new { no, warn });
        });

        // A file or folder from Settings › Files.
        app.MapPost("/api/admin/moves/files", async (HttpContext ctx, MoveFilesBody b, CancellationToken ct) =>
        {
            if (await StorageApi.MayMoveAsync(s, b.Path, b.To, ct) is var (from, to, no) && no != null)
            {
                return Error(no, 409);
            }
            try
            {
                List<MoveTree> trees = [new(from, Path.Combine(to, Path.GetFileName(from)))];
                if (Bad(s, trees) is { } bad)
                {
                    return Error(bad, 409);
                }
                var (files, _) = await Task.Run(() => Mover.List(trees), ct);
                var size = files.Sum(f => f.Size);
                if (Room(to, [from], size) is { } full)
                {
                    return Error(full, 409);
                }
                s.Mover.Add([Job(null, Path.GetFileName(from), false, trees, to, Me(ctx).Id, size, files.Count)]);
                AppLog.Info($"move: {Me(ctx).Username} asked for {from} to {to}");
                return Results.Ok(new { state = State(s) });
            }
            catch (MoveFailed e)
            {
                return Error(e.Message, 409);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Error($"Not everything in there can be read, so it can’t be moved: {e.Message}", 409);
            }
        });

        app.MapPost("/api/admin/moves/cancel", (MoveIds b) => Do(s, () => s.Mover.Cancel(b.Ids)));
        app.MapPost("/api/admin/moves/retry", (MoveIds b) => Do(s, () => b.Ids?.ForEach(s.Mover.Retry)));
        app.MapPost("/api/admin/moves/clear", () => Do(s, s.Mover.Clear));
    }

    private static MoveJob Job(string? id, string name, bool show, List<MoveTree> trees, string root, string by, long size, int files) =>
        new(Social.NewId(), id, name, show, trees, root, by, DateTime.UtcNow, "queued", size, files)
        {
            Drives = Mover.DrivesOf(trees.Select(t => Path.GetDirectoryName(t.From)!).Append(root)),
        };

    private static IResult Do(ServerContext s, Action what)
    {
        what();
        return Results.Ok(State(s));
    }

    private static object State(ServerContext s)
    {
        var now = s.Mover.Current;
        return new
        {
            steppedAside = s.Mover.SteppedAside,
            scan = MoveWorld.Scan is { } look ? new { what = look.What, percent = look.Percent } : null,
            jobs = s.Mover.Jobs.Select(j => new
            {
                j.Id, j.TitleId, j.Title, j.State, j.Size, j.Files, j.Error, j.Note, j.Ended, j.MayCancel,
                from = Path.GetDirectoryName(j.Trees[0].From), to = j.Root,
                done = j.State is "done" or "settling" or "removing" ? j.Size : now is { } n && n.Id == j.Id ? Math.Min(n.Done, j.Size) : j.Ready.Sum(f => f.Size), left = now is { } m && m.Id == j.Id ? m.Left : null,
            }),
        };
    }

    /// <summary>Why this can't move there; null when it can.</summary>
    private static string? Bad(ServerContext s, List<MoveTree> trees)
    {
        if (trees.GroupBy(t => t.To).FirstOrDefault(g => g.Count() > 1) is { } two)
        {
            return $"It is in more than one folder ({string.Join(", ", two.Select(t => Path.GetDirectoryName(t.From)))}), with the same name in each. Move them one at a time in Settings › Files.";
        }
        foreach (var t in trees)
        {
            if (StorageCheck.Inside(t.To, t.From))
            {
                return "A folder can’t go inside itself.";
            }
            if (Path.Exists(t.To))
            {
                return $"There’s already something called {Path.GetFileName(t.To)} in {Path.GetDirectoryName(t.To)}.";
            }
            if (s.Mover.Touches(t.From) || s.Mover.Touches(t.To))
            {
                return "It’s being moved already.";
            }
            if (s.Shrinker.Jobs.Any(j => j.Open && StorageCheck.Inside(j.Path, t.From)))
            {
                return "It’s being shrunk. Wait for that, or stop it under Free up space.";
            }
        }
        return null;
    }

    /// <summary>On the same disk nothing is copied, so that needs no room.</summary>
    private static string? Room(string to, IEnumerable<string> from, long size)
    {
        var drives = Mover.DrivesOf(from.Append(to));
        return drives.Values.Distinct().Count() > 1 && Ingest.FreeBytes(to) is { } free && free < size ? $"There isn’t enough room: this needs {Ingest.Gb(size)}, and {to} has {Ingest.Gb(free)} free." : null;
    }

    // ------------------------------------------------------------------ what belongs to a title

    /// <param name="Roots">Every library folder.</param>
    /// <param name="Movies">Every movie file Jellyfin knows, to tell a movie with a folder of its own from one among others.</param>
    private sealed record Shelf(List<string> Roots, List<string> Movies);

    /// <param name="Parts">What has to move, and the library folder it is in now.</param>
    private sealed record Title(string Id, string Name, bool Show, List<(string From, string Root)> Parts, long Size, int Files, string? Why)
    {
        public IEnumerable<string> Roots => Parts.Select(p => p.Root).Distinct();
    }

    private static async Task<Shelf> ShelfAsync(ServerContext s, CancellationToken ct)
    {
        var roots = (await s.Jellyfin.LibrariesAsync(ct)).EnumerateArray().Where(l => l.TryGetProperty("Locations", out _))
            .SelectMany(l => l.GetProperty("Locations").EnumerateArray()).Select(x => x.GetString()?.TrimEnd('/') ?? "").Where(x => x.StartsWith('/')).Distinct().ToList();
        var movies = (await MoveWorld.PagesAsync(s, "/Items?Recursive=true&IncludeItemTypes=Movie&Fields=Path&EnableImages=false&EnableUserData=false", ct)).Select(i => MoveWorld.Str(i, "Path")).OfType<string>().ToList();
        return new Shelf(roots, movies);
    }

    private static async Task<Title?> TitleAsync(ServerContext s, Shelf shelf, string id, CancellationToken ct)
    {
        var r = await s.Jellyfin.QueryAsync($"/Items?Ids={string.Join(',', (await s.Space.IdsAsync(id, ct)).Select(Uri.EscapeDataString))}&Fields=MediaSources,Path&EnableImages=false&EnableUserData=false", ct);
        if (!r.TryGetProperty("Items", out var got) || got.EnumerateArray().ToList() is not { Count: > 0 } found)
        {
            return null;
        }
        var item = found.FirstOrDefault(i => MoveWorld.Str(i, "Id") == id) is { ValueKind: JsonValueKind.Object } main ? main : found[0];
        var (show, name) = (MoveWorld.Str(item, "Type") == "Series", MoveWorld.Str(item, "Name") ?? "");
        var paths = show ? found.Select(i => MoveWorld.Str(i, "Path")).ToList() : found.SelectMany(MoveWorld.Sources).Select(m => (string?)m.Path).Distinct().ToList();
        try
        {
            var (parts, why) = Parts(await Task.Run(() => FileLook.Once(paths.OfType<string>().ToList()), ct), show, shelf.Roots, shelf.Movies);
            if (why != null)
            {
                return new Title(id, name, show, parts, 0, 0, why);
            }
            var (files, _) = await Task.Run(() => Mover.List(parts.Select(p => new MoveTree(p.From, "")).ToList()), ct);
            return new Title(id, name, show, parts, files.Sum(f => f.Size), files.Count, null);
        }
        catch (Exception e) when (e is MoveFailed or IOException or UnauthorizedAccessException)
        {
            return new Title(id, name, show, [], 0, 0, e is MoveFailed ? e.Message : "Not everything that belongs to it can be read.");
        }
    }

    private static readonly HashSet<string> Video = new([".mkv", ".mp4", ".m4v", ".avi", ".mov", ".ts", ".m2ts", ".webm", ".wmv", ".mpg", ".mpeg", ".iso", ".vob", ".flv"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The files and folders that go along: a show's folder, a movie's own folder with all that is in it, or, for a
    /// movie lying among others, its file and the ones named after it.
    /// </summary>
    internal static (List<(string From, string Root)> Parts, string? Why) Parts(IReadOnlyList<string> paths, bool show, IReadOnlyList<string> roots, IReadOnlyList<string> movies)
    {
        var parts = new List<(string, string)>();
        foreach (var path in paths.Select(p => p.TrimEnd('/')))
        {
            if (roots.Where(r => StorageCheck.Inside(path, r)).MaxBy(r => r.Length) is not { } root)
            {
                return ([], "It isn’t in one of the library folders.");
            }
            if (path == root)
            {
                return ([], "It is a whole library folder.");
            }
            // A disc's folder structure is the movie itself.
            var dir = show || Directory.Exists(path) ? path : Path.GetDirectoryName(path)!;
            var own = dir != root && !roots.Any(r => r != root && StorageCheck.Inside(r, dir)) && (show || movies.All(m => !StorageCheck.Inside(m, dir) || paths.Contains(m)));
            if (own)
            {
                parts.Add((dir, root));
                continue;
            }
            if (show || Directory.Exists(path))
            {
                return ([], "Its folder has other titles in it.");
            }
            var stem = Path.GetFileNameWithoutExtension(path);
            parts.AddRange(Directory.EnumerateFiles(dir).Where(f => f == path || Path.GetFileName(f) is var n && n.StartsWith(stem, StringComparison.Ordinal) && n.Length > stem.Length && n[stem.Length] is '.' or '-'
                && (!Video.Contains(Path.GetExtension(n)) || paths.Contains(f))).Select(f => (f, root)));
        }
        parts = parts.Distinct().ToList();
        return (parts.Where(p => !parts.Any(q => q != p && StorageCheck.Inside(p.Item1, q.Item1))).ToList(), null);
    }
}

/// <summary>The mover's view of the server around it.</summary>
public sealed class MoveWorld(Func<ServerContext> server) : IMoveWorld
{
    private ServerContext S => server();

    public async Task<bool> BusyAsync(bool close, CancellationToken ct)
    {
        var within = TimeSpan.FromMinutes(close ? 5 : 1);
        return S.Households.Loaded.SelectMany(h => h.Streams.Active).Any(x => DateTime.UtcNow - x.LastUsed < within)
            || (await S.Jellyfin.SessionsAsync(ct)).EnumerateArray().Any(x => x.TryGetProperty("NowPlayingItem", out var n) && n.ValueKind == JsonValueKind.Object);
    }

    public Task<string?> OpenAsync(MoveTree tree, CancellationToken ct) =>
        Directory.Exists(tree.From) ? ServerApi.OpenFolderAsync(S, tree.From, true, "move", ct) : ServerApi.OpenFolderAsync(S, Path.GetDirectoryName(tree.From)!, false, "move", ct);

    public void Own(string path, bool folder)
    {
        if (folder)
        {
            S.Ingest.OwnDir(path);
        }
        else
        {
            S.Ingest.Own(path);
        }
    }

    // ------------------------------------------------------------------ Jellyfin

    /// <param name="Key">How it is found again in the new place: by its path, or for a season without a folder by its show and number.</param>
    private sealed record Known(string Id, string Type, string? Path, string? Show, int? Number, List<(string Id, string Path)> Sources);

    internal static string? Str(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static List<(string Id, string Path)> Sources(JsonElement item) => item.TryGetProperty("MediaSources", out var all) && all.ValueKind == JsonValueKind.Array
        ? all.EnumerateArray().Where(m => Str(m, "Id") != null && Str(m, "Path")?.StartsWith('/') == true).Select(m => (Str(m, "Id")!, Str(m, "Path")!)).ToList() : [];

    internal static async Task<List<JsonElement>> PagesAsync(ServerContext s, string query, CancellationToken ct)
    {
        const int size = 1000;
        var all = new List<JsonElement>();
        for (var start = 0; ; start += size)
        {
            var page = (await s.Jellyfin.QueryAsync($"{query}&SortBy=DateCreated,SortName&StartIndex={start}&Limit={size}", ct)).GetProperty("Items").EnumerateArray().ToList();
            all.AddRange(page);
            if (page.Count < size)
            {
                return all;
            }
        }
    }

    /// <summary>Where a title's files are; nothing when Jellyfin can't say.</summary>
    internal static async Task<List<string>> PathsAsync(ServerContext s, string id, CancellationToken ct)
    {
        var r = await s.Jellyfin.QueryAsync($"/Items?Ids={Uri.EscapeDataString(id)}&Fields=MediaSources,Path&EnableImages=false&EnableUserData=false", ct);
        return r.TryGetProperty("Items", out var found) && found.GetArrayLength() > 0 ? Sources(found[0]).Select(x => x.Path).Append(Str(found[0], "Path") ?? "").Where(p => p.StartsWith('/')).Distinct().ToList() : [];
    }

    /// <summary>What Jellyfin has in these places.</summary>
    private async Task<List<Known>> InAsync(IReadOnlyList<string> places, CancellationToken ct)
    {
        var all = await PagesAsync(S, "/Items?Recursive=true&IncludeItemTypes=Movie,Series,Season,Episode,Video&Fields=Path&EnableImages=false&EnableUserData=false", ct);
        bool Here(string? path) => path != null && places.Any(p => StorageCheck.Inside(path, p));
        var shows = all.Where(i => Str(i, "Type") == "Series" && Here(Str(i, "Path"))).Select(i => Str(i, "Id")!).ToHashSet();
        var here = all.Where(i => Here(Str(i, "Path")) || Str(i, "Type") == "Season" && Str(i, "Path") == null && shows.Contains(Str(i, "SeriesId") ?? "")).DistinctBy(i => Str(i, "Id")).ToList();
        var sources = new Dictionary<string, List<(string, string)>>();
        foreach (var some in here.Where(i => Str(i, "Type") is "Movie" or "Episode" or "Video").Select(i => Str(i, "Id")!).Chunk(50))
        {
            foreach (var i in (await S.Jellyfin.QueryAsync($"/Items?Ids={string.Join(',', some)}&Fields=MediaSources&EnableImages=false&EnableUserData=false", ct)).GetProperty("Items").EnumerateArray())
            {
                sources[Str(i, "Id")!] = Sources(i);
            }
        }
        return here.Select(i => new Known(Str(i, "Id")!, Str(i, "Type")!, Str(i, "Path"), Str(i, "SeriesId"),
            i.TryGetProperty("IndexNumber", out var n) && n.ValueKind == JsonValueKind.Number ? n.GetInt32() : null, sources.GetValueOrDefault(Str(i, "Id")!) ?? [])).ToList();
    }

    /// <summary>How far Jellyfin is with its scan, 0 to 100, or null when none runs.</summary>
    private async Task<double?> ScanningAsync(CancellationToken ct) =>
        (await S.Jellyfin.TasksAsync(ct)).EnumerateArray().Where(t => Str(t, "Key") == "RefreshLibrary" && Str(t, "State") != "Idle")
            .Select(t => (double?)(t.TryGetProperty("CurrentProgressPercentage", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : 0)).FirstOrDefault();

    /// <summary>What a move is waiting for: "earlier" for a scan that was running already, "scan" for its own, and how far that is.</summary>
    internal static (string What, int Percent)? Scan { get; private set; }

    /// <summary>A scan that gets no further for this long isn't waited for.</summary>
    private static readonly TimeSpan Stuck = TimeSpan.FromMinutes(45);

    private async Task ScannedAsync(string what, CancellationToken ct)
    {
        var (far, since) = (-1d, DateTime.UtcNow);
        try
        {
            while (await ScanningAsync(ct) is { } at)
            {
                Scan = (what, (int)at);
                if (at != far)
                {
                    (far, since) = (at, DateTime.UtcNow);
                }
                else if (DateTime.UtcNow - since > Stuck)
                {
                    await S.Jellyfin.StopScanAsync(ct);
                    throw new MoveFailed($"The library scan was stuck at {at:0}% for {Stuck.TotalMinutes:0} minutes, so Lightcone stopped it and took the copy away again. The original is untouched, and you can try again.");
                }
                await Task.Delay(1000, ct);
            }
        }
        finally
        {
            Scan = null;
        }
    }

    /// <summary>A whole look at the libraries that starts now, and its end.</summary>
    private async Task ScanAsync(CancellationToken ct)
    {
        AppLog.Info(await ScanningAsync(ct) is { } at ? $"move: waiting for a library scan that is at {at:0}%" : "move: asking Jellyfin for a library scan");
        await ScannedAsync("earlier", ct);   // one that is running may have passed by already
        await S.Jellyfin.ScanAllAsync(ct);
        await Task.Delay(1500, ct);
        await ScannedAsync("scan", ct);
        AppLog.Info("move: the library scan is done");
    }

    internal static string Place(IReadOnlyList<MoveTree> trees, string path) =>
        trees.FirstOrDefault(t => StorageCheck.Inside(path, t.From)) is { } t ? t.To + path[t.From.Length..] : path;

    public async Task<Dictionary<string, string>> CarryAsync(MoveJob job, CancellationToken ct)
    {
        var was = await InAsync(job.Trees.Select(t => t.From).ToList(), ct);
        if (was.Count == 0 && job.TitleId == null)
        {
            return [];   // nothing Jellyfin knows
        }
        // Somewhere no library looks, a title disappears from Lightcone; that is what was asked for.
        var roots = (await S.Jellyfin.LibrariesAsync(ct)).EnumerateArray().Where(l => l.TryGetProperty("Locations", out _))
            .SelectMany(l => l.GetProperty("Locations").EnumerateArray()).Select(x => x.GetString()?.TrimEnd('/') ?? "").Where(x => x.StartsWith('/')).ToList();
        var seen = job.Trees.Any(t => roots.Any(r => StorageCheck.Inside(t.To, r)));
        Dictionary<string, string> ids = [];
        List<Known> now = [];
        for (var i = 0; i < (seen ? 4 : 0); i++)
        {
            await ScanAsync(ct);
            now = await InAsync(job.Trees.Select(t => t.To).ToList(), ct);
            ids = Match(was, now, job.Trees);
            if (was.All(w => ids.ContainsKey(w.Id)))
            {
                break;
            }
            await Task.Delay(3000, ct);
        }
        if (job.TitleId != null && was.Where(w => w.Path != null).FirstOrDefault(w => !ids.ContainsKey(w.Id)) is { } missing)
        {
            AppLog.Warn($"move: Jellyfin doesn't show {Place(job.Trees, missing.Path!)}");
            throw new MoveFailed("Jellyfin doesn’t see the title in the new folder, so the copy was taken away again. The original is untouched. Check that folder in Settings › Storage.");
        }
        var pairs = was.Where(w => ids.ContainsKey(w.Id)).ToList();
        foreach (var w in pairs)
        {
            await TellAsync(w, ids[w.Id], ct);
        }
        foreach (var w in pairs.Where(w => w.Sources.Count > 1))
        {
            // Versions an admin put together from different folders are separate movies again.
            var apart = now.Where(n => n.Sources.Any(x => w.Sources.Any(y => Place(job.Trees, y.Path) == x.Path))).Select(n => n.Id).Distinct().ToList();
            if (apart.Count > 1)
            {
                await S.Jellyfin.MergeVersionsAsync(apart, ct);
            }
        }
        await PeopleAsync(ids, ct);
        await CollectionsAsync(ids, ct);
        return ids;
    }

    private static Dictionary<string, string> Match(List<Known> was, List<Known> now, IReadOnlyList<MoveTree> trees)
    {
        var ids = new Dictionary<string, string>();
        var at = now.Where(n => n.Path != null).GroupBy(n => (n.Type, n.Path!)).ToDictionary(g => g.Key, g => g.First().Id);
        var files = now.SelectMany(n => n.Sources).GroupBy(x => x.Path).ToDictionary(g => g.Key, g => g.First().Id);
        foreach (var w in was)
        {
            if (w.Path != null && at.TryGetValue((w.Type, Place(trees, w.Path)), out var id))
            {
                ids[w.Id] = id;
            }
            foreach (var x in w.Sources.Where(x => files.ContainsKey(Place(trees, x.Path))))
            {
                ids.TryAdd(x.Id, files[Place(trees, x.Path)]);
            }
        }
        foreach (var w in was.Where(w => w.Type == "Season" && !ids.ContainsKey(w.Id) && w.Show != null && ids.ContainsKey(w.Show)))
        {
            if (now.FirstOrDefault(n => n.Type == "Season" && n.Show == ids[w.Show!] && n.Number == w.Number) is { } n)
            {
                ids[w.Id] = n.Id;
            }
        }
        return ids.Where(i => i.Key != i.Value).ToDictionary();
    }

    /// <summary>What Jellyfin knows about it: names and texts someone corrected, the match, the day it was added, and its pictures.</summary>
    private async Task TellAsync(Known w, string now, CancellationToken ct)
    {
        if (await S.Jellyfin.ItemAsync(w.Id, ct) is not { } item)
        {
            return;
        }
        item["Id"] = now;
        await S.Jellyfin.SetItemAsync(now, item, ct);
        foreach (var type in w.Type == "Episode" ? ["Primary"] : new[] { "Primary", "Logo", "Thumb", "Banner", "Art", "Disc", "Backdrop" })
        {
            var (have, got) = (await PicturesAsync(w.Id, type, ct), await PicturesAsync(now, type, ct));
            if (have.Count == 0 || have.Count == got.Count && have.Zip(got).All(x => x.First.Data.AsSpan().SequenceEqual(x.Second.Data)))
            {
                continue;
            }
            for (var i = got.Count - 1; i >= 0; i--)
            {
                await S.Jellyfin.RemovePictureAsync(now, type, i, ct);
            }
            foreach (var p in have)
            {
                await S.Jellyfin.UploadImageAsync(now, type, p.Data, p.Type, ct);
            }
        }
    }

    private async Task<List<(byte[] Data, string Type)>> PicturesAsync(string id, string type, CancellationToken ct)
    {
        var all = new List<(byte[], string)>();
        while (all.Count < (type == "Backdrop" ? 10 : 1) && await S.Jellyfin.PictureAsync(id, type, all.Count, ct) is { } p)
        {
            all.Add(p);
        }
        return all;
    }

    /// <summary>Where everyone is in it, what they finished and what they liked.</summary>
    private async Task PeopleAsync(IReadOnlyDictionary<string, string> ids, CancellationToken ct)
    {
        foreach (var user in (await S.Jellyfin.QueryAsync("/Users", ct)).EnumerateArray().Select(u => Str(u, "Id")!).ToList())
        {
            foreach (var some in ids.Keys.Chunk(50))
            {
                var r = await S.Jellyfin.QueryAsync($"/Items?userId={user}&Ids={string.Join(',', some)}&EnableImages=false&EnableUserData=true", ct);
                foreach (var i in r.GetProperty("Items").EnumerateArray())
                {
                    if (Kept(i) is { } data && ids.TryGetValue(Str(i, "Id") ?? "", out var now))
                    {
                        await S.Jellyfin.SetUserDataAsync(user, now, data, ct);
                    }
                }
            }
        }
    }

    /// <summary>Null when there is nothing to keep. A show or season is only watched through its episodes.</summary>
    private static Dictionary<string, object?>? Kept(JsonElement i)
    {
        if (!i.TryGetProperty("UserData", out var d) || d.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        var folder = Str(i, "Type") is "Series" or "Season";
        var data = new Dictionary<string, object?>();
        foreach (var p in d.EnumerateObject().Where(p => p.Name is "Rating" or "IsFavorite" or "Likes" || !folder && p.Name is "PlaybackPositionTicks" or "PlayCount" or "LastPlayedDate" or "Played"))
        {
            if (p.Value.ValueKind is not (JsonValueKind.Null or JsonValueKind.False) && !(p.Value.ValueKind == JsonValueKind.Number && p.Value.GetDouble() == 0))
            {
                data[p.Name] = p.Value.Clone();
            }
        }
        if (data.Count == 0)
        {
            return null;
        }
        foreach (var flag in folder ? ["IsFavorite"] : new[] { "IsFavorite", "Played" })
        {
            data.TryAdd(flag, false);
        }
        return data;
    }

    private async Task CollectionsAsync(IReadOnlyDictionary<string, string> ids, CancellationToken ct)
    {
        // Without a user Jellyfin says every collection is empty.
        var user = (await S.Jellyfin.QueryAsync("/Users", ct)).EnumerateArray().OrderByDescending(u => u.TryGetProperty("Policy", out var p) && p.TryGetProperty("IsAdministrator", out var a) && a.ValueKind == JsonValueKind.True).Select(u => Str(u, "Id")).FirstOrDefault();
        foreach (var c in (await S.Jellyfin.QueryAsync("/Items?Recursive=true&IncludeItemTypes=BoxSet&EnableImages=false&EnableUserData=false", ct)).GetProperty("Items").EnumerateArray().Select(c => Str(c, "Id")!).ToList())
        {
            var inside = (await S.Jellyfin.QueryAsync($"/Items?ParentId={c}&userId={user}&EnableImages=false&EnableUserData=false", ct)).GetProperty("Items").EnumerateArray().Select(i => Str(i, "Id")!).Where(ids.ContainsKey).Select(i => ids[i]).ToList();
            if (inside.Count > 0)
            {
                await S.Jellyfin.AddToCollectionAsync(c, inside, ct);
            }
        }
    }

    public Task LastLookAsync(MoveJob job, CancellationToken ct) => PeopleAsync(job.Ids, ct);

    /// <summary>
    /// Jellyfin takes a library folder with nothing in it for a drive that is off, and keeps showing what was there.
    /// So what left such a folder last is taken off its list by hand. Only what is really gone: Jellyfin deletes files too.
    /// </summary>
    private async Task EmptiedAsync(MoveJob job, CancellationToken ct)
    {
        var off = new List<string>();
        foreach (var old in (await InAsync(job.Trees.Select(t => t.From).ToList(), ct)).OrderBy(o => o.Path?.Length ?? int.MaxValue))
        {
            var dir = Path.GetDirectoryName(old.Path ?? "");
            if (old.Path != null && !off.Any(o => StorageCheck.Inside(old.Path, o)) && job.Ids.ContainsKey(old.Id) && !Path.Exists(old.Path) && (!Directory.Exists(dir) || !Directory.EnumerateFileSystemEntries(dir).Any()))
            {
                try
                {
                    await S.Jellyfin.DeleteItemAsync(old.Id, ct);
                    off.Add(old.Path);   // and everything in it
                }
                catch (HttpRequestException e)
                {
                    AppLog.Info($"move: {old.Path} was off Jellyfin's list already: {e.Message}");
                }
            }
        }
        if (off.Count > 0)
        {
            try
            {
                await ScanAsync(ct);   // or it keeps turning up in lists until the next one
            }
            catch (MoveFailed)
            {
                // The move itself is done.
            }
        }
    }

    public async Task GoneAsync(MoveJob job, CancellationToken ct)
    {
        string Now(string path) => Place(job.Trees, path);
        var s = S;
        var ids = job.Ids;
        foreach (var what in new Action[]
        {
            () => s.Shrinker.Moved(Now, ids), () => s.CheckUp.Moved(Now, ids), () => s.Intros.Moved(Now, ids), () => s.Notices.Rename(ids), () => s.Messages.Rename(ids), () => s.Guesses.Rename(ids), () => s.Social.Rename(ids),
            () => s.Polls.Rename(ids), () => s.Reports.Rename(ids), () => s.Awards.Rename(ids), () => s.Episodes.Rename(ids), () => s.Marks.Rename(ids), () => s.Lists.Rename(ids), () => s.Scenes.Rename(ids),
            () => s.AnimeLists.Rename(ids), () => s.Arranged.Rename(ids),
        })
        {
            try
            {
                what();
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                AppLog.Error($"move: {job.Title}: not everything got its new id: {e.Message}");
            }
        }
        await s.Households.RenameAsync(ids);
        s.Space.Stale();
        await ScanAsync(ct);
        await EmptiedAsync(job, ct);
        await s.Households.RefreshedAsync();
    }
}
