using System.Text.Json;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

public sealed record ShrinkPick(string? Id, List<int>? Seasons);
public sealed record ShrinkBody(List<ShrinkPick>? Titles, string? Target, string? Password);
public sealed record ShrinkIds(List<string>? Ids);

/// <summary>Admins make movies and shows smaller instead of deleting them.</summary>
public static class ShrinkApi
{
    public const int MostTitles = 50;
    private static readonly string[] Targets = ["same", "1080", "720"];

    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    /// <summary>One file of a title. An episode's place is its season and number.</summary>
    internal sealed record Entry(string ItemId, string VersionId, string Path, string Name, int? Season, int? Number, ShrinkFacts Facts);

    public static void Map(WebApplication app, ServerContext s)
    {
        app.MapGet("/api/admin/shrink", () => Results.Ok(State(s)));

        // What the picked titles would come down to, per choice. From what Jellyfin knows, so it's quick.
        app.MapPost("/api/admin/shrink/plan", async (ShrinkBody b, CancellationToken ct) =>
        {
            if (b.Titles is not { Count: > 0 and <= MostTitles })
            {
                return Error($"Pick between 1 and {MostTitles} titles.");
            }
            try
            {
                var titles = new List<object>();
                foreach (var t in b.Titles.Where(t => t.Id is { Length: > 0 }))
                {
                    if (await TitleAsync(s, t.Id!, ct) is not { } title)
                    {
                        continue;
                    }
                    titles.Add(new
                    {
                        id = t.Id, title.Name, kind = title.Show ? "show" : "movie",
                        seasons = title.Show ? title.Files.GroupBy(f => f.Season ?? -1).OrderBy(g => g.Key).Select(g => Sum(g.Key, g.ToList())) : null,
                        all = Sum(null, title.Files),
                    });
                }
                return Results.Ok(new { titles });
            }
            catch (Exception e) when (e is HttpRequestException or JsonException)
            {
                AppLog.Warn($"shrink: {e.Message}");
                return Error("Jellyfin didn’t answer. Try again in a moment.", 502);
            }
        });

        app.MapPost("/api/admin/shrink", async (HttpContext ctx, ShrinkBody b, CancellationToken ct) =>
        {
            var me = Me(ctx);
            if (me.PasswordHash.Length == 0 || !AccountStore.VerifySecret(b.Password ?? "", me.PasswordHash))
            {
                return Error("Enter your password to shrink files.", 403);
            }
            if (b.Target is not { } target || !Targets.Contains(target) || b.Titles is not { Count: > 0 and <= MostTitles })
            {
                return Error($"Pick between 1 and {MostTitles} titles.");
            }
            try
            {
                var jobs = new List<ShrinkJob>();
                foreach (var t in b.Titles.Where(t => t.Id is { Length: > 0 }))
                {
                    if (await TitleAsync(s, t.Id!, ct) is not { } title)
                    {
                        continue;
                    }
                    foreach (var f in title.Files.Where(f => t.Seasons is not { Count: > 0 } || t.Seasons.Contains(f.Season ?? -1)))
                    {
                        if (Shrinker.Plan(f.Facts, target) is { Why: null } p)
                        {
                            jobs.Add(new ShrinkJob(Social.NewId(), t.Id!, f.ItemId, f.VersionId, title.Name, title.Show ? Place(f) : null, f.Path, target, me.Id, DateTime.UtcNow, "queued", f.Facts.Size, p.Expected, f.Facts.Duration));
                        }
                    }
                }
                if (jobs.Count == 0)
                {
                    return Error("Nothing here gets enough smaller to be worth it.", 409);
                }
                if (jobs.Any(j => s.Mover.Touches(j.Path)))
                {
                    return Error("Something you picked is being moved to another folder. Shrink it after that.", 409);
                }
                // A folder that can't be written to is better known now than in the middle of the night.
                foreach (var dir in jobs.Select(j => Path.GetDirectoryName(j.Path)!).Distinct())
                {
                    if (await ServerApi.OpenFolderAsync(s, dir, false, "replace", ct) is { } why)
                    {
                        return Error(why, 409);
                    }
                }
                var added = s.Shrinker.Add(jobs);
                AppLog.Info($"shrink: {me.Username} added {added} files ({target})");
                return Results.Ok(State(s));
            }
            catch (Exception e) when (e is HttpRequestException or JsonException)
            {
                AppLog.Warn($"shrink: {e.Message}");
                return Error("Jellyfin didn’t answer. Try again in a moment.", 502);
            }
        });

        app.MapPost("/api/admin/shrink/pause", () => Do(s, () => s.Shrinker.SetPaused(true)));
        app.MapPost("/api/admin/shrink/resume", () => Do(s, () => s.Shrinker.SetPaused(false)));
        app.MapPost("/api/admin/shrink/cancel", (ShrinkIds b) => Do(s, () => s.Shrinker.Cancel(b.Ids)));
        app.MapPost("/api/admin/shrink/clear", () => Do(s, s.Shrinker.Clear));
    }

