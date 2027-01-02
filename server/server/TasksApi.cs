using System.Text.Json;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>One moment a task starts by itself.</summary>
/// <param name="Type">"daily", "weekly", "interval" or "startup".</param>
/// <param name="At">Minutes after midnight, on the server's clock (daily and weekly).</param>
/// <param name="Day">0 is Sunday (weekly).</param>
/// <param name="Every">Minutes between two starts (interval).</param>
/// <param name="Limit">Minutes after which it is stopped, if it should be.</param>
public sealed record TaskTime(string? Type, int? At = null, int? Day = null, int? Every = null, int? Limit = null);
public sealed record TaskTimesBody(List<TaskTime>? Times);
public sealed record OwnJobBody(bool? Enabled);

/// <summary>What Jellyfin does in the background: see it, start it, stop it, and choose when it runs. And what Lightcone itself is at.</summary>
public static class TasksApi
{
    private const long Minute = TimeSpan.TicksPerMinute;

    /// <param name="Group">"library" or "upkeep".</param>
    /// <param name="Careful">Asked before it is started by hand.</param>
    private sealed record Known(string Name, string About, string Group, string? Careful = null);

    /// <summary>Jellyfin's tasks in our words. What a plugin adds keeps its own.</summary>
    private static readonly Dictionary<string, Known> Names = new()
    {
        ["RefreshLibrary"] = new("Library scan", "Looks for new, changed and removed files in every library.", "library"),
        ["RefreshTrickplayImages"] = new("Seek bar previews", "Makes the small pictures you see while you drag along the seek bar. The first time takes hours.", "library"),
        ["RefreshChapterImages"] = new("Chapter pictures", "Makes a picture for each chapter, in libraries where that is on.", "library"),
        ["RefreshPeople"] = new("Cast and crew", "Brings details and photos of actors and directors up to date.", "library"),
        ["DownloadSubtitles"] = new("Missing subtitles", "Looks online for subtitles that are missing, in libraries set up for it.", "library"),
        ["TaskExtractMediaSegments"] = new("Intro and credits markers", "Collects markers from plugins. It does nothing without such a plugin.", "library"),
        ["KeyframeExtraction"] = new("Keyframes", "Reads where a film can be cut, so that skipping is exact when it is converted. Takes very long on a big library.", "library"),
        ["MoveTrickplayImages"] = new("Move seek bar previews", "Puts previews that were made earlier where the library’s setting wants them.", "library"),
        ["OptimizeDatabaseTask"] = new("Tidy the database", "Packs Jellyfin’s database, which keeps the library quick.", "upkeep"),
        ["DeleteCacheFiles"] = new("Clear the cache", "Deletes old files from the cache. They are made again when needed.", "upkeep"),
        ["DeleteTranscodeFiles"] = new("Clear converted video", "Deletes pieces of converted video that are more than a day old.", "upkeep"),
        ["CleanLogFiles"] = new("Clear old logs", "Deletes log files that are more than a few days old.", "upkeep"),
        ["CleanActivityLog"] = new("Clear the activity list", "Deletes old entries from Jellyfin’s list of who did what.", "upkeep"),
        ["CleanCollectionsAndPlaylists"] = new("Tidy collections", "Takes titles that are gone out of collections.", "upkeep"),
        ["CleanupUserDataTask"] = new("Forget removed titles", "Forgets what everyone watched of titles that have been gone for 90 days or more.", "upkeep",
            "Forget what everyone watched of titles that have been gone for 90 days or more? That can’t be undone."),
        ["PluginUpdates"] = new("Update plugins", "Gets new versions of Jellyfin’s plugins, such as the one for subtitles.", "upkeep"),
    };

