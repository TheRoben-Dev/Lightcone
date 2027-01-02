using System.Text.Json;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <summary>What one person said is wrong, and what their player was doing.</summary>
/// <param name="Position">Where in the title, in seconds; null when it never started.</param>
/// <param name="Mode">How it was played: "direct", "remux", "transcode" or "server".</param>
public sealed record Told(string By, DateTime At, double? Position, string? Note, string? Mode, string? Audio, string? Subtitle, string? Error, string? Device);

/// <param name="ItemId">The movie or episode.</param>
/// <param name="Problem">One of <see cref="Reports.Problems"/>.</param>
/// <param name="Told">Everyone who said so, the latest first.</param>
public sealed record Report(string Id, string ItemId, string Title, string? Poster, string Problem, List<Told> Told);

/// <summary>Problems people ran into while watching (reports.json), until an admin has dealt with them.</summary>
public sealed class Reports
{
    public static readonly string[] Problems = ["sound", "subtitles", "sync", "picture", "broken", "wrong", "other"];
    public const int MaxNote = 500;

    /// <summary>Open ones a person can have at a time.</summary>
    public const int Most = 30;
    private readonly string _file;
    private readonly object _gate = new();
    private readonly List<Report> _all;

    public Reports(string file)
    {
        _file = file;
        try
        {
            _all = File.Exists(file) ? JsonSerializer.Deserialize<List<Report>>(File.ReadAllText(file), Json.Options) ?? [] : [];
        }
        catch (JsonException)
        {
            _all = [];
        }
    }

    public Report? Get(string id)
    {
        lock (_gate)
        {
            return _all.FirstOrDefault(r => r.Id == id);
        }
    }

    /// <summary>
    /// The same problem with the same title is one report, however many people run into it. Someone who says it
    /// again replaces what they said. Null when they have too many open.
    /// </summary>
    public Report? Add(string itemId, string title, string? poster, string problem, Told told)
    {
        lock (_gate)
        {
            var i = _all.FindIndex(r => r.ItemId == itemId && r.Problem == problem);
            if ((i < 0 || _all[i].Told.All(t => t.By != told.By)) && _all.Count(r => r.Told.Any(t => t.By == told.By)) >= Most)
            {
                return null;
            }
            var report = i < 0 ? new Report(Social.NewId(), itemId, title, poster, problem, [told])
                : _all[i] with { Title = title, Poster = poster, Told = [told, .. _all[i].Told.Where(t => t.By != told.By)] };
            if (i < 0)
            {
                _all.Add(report);
            }
            else
            {
                _all[i] = report;
            }
            Save();
            return report;
        }
    }

    /// <summary>Takes it off the list. Null when someone else already did.</summary>
    public Report? Close(string id)
    {
        lock (_gate)
        {
            var r = _all.FirstOrDefault(r => r.Id == id);
            if (r != null)
            {
                _all.Remove(r);
                Save();
            }
            return r;
        }
    }

    public void ForgetAccount(string accountId)
    {
        lock (_gate)
        {
            for (var i = 0; i < _all.Count; i++)
            {
                _all[i] = _all[i] with { Told = _all[i].Told.Where(t => t.By != accountId).ToList() };
            }
            _all.RemoveAll(r => r.Told.Count == 0);
            Save();
        }
    }

    /// <summary>Titles have other ids now (see <see cref="Renamed"/>).</summary>
    public void Rename(IReadOnlyDictionary<string, string> ids)
    {
        lock (_gate)
        {
            if (Renamed.In(_all, ids, Json.Options) is { } next)
            {
                _all.Clear();
                _all.AddRange(next);
                Save();
            }
        }
    }

    private void Save() => Json.Save(_file, _all);
}

public sealed record ReportBody(string? Id, string? Problem, string? Note, double? Position, string? Mode, string? Audio, string? Subtitle, string? Error);