    private static IResult Do(ServerContext s, Action what)
    {
        what();
        return Results.Ok(State(s));
    }

    private static object State(ServerContext s)
    {
        var x = s.Shrinker;
        var now = x.Current;
        return new
        {
            x.Paused, steppedAside = x.SteppedAside, slow = x.Encoder == "cpu", x.Freed, left = x.QueueLeft,
            jobs = x.Jobs.Select(j => new
            {
                j.Id, j.TitleId, j.Title, j.Part, j.Target, j.State, j.Before, j.Expected, j.After, j.Error, j.Ended,
                progress = now?.Id == j.Id ? now?.Progress : null, left = now?.Id == j.Id ? now?.Left : null,
            }),
        };
    }

    private static string Place(Entry f) => (f.Season, f.Number) is ({ } s, { } n) ? $"S{s:00}E{n:00} · {f.Name}" : f.Name;

    /// <summary>A choice's total: files it doesn't suit keep their size.</summary>
    private static object Sum(int? season, IReadOnlyList<Entry> files) => new
    {
        season, files = files.Count, size = files.Sum(f => f.Facts.Size),
        options = Targets.ToDictionary(t => t, t =>
        {
            var plans = files.Select(f => (f, p: Shrinker.Plan(f.Facts, t))).ToList();
            return new
            {
                size = plans.Sum(x => x.p.Why == null ? x.p.Expected : x.f.Facts.Size),
                files = plans.Count(x => x.p.Why == null),
                left = plans.Where(x => x.p.Why != null).GroupBy(x => x.p.Why!).OrderByDescending(g => g.Count()).Select(g => new { why = g.Key, files = g.Count() }),
            };
        }),
        linked = Linked(files),
        hdr = files.Count(f => f.Facts.DvProfile != null && f.Facts.DvProfile != 5),
        sound = files.Count(f => f.Facts.Sound.Any(a => Shrinker.NewBitrate(a) != null)),
    };

    private static async Task<(string Name, bool Show, List<Entry> Files)?> TitleAsync(ServerContext s, string id, CancellationToken ct)
    {
        const string fields = "&Fields=MediaSources,Path&EnableImages=false&EnableUserData=false";
        var ids = await s.Space.IdsAsync(id, ct);
        var r = await s.Jellyfin.QueryAsync($"/Items?Ids={string.Join(',', ids.Select(Uri.EscapeDataString))}{fields}", ct);
        if (!r.TryGetProperty("Items", out var found) || found.EnumerateArray().ToList() is not { Count: > 0 } titles)
        {
            return null;
        }
        var title = titles.FirstOrDefault(t => Str(t, "Id") == id) is { ValueKind: JsonValueKind.Object } main ? main : titles[0];
        var show = Str(title, "Type") == "Series";
        var items = titles;
        if (show)
        {
            items = [];
            foreach (var t in ids)
            {
                items.AddRange((await s.Jellyfin.QueryAsync($"/Items?ParentId={Uri.EscapeDataString(t)}&Recursive=true&IncludeItemTypes=Episode&SortBy=ParentIndexNumber,IndexNumber{fields}", ct)).GetProperty("Items").EnumerateArray());
            }
        }
        var files = Files(items);
        var once = (await Task.Run(() => FileLook.Once(files.Select(f => f.Path).ToList()), ct)).ToHashSet();   // no file twice
        return (Str(title, "Name") ?? "", show, files.Where(f => once.Contains(f.Path)).ToList());
    }