    /// <summary>For music, which Lightcone doesn't have.</summary>
    private static readonly HashSet<string> Left = ["AudioNormalization", "DownloadLyrics"];

    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    public static void Map(WebApplication app, ServerContext s)
    {
        app.MapGet("/api/admin/tasks", async (CancellationToken ct) =>
        {
            List<object>? tasks = null;
            try
            {
                tasks = s.Jellyfin.Ready && !s.Restarter.Busy ? List(await s.Jellyfin.TasksAsync(ct)) : null;
            }
            catch (Exception e) when (e is HttpRequestException or JsonException || e is TaskCanceledException && !ct.IsCancellationRequested)
            {
                AppLog.Warn($"tasks: {e.Message}");
            }
            var now = DateTimeOffset.Now;
            return Results.Ok(new { tasks, now = now.ToString("HH:mm"), offset = (int)now.Offset.TotalMinutes, own = OwnJobs.Of(s).Select(Public) });
        });

        app.MapPost("/api/admin/tasks/{id}/run", async (HttpContext ctx, string id, CancellationToken ct) =>
        {
            if (await FindAsync(s, id, ct) is not { } t)
            {
                return Error("Jellyfin doesn’t have that task any more.", 404);
            }
            if (Str(t, "Key") == "RefreshLibrary")
            {
                await ServerApi.ScanAsync(s, ct);
            }
            else
            {
                await s.Jellyfin.StartTaskAsync(id, ct);
            }
            AppLog.Info($"tasks: {Who(ctx)} started {Name(t)}");
            return Results.Ok();
        });

        app.MapDelete("/api/admin/tasks/{id}/run", async (HttpContext ctx, string id, CancellationToken ct) =>
        {
            if (await FindAsync(s, id, ct) is not { } t)
            {
                return Error("Jellyfin doesn’t have that task any more.", 404);
            }
            if (Str(t, "State") != "Idle")
            {
                await s.Jellyfin.StopTaskAsync(id, ct);
                AppLog.Info($"tasks: {Who(ctx)} stopped {Name(t)}");
            }
            return Results.Ok();
        });

        app.MapPut("/api/admin/tasks/{id}/times", async (HttpContext ctx, string id, TaskTimesBody b, CancellationToken ct) =>
        {
            if (Triggers(b.Times ?? [], out var wrong) is not { } triggers)
            {
                return Error(wrong);
            }
            if (await FindAsync(s, id, ct) is not { } t)
            {
                return Error("Jellyfin doesn’t have that task any more.", 404);
            }
            await s.Jellyfin.SetTaskTriggersAsync(id, triggers, ct);
            AppLog.Info($"tasks: {Who(ctx)} changed when {Name(t)} runs");
            return Results.Ok();
        });

        app.MapPost("/api/admin/jobs/{id}", (string id, OwnJobBody b) =>
        {
            if (OwnJobs.Of(s).FirstOrDefault(j => j.Id == id) is not { } job || (b.Enabled == null ? job.Run == null : job.Switch == null))
            {
                return Error("That can’t be changed here.", 404);
            }
            if (b.Enabled is { } on)
            {
                job.Switch!(on);
            }
            else
            {
                job.Run!();
            }
            return Results.Ok();
        });
    }

    private static object Public(OwnJob j) => new { j.Id, j.Name, j.About, j.State, j.Detail, j.Progress, j.Enabled, j.Link, canRun = j.Run != null };

    private static string Who(HttpContext ctx) => ((Account)ctx.Items["account"]!).Username;

    private static async Task<JsonElement?> FindAsync(ServerContext s, string id, CancellationToken ct) =>
        (await s.Jellyfin.TasksAsync(ct)).EnumerateArray().Where(t => Str(t, "Id") == id).Select(t => (JsonElement?)t).FirstOrDefault();

    private static string Name(JsonElement t) => Names.GetValueOrDefault(Str(t, "Key") ?? "")?.Name ?? Str(t, "Name") ?? "a task";