/// <summary>"Something's wrong" in the player. Admins find it under Notifications, with the title and the time in it.</summary>
public static class ReportsApi
{
    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);
    private static string? Cut(string? s, int most = 200) => s?.Trim() is { Length: > 0 } t ? t[..Math.Min(t.Length, most)] : null;

    public static void Map(WebApplication app, ServerContext s)
    {
        app.MapPost("/api/reports", (HttpContext ctx, ReportBody b) =>
        {
            var me = Me(ctx);
            if (b.Problem == null || !Reports.Problems.Contains(b.Problem))
            {
                return Error("Pick what’s wrong.");
            }
            if (b.Id == null || Cur.Host.Library.Find(b.Id) is not { Kind: MediaKind.Movie or MediaKind.Episode } item)
            {
                return Error("That title isn’t in Lightcone any more.", 404);
            }
            var poster = item.Kind == MediaKind.Episode && item.ParentId != null ? Cur.Host.Library.Find(item.ParentId)?.PosterUrl ?? item.PosterUrl : item.PosterUrl;
            var told = new Told(me.Id, DateTime.UtcNow, b.Position is >= 0 and < 1e6 ? b.Position : null, Cut(b.Note, Reports.MaxNote),
                b.Mode is "direct" or "remux" or "transcode" or "server" ? b.Mode : null, Cut(b.Audio), Cut(b.Subtitle), Cut(b.Error), Cut((ctx.Items["device"] as PairedDevice)?.Name));
            if (s.Reports.Add(item.Id, Name(item), poster, b.Problem, told) is not { } report)
            {
                return Error("You have a lot of open reports already. Wait until some are fixed.", 429);
            }
            AppLog.Info($"reports: {me.Username} reported {b.Problem} in {report.Title}{(told.Position is { } at ? " at " + Clock(at) : "")}");
            foreach (var a in s.Accounts.All.Where(a => a.IsAdmin))
            {
                SocialApi.Tell(s, a.Id, "report", report.Id, me.Id, a.Id == me.Id ? null
                    : new PushMessage(Push(b.Problem), $"{me.Name}: {report.Title}{(told.Position is { } p ? ", at " + Clock(p) : "")}{(told.Note == null ? "" : ". " + told.Note)}", "/notifications", "report:" + report.Id), once: true);
            }
            // The server looks at the file itself, so the admin finds its answer beside the report.
            CheckUpApi.Reported(s, item.Id);
            Changed(s);
            return Results.Ok();
        });

        // Fixed: whoever said so hears about it.
        app.MapPost("/api/admin/reports/{id}/fixed", (HttpContext ctx, string id) =>
        {
            if (s.Reports.Close(id) is not { } r)
            {
                return Results.Ok();
            }
            AppLog.Info($"reports: {Me(ctx).Username} fixed {r.Problem} in {r.Title}");
            s.Notices.Drop("report", id);
            foreach (var t in r.Told.Where(t => t.By != Me(ctx).Id && s.Accounts.Get(t.By) != null))
            {
                s.Notices.Add(t.By, "fixed", r.ItemId, title: r.Title, poster: r.Poster);
                SocialApi.Push(s, t.By, new PushMessage("Fixed", $"{r.Title}: what you reported is fixed.", "/item/" + Uri.EscapeDataString(r.ItemId), "report:" + id));
            }
            Changed(s);
            return Results.Ok();
        });

        app.MapDelete("/api/admin/reports/{id}", (string id) =>
        {
            s.Reports.Close(id);
            s.Notices.Drop("report", id);
            Changed(s);
            return Results.Ok();
        });
    }

    /// <summary>Admins who have the site open see it come and go.</summary>
    private static void Changed(ServerContext s)
    {
        foreach (var a in s.Accounts.All.Where(a => a.IsAdmin))
        {
            s.Live.Send(a.Id, "report", _ => new { });
        }
    }

    internal static string Name(MediaItem i) => i.Kind != MediaKind.Episode || i.ParentTitle == null ? i.Title
        : i.Season is { } n && i.Index is { } e ? $"{i.ParentTitle} S{n} E{e}" : $"{i.ParentTitle}: {i.Title}";

    internal static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    private static string Push(string problem) => problem switch
    {
        "sound" => "Problem with the sound",
        "subtitles" => "Problem with the subtitles",
        "sync" => "Out of sync",
        "picture" => "Problem with the picture",
        "broken" => "Something won’t play",
        "wrong" => "Wrong movie or episode",
        _ => "Something’s wrong",
    };

    /// <summary>For the line under Notifications.</summary>
    internal static object Dto(ServerContext s, Report r) => new
    {
        r.Id, r.Problem,
        play = Cur.Host.Library.Find(r.ItemId) is { Playable: true } ? r.ItemId : null,
        check = CheckUpApi.Answer(s, r.ItemId),
        told = r.Told.Take(10).Select(t => new { name = s.Accounts.Get(t.By)?.Name, t.At, t.Position, t.Note, t.Mode, t.Audio, t.Subtitle, t.Error, t.Device }),
    };
}