    /// <summary>Every file of these items once: two episodes can share one, and a film can have several.</summary>
    internal static List<Entry> Files(IEnumerable<JsonElement> items)
    {
        var seen = new HashSet<string>();
        var all = new List<Entry>();
        foreach (var i in items)
        {
            if (Str(i, "Id") is not { } id || !i.TryGetProperty("MediaSources", out var sources) || sources.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            foreach (var m in sources.EnumerateArray())
            {
                if (Str(m, "Path") is { } path && path.StartsWith('/') && Str(m, "Protocol") is null or "File" && seen.Add(path!))
                {
                    all.Add(new Entry(id, Str(m, "Id") ?? id, path!, Str(i, "Name") ?? "", (int?)Num(i, "ParentIndexNumber"), (int?)Num(i, "IndexNumber"), Facts(m, path!)));
                }
            }
        }
        return all;
    }

    /// <summary>The file's own size: Jellyfin's can be a minute old.</summary>
    private static long? SizeOf(string path)
    {
        try
        {
            return !Drives.Away(path) && new FileInfo(path) is { Exists: true } f ? f.Length : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static ShrinkFacts Facts(JsonElement m, string path)
    {
        var streams = m.TryGetProperty("MediaStreams", out var ms) && ms.ValueKind == JsonValueKind.Array ? ms.EnumerateArray().ToList() : [];
        var v = streams.FirstOrDefault(x => Str(x, "Type") == "Video");
        return new ShrinkFacts(Shrinker.Fits(path) ? Str(m, "Container") ?? Path.GetExtension(path) : "", SizeOf(path) ?? (long)(Num(m, "Size") ?? 0), (Num(m, "RunTimeTicks") ?? 0) / 1e7,
            Str(v, "Codec") ?? "", (int)(Num(v, "Width") ?? 0), (int)(Num(v, "Height") ?? 0), Num(v, "RealFrameRate") ?? Num(v, "AverageFrameRate") ?? 0, Num(v, "BitDepth") > 8,
            Str(v, "ColorTransfer"), false, (int?)Num(v, "DvProfile"), (int?)Num(v, "DvBlSignalCompatibilityId"),
            streams.Where(x => Str(x, "Type") == "Audio" && !(x.TryGetProperty("IsExternal", out var e) && e.ValueKind == JsonValueKind.True))
                .Select(x => new ShrinkSound((int)(Num(x, "Index") ?? 0), Str(x, "Codec") ?? "", (int)(Num(x, "Channels") ?? 2), (long)(Num(x, "BitRate") ?? 0))).ToList());
    }

    /// <summary>Files with another name for the same data somewhere: replacing those frees nothing.</summary>
    private static int Linked(IReadOnlyList<Entry> files)
    {
        var n = 0;
        foreach (var some in files.Select(f => f.Path).Chunk(200))
        {
            var psi = new System.Diagnostics.ProcessStartInfo("stat") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in (string[])["-c", "%h", "--", .. some])
            {
                psi.ArgumentList.Add(a);
            }
            try
            {
                using var p = System.Diagnostics.Process.Start(psi)!;
                _ = p.StandardError.ReadToEndAsync();
                n += p.StandardOutput.ReadToEnd().Split('\n').Count(l => int.TryParse(l, out var links) && links > 1);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return 0;
            }
        }
        return n;
    }

    private static string? Str(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static double? Num(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}

/// <summary>The space saver's view of the server around it.</summary>
public sealed class ShrinkWorld(Func<ServerContext> server) : IShrinkWorld
{
    private ServerContext S => server();

    private async Task<List<JsonElement>> SessionsAsync(CancellationToken ct) =>
        (await S.Jellyfin.SessionsAsync(ct)).EnumerateArray().Where(x => x.TryGetProperty("NowPlayingItem", out var n) && n.ValueKind == JsonValueKind.Object).ToList();

    private IEnumerable<Streams.Session> Streams(TimeSpan within) => S.Households.Loaded.SelectMany(h => h.Streams.Active).Where(x => DateTime.UtcNow - x.LastUsed < within);

    public async Task<bool> WatchedAsync(ShrinkJob job, CancellationToken ct)
    {
        bool It(string? id) => id != null && (id == job.ItemId || id == job.VersionId);
        return Streams(TimeSpan.FromMinutes(5)).Any(x => It(Stats.JellyfinKey(x.ItemId)))
            || (await SessionsAsync(ct)).Any(x => x.GetProperty("NowPlayingItem").TryGetProperty("Id", out var id) && It(id.GetString()));
    }

    public async Task<bool> LiveAsync(CancellationToken ct) =>
        Streams(TimeSpan.FromMinutes(1)).Any(x => x is { VideoDirect: false } or { Mode: "server" })
        || S.Jellyfin.Ready && (await SessionsAsync(ct)).Any(x => x.TryGetProperty("TranscodingInfo", out var t) && t.ValueKind == JsonValueKind.Object && t.TryGetProperty("IsVideoDirect", out var d) && d.ValueKind == JsonValueKind.False);

    public Task<string?> OpenFolderAsync(string dir, CancellationToken ct) => ServerApi.OpenFolderAsync(S, dir, false, "replace", ct);

    public void Own(string file) => S.Ingest.Own(file);

    public async Task SwappedAsync(ShrinkJob job)
    {
        foreach (var h in S.Households.Loaded)
        {
            h.Streams.Forget(x => Stats.JellyfinKey(x) is { } id && (id == job.ItemId || id == job.VersionId));
        }
        foreach (var id in new[] { job.ItemId, job.VersionId }.Distinct())
        {
            await S.Jellyfin.RefreshItemAsync(id, false, CancellationToken.None);
        }
        // A refresh reads the new tracks but not always the new size; this does, after Jellyfin's own minute of waiting.
        await S.Jellyfin.MediaUpdatedAsync([job.Path], CancellationToken.None);
        _ = Task.Run(async () =>
        {
            foreach (var wait in new[] { 6, 84 })
            {
                await Task.Delay(TimeSpan.FromSeconds(wait));
                S.Space.Stale();
                S.Households.RefreshAll();
            }
        });
    }
}
