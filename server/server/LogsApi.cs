using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lightcone.Host;

namespace Lightcone.Web;

/// <param name="Level">"info", "warn" or "error".</param>
/// <param name="From">The part of Jellyfin that wrote it.</param>
/// <param name="More">What follows under it, such as where in the code an error happened.</param>
public sealed record LogEntry(string? Day, string? Time, string Level, string? From, string Text, string? More = null);

/// <summary>The logs of Jellyfin and of Lightcone itself, so nobody needs a terminal for them. Admins only.</summary>
public static partial class LogsApi
{
    private const int Most = 4 * 1024 * 1024;

    // [2027-01-02 14:37:46.614 +00:00] [INF] [12] Emby.Server.X: text, or [14:38:45] [INF] [24] X: text in what Docker keeps
    [GeneratedRegex(@"^\[(?:(\d{4}-\d\d-\d\d) )?(\d\d:\d\d:\d\d)[^\]]*\] \[(\w{3})\] \[\d+\] (?:([\w.`]+): )?(.*)$")]
    private static partial Regex JellyfinLine();

    // 14:37:45.114 INFO text
    [GeneratedRegex(@"^(\d\d:\d\d:\d\d)\.\d+ (INFO|WARN|ERROR) (.*)$")]
    private static partial Regex OwnLine();

    /// <summary>Keys and passwords: people show a log to others.</summary>
    [GeneratedRegex(@"((?:api_?key|token|password|pw)""?\s*[=:]\s*""?)[^&\s""',}\]]+", RegexOptions.IgnoreCase)]
    private static partial Regex Secret();

    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    public static void Map(WebApplication app, ServerContext s)
    {
        // Jellyfin's files, newest first. "" in the next two stands for the newest.
        app.MapGet("/api/admin/logs/files", async (CancellationToken ct) =>
        {
            try
            {
                return Results.Ok((await s.Jellyfin.LogFilesAsync(ct)).Select(f => new { f.Name, f.Size, f.Changed }));
            }
            catch (Exception e) when (Away(e, ct))
            {
                return Results.Ok(Array.Empty<object>());
            }
        });

        app.MapGet("/api/admin/logs/{which}", async (string which, string? file, string? level, string? q, CancellationToken ct) =>
        {
            if (which is not ("jellyfin" or "lightcone"))
            {
                return Results.NotFound();
            }
            var (text, from) = await ReadAsync(s, which, file, ct);
            if (text == null)
            {
                return Error(from, 502);
            }
            var all = Parse(text);
            var hits = all.Where(e => (level != "problems" || e.Level != "info") && (string.IsNullOrWhiteSpace(q) || Has(e, q.Trim()))).ToList();
            return Results.Ok(new { entries = hits.TakeLast(400), total = hits.Count, problems = all.Count(e => e.Level != "info"), from });
        });

        app.MapGet("/api/admin/logs/{which}/download", async (HttpContext ctx, string which, string? file, CancellationToken ct) =>
        {
            if (which is not ("jellyfin" or "lightcone"))
            {
                return Results.NotFound();
            }
            var (text, from) = await ReadAsync(s, which, file, ct);
            ctx.Response.Headers.CacheControl = "no-store";
            return text == null ? Error(from, 502) : Results.File(Encoding.UTF8.GetBytes(text), "text/plain; charset=utf-8", $"{which}-{DateTime.Now:yyyy-MM-dd}.log");
        });
    }

    private static bool Has(LogEntry e, string q) =>
        e.Text.Contains(q, StringComparison.OrdinalIgnoreCase) || e.From?.Contains(q, StringComparison.OrdinalIgnoreCase) == true || e.More?.Contains(q, StringComparison.OrdinalIgnoreCase) == true;

    private static bool Away(Exception e, CancellationToken ct) => e is HttpRequestException or JsonException or IOException || e is OperationCanceledException && !ct.IsCancellationRequested;

    /// <summary>The text and where it is from ("file" or "docker"), or null and why not.</summary>
    private static async Task<(string? Text, string From)> ReadAsync(ServerContext s, string which, string? file, CancellationToken ct)
    {
        if (which == "lightcone")
        {
            return (Scrub(Own()), "file");
        }
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            var files = await s.Jellyfin.LogFilesAsync(cts.Token);
            var name = string.IsNullOrEmpty(file) ? files.FirstOrDefault(f => f.Name.StartsWith("log_", StringComparison.Ordinal))?.Name : files.FirstOrDefault(f => f.Name == file)?.Name;
            return name == null ? (null, "That log isn’t there any more.") : (Scrub(await s.Jellyfin.LogAsync(name, Most, cts.Token)), "file");
        }
        catch (Exception e) when (Away(e, ct))
        {
            // It is down, which is when its log matters most: Docker has it too.
            try
            {
                return (Scrub((await s.Helper.CallAsync("jellyfin.logs", ct: ct))["log"]?.GetValue<string>() ?? ""), "docker");
            }
            catch (HostHelperException h)
            {
                AppLog.Warn($"logs: {e.Message} {h.Message}");
                return (null, "Jellyfin doesn’t answer, so its log can’t be read right now.");
            }
        }
    }

    private static string Own()
    {
        if (AppLog.FilePath is not { } path)
        {
            return "";
        }
        var text = new StringBuilder();
        foreach (var f in new[] { path + ".1", path }.Where(File.Exists))
        {
            using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            fs.Seek(-Math.Min(fs.Length, Most / 2), SeekOrigin.End);
            using var r = new StreamReader(fs);
            text.Append(r.ReadToEnd()).Append('\n');
        }
        return text.ToString();
    }

    internal static string Scrub(string text) => Secret().Replace(text, "$1***");

    internal static List<LogEntry> Parse(string text)
    {
        var all = new List<LogEntry>();
        var more = new StringBuilder();
        void Close()
        {
            if (more.Length > 0 && all.Count > 0)
            {
                all[^1] = all[^1] with { More = more.ToString().TrimEnd() };
            }
            more.Clear();
        }
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (JellyfinLine().Match(line) is { Success: true } j)
            {
                Close();
                all.Add(new LogEntry(j.Groups[1].Success ? j.Groups[1].Value : null, j.Groups[2].Value, j.Groups[3].Value switch { "WRN" => "warn", "ERR" or "FTL" => "error", _ => "info" },
                    j.Groups[4].Success ? j.Groups[4].Value.Split('.')[^1] : null, j.Groups[5].Value));
            }
            else if (OwnLine().Match(line) is { Success: true } o)
            {
                Close();
                all.Add(new LogEntry(null, o.Groups[1].Value, o.Groups[2].Value switch { "WARN" => "warn", "ERROR" => "error", _ => "info" }, null, o.Groups[3].Value));
            }
            else if (line.Trim().Length > 0 && all.Count > 0 && more.Length < 20_000)   // half a line at the start of a long file is left out
            {
                more.Append(line).Append('\n');
            }
        }
        Close();
        return all;
    }
}