    internal static List<object> List(JsonElement tasks)
    {
        var order = Names.Keys.ToList();
        return tasks.EnumerateArray()
            .Where(t => !Left.Contains(Str(t, "Key") ?? ""))
            .OrderBy(t => order.IndexOf(Str(t, "Key") ?? "") is >= 0 and var i ? i : order.Count).ThenBy(t => Str(t, "Name"))
            .Select(t =>
            {
                var key = Str(t, "Key") ?? "";
                var known = Names.GetValueOrDefault(key);
                var last = t.TryGetProperty("LastExecutionResult", out var l) && l.ValueKind == JsonValueKind.Object ? l : default;
                return (object)new
                {
                    id = Str(t, "Id"),
                    key,
                    name = known?.Name ?? Str(t, "Name"),
                    about = known?.About ?? Str(t, "Description"),
                    group = known?.Group ?? "other",
                    careful = known?.Careful,
                    state = Str(t, "State")?.ToLowerInvariant(),   // idle, running or cancelling
                    progress = t.TryGetProperty("CurrentProgressPercentage", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : (double?)null,
                    last = last.ValueKind != JsonValueKind.Object ? null : new
                    {
                        started = Str(last, "StartTimeUtc"),
                        ended = Str(last, "EndTimeUtc"),
                        result = Str(last, "Status")?.ToLowerInvariant(),   // completed, failed, cancelled or aborted
                        error = Str(last, "ErrorMessage"),
                    },
                    times = t.TryGetProperty("Triggers", out var g) && g.ValueKind == JsonValueKind.Array ? g.EnumerateArray().Select(Time).OfType<TaskTime>().ToList() : [],
                };
            }).ToList();
    }

    internal static TaskTime? Time(JsonElement t)
    {
        int? Minutes(string name) => t.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (int)(v.GetInt64() / Minute) : null;
        var limit = Minutes("MaxRuntimeTicks");
        return Str(t, "Type") switch
        {
            "DailyTrigger" => new TaskTime("daily", At: Minutes("TimeOfDayTicks") ?? 0, Limit: limit),
            "WeeklyTrigger" => new TaskTime("weekly", At: Minutes("TimeOfDayTicks") ?? 0, Day: Enum.TryParse<DayOfWeek>(Str(t, "DayOfWeek"), out var d) ? (int)d : 0, Limit: limit),
            "IntervalTrigger" => new TaskTime("interval", Every: Minutes("IntervalTicks") ?? 0, Limit: limit),
            "StartupTrigger" => new TaskTime("startup", Limit: limit),
            _ => null,
        };
    }

    /// <summary>The same as Jellyfin takes it, or null and what is wrong.</summary>
    internal static List<Dictionary<string, object>>? Triggers(List<TaskTime> times, out string wrong)
    {
        wrong = "";
        var all = new List<Dictionary<string, object>>();
        foreach (var t in times.Distinct())
        {
            var g = new Dictionary<string, object>();
            switch (t.Type)
            {
                case "daily" or "weekly" when t.At is >= 0 and < 24 * 60 && (t.Type == "daily" || t.Day is >= 0 and <= 6):
                    g["Type"] = t.Type == "daily" ? "DailyTrigger" : "WeeklyTrigger";
                    g["TimeOfDayTicks"] = t.At.Value * Minute;
                    if (t.Type == "weekly")
                    {
                        g["DayOfWeek"] = ((DayOfWeek)t.Day!.Value).ToString();
                    }
                    break;
                case "interval" when t.Every is >= 15 and <= 60 * 24 * 60:
                    g["Type"] = "IntervalTrigger";
                    g["IntervalTicks"] = t.Every.Value * Minute;
                    break;
                case "startup":
                    g["Type"] = "StartupTrigger";
                    break;
                default:
                    wrong = "That isn’t a time Jellyfin can use.";
                    return null;
            }
            if (t.Limit is { } limit)
            {
                if (limit is < 5 or > 60 * 24 * 7)
                {
                    wrong = "It can run for 5 minutes to 7 days.";
                    return null;
                }
                g["MaxRuntimeTicks"] = limit * Minute;
            }
            all.Add(g);
        }
        if (all.Count > 12)
        {
            wrong = "That’s too many times.";
            return null;
        }
        return all;
    }

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
