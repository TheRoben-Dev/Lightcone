using System.Text.Json;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

public sealed record CheckSetBody(bool? Enabled, List<string>? Languages);
/// <param name="Title">Jellyfin's id of the movie or show.</param>
/// <param name="Files">Some of its files; all when left out.</param>
/// <param name="Group">Only the files with this kind of problem: "file", "sound" or "subs".</param>
public sealed record CheckAskBody(string? Title, List<string>? Files, string? Group, bool Full = false);
public sealed record CheckHideBody(string? Title, string? Group, bool On = true);
public sealed record CheckDropBody(string? Id);

/// <summary>Library check-up for admins: files that don't play, sound and subtitles that are missing. It reports, and changes nothing.</summary>
public static class CheckUpApi
{
    private static readonly string[] Groups = ["file", "sound", "subs"];

    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    public static void Map(WebApplication app, ServerContext s)
    {
        // Without rows it is small enough to ask for every few seconds.
        app.MapGet("/api/admin/checkup", (bool? rows) => Results.Ok(State(s, rows ?? true)));

        app.MapPost("/api/admin/checkup", (CheckSetBody b) =>
        {
            var picked = b.Languages?.Select(Tongues.Two).OfType<string>().Distinct().ToList();
            if (picked is { Count: 0 })
            {
                return Error("Pick at least one language.");
            }
            s.CheckUp.Set(b.Enabled, picked);
            return Results.Ok(State(s));
        });

        app.MapPost("/api/admin/checkup/look", () =>
        {
            s.CheckUp.Look();
            return Results.Ok(State(s));
        });

        app.MapPost("/api/admin/checkup/ask", async (CheckAskBody b, CancellationToken ct) =>
        {
            if (b.Title is not { Length: > 0 })
            {
                return Error("Pick a title.");
            }
            List<CheckFile> files;
            try
            {
                files = await s.CheckUp.TitleAsync(b.Title, ct);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException)
            {
                AppLog.Warn($"checkup: {e.Message}");
                return Error("Jellyfin didn’t answer. Try again in a moment.", 502);
            }
            var wanted = Wanted(s);
            files = files.Where(f => (b.Files is not { Count: > 0 } || b.Files.Contains(f.Id)) && (b.Group == null || Problems(s, f, wanted).Any(p => p.Group == b.Group))).ToList();
            return s.CheckUp.Ask(files, b.Full) == null ? Error("There is no file to check.", 404) : Results.Ok(State(s));
        });

        app.MapPost("/api/admin/checkup/drop", (CheckDropBody b) =>
        {
            s.CheckUp.Drop(b.Id ?? "");
            return Results.Ok(State(s));
        });

        app.MapPost("/api/admin/checkup/hide", (CheckHideBody b) =>
        {
            if (b.Group is not { } group || !Groups.Contains(group) || s.CheckUp.Files is not { } all)
            {
                return Error("Pick a title.");
            }
            var wanted = Wanted(s);
            s.CheckUp.Hide(all.Where(f => f.TitleId == b.Title && Problems(s, f, wanted).Any(p => p.Group == group)), group, b.On);
            return Results.Ok(State(s));
        });
    }

    /// <summary>The languages people here understand: what an admin picked, else what everyone chose for themselves.</summary>
    internal static IReadOnlyList<string> Wanted(ServerContext s)
    {
        if (s.CheckUp.Languages is { Count: > 0 } picked)
        {
            return picked;
        }
        var theirs = s.Households.Loaded.SelectMany(h => h.Host.Settings.SubtitleLanguages.Concat(h.Host.Settings.AudioLanguages)).Select(Tongues.Two).OfType<string>().Distinct().ToList();
        return theirs.Count > 0 ? theirs : ["en"];
    }

    /// <summary>How many files are broken and not hidden.</summary>
    internal static int Broken(ServerContext s) => s.CheckUp.Files?.Count(f => !s.CheckUp.Hidden(f, "file") && s.CheckUp.Of(f)?.Faults.Any(x => CheckUp.IsFile(x.Kind)) == true) ?? 0;

    private static List<CheckFile> Files(ServerContext s, string lightconeId) => Stats.JellyfinKey(lightconeId) is { } key ? s.CheckUp.Files?.Where(f => f.ItemId == key).ToList() ?? [] : [];

    /// <summary>Someone reported this movie or episode: a quick look at its file.</summary>
    internal static void Reported(ServerContext s, string lightconeId) => s.CheckUp.Ask(Files(s, lightconeId), false);

    /// <summary>What the check-up says about a reported movie or episode, for the admin's card. Null when it knows nothing of it.</summary>
    internal static object? Answer(ServerContext s, string lightconeId)
    {
        if (Files(s, lightconeId) is not { Count: > 0 } files)
        {
            return null;
        }
        var wanted = Wanted(s);
        var paths = files.Select(f => f.Path).ToHashSet();
        var seen = files.Select(s.CheckUp.Of).OfType<CheckResult>().ToList();
        return new
        {
            title = files[0].TitleId, files = files.Select(f => f.Id),
            busy = s.CheckUp.Asks.Any(a => a.State is "queued" or "checking" && a.Files.Any(paths.Contains)),
            at = seen.Count > 0 ? seen.Max(r => r.At) : (DateTime?)null,
            full = seen.Count == files.Count && seen.All(r => r.Full != null),
            problems = files.SelectMany(f => Problems(s, f, wanted)).Select(p => p.Text).Distinct(),
        };
    }

    internal sealed record Problem(string Group, string Kind, string Text);

    private static IEnumerable<Problem> Problems(ServerContext s, CheckFile f, IReadOnlyList<string> wanted) => Problems(f, s.CheckUp.Of(f), s.CheckUp.Original(f), wanted);

    internal static List<Problem> Problems(CheckFile f, CheckResult? seen, string? original, IReadOnlyList<string> wanted)
    {
        var all = (seen?.Faults ?? []).Select(x => new Problem(CheckUp.IsFile(x.Kind) ? "file" : "sound", x.Kind, Say(f, x))).ToList();
        // What is in a file that doesn't open isn't worth telling.
        if (!f.Known || all.Any(p => p.Kind is "gone" or "empty" or "locked" or "unreadable" or "nopicture"))
        {
            return all;
        }
        if (f.Sound.Count > 0 && original != null && !f.Sound.Contains(null) && !f.Sound.Contains(original) && !f.Sound.Any(l => wanted.Contains(l!)))
        {
            all.Add(new("sound", "dub", $"The only sound is {List(f.Sound.OfType<string>(), "and")}, and it was made in {Tongues.Name(original)}."));
        }
        if (!f.Subs.Contains(null) && !f.Subs.Any(l => wanted.Contains(l!)))
        {
            all.Add(new("subs", "nosubs", $"No subtitles in {List(wanted, "or")}."));
        }
        return all;
    }

    private static string List(IEnumerable<string> langs, string word)
    {
        var l = langs.Distinct().Select(Tongues.Name).ToList();
        return l.Count < 2 ? l.FirstOrDefault() ?? "" : $"{string.Join(", ", l.SkipLast(1))} {word} {l[^1]}";
    }

    private static string Say(CheckFile f, CheckFault x) => x.Kind switch
    {
        "gone" => "The file isn’t there any more.",
        "empty" => "The file is empty.",
        "locked" => "Lightcone isn’t allowed to read the file. Settings, Storage shows how to fix that.",
        "unreadable" => "The file won’t play. It’s damaged or not a video.",
        "nopicture" => "The file has no picture.",
        "stops" => $"It stops somewhere between {Clock(x.At)} and {Clock(x.To)}, of {Clock(x.Length)}.",
        "damaged" => x.Count > 1 ? $"It breaks up at {x.Count} places, the first around {Clock(x.At)}." : $"It breaks up around {Clock(x.At)}.",
        "drive" => "The drive can’t read all of this file. The drive itself may be failing.",
        "slow" => "The drive takes very long to read this file.",
        "nosound" => "The file has no sound.",
        "soundbad" => "The sound won’t play.",
        "silent" when f.Sound.Count > 1 => f.Sound.ElementAtOrDefault(x.Count) is { } l ? $"Sound track {x.Count + 1} ({Tongues.Name(l)}) is silent." : $"Sound track {x.Count + 1} is silent.",
        "silent" => "The sound track is silent.",
        _ => x.Kind,
    };

    private static string Clock(double? t)
    {
        var s = TimeSpan.FromSeconds(Math.Floor(t ?? 0));
        return s.TotalHours >= 1 ? $"{(int)s.TotalHours}:{s:mm\\:ss}" : $"{s.Minutes}:{s:ss}";
    }

    private static object State(ServerContext s, bool withRows = true)
    {
        var c = s.CheckUp;
        var wanted = Wanted(s);
        var files = c.Files;
        var here = new Dictionary<string, MediaItem>();
        foreach (var i in Cur.Host.Library.All.Where(i => i.Kind is MediaKind.Movie or MediaKind.Show))
        {
            if (Stats.JellyfinKey(i.Id) is { } key)
            {
                here.TryAdd(key, i);
            }
        }
        var rows = (withRows && files != null ? files : []).SelectMany(f => Problems(s, f, wanted).Select(p => (File: f, Problem: p)))
            .GroupBy(x => (x.File.TitleId, x.Problem.Group, Hidden: c.Hidden(x.File, x.Problem.Group)))
            .Select(g =>
            {
                var t = g.First().File;
                var page = here.GetValueOrDefault(t.TitleId);
                var bad = g.GroupBy(x => x.File.Path).ToList();
                return new
                {
                    id = t.TitleId, t.Title, t.Year, kind = t.Show ? "show" : "movie", g.Key.Group, g.Key.Hidden,
                    itemId = page?.Id, poster = SocialApi.Poster(s, page?.PosterUrl), files = bad.Count,
                    // The same words for every episode are said once.
                    text = g.Select(x => x.Problem.Text).Distinct().Count() == 1 ? g.First().Problem.Text : null,
                    items = bad.Select(b => (b.First().File, Text: string.Join(" ", b.Select(x => x.Problem.Text)))).OrderBy(x => x.File.Part, StringComparer.Ordinal).Take(200)
                        .Select(x => new { x.File.Id, x.File.Part, file = Path.GetFileName(x.File.Path), x.Text, at = c.Of(x.File)?.At }),
                };
            })
            .OrderBy(r => Array.IndexOf(Groups, r.Group)).ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        var now = c.Now;
        return new
        {
            c.Enabled, languages = wanted, known = Tongues.All.Select(l => new { l.Id, l.Name }), database = s.Discover.Ready,
            ready = files != null, total = files?.Count ?? 0, seen = files?.Count(f => c.Of(f) != null) ?? 0, c.Waiting, c.Away,
            now = now is { } n ? new { n.File.Title, n.File.Part, n.Full, n.Progress } : null,
            asks = c.Asks.Reverse().Select(a => new { a.Id, a.Title, a.Full, a.State, a.Done, a.Bad, files = a.Files.Count, a.At }),
            rows = withRows ? rows : null,
        };
    }
}

/// <summary>Language codes of two and three letters, and names.</summary>
internal static class Tongues
{
    internal static readonly (string Id, string Name, string Codes)[] All =
    [
        ("en", "English", "eng"), ("sv", "Swedish", "swe"), ("no", "Norwegian", "nor nb nob nn nno"), ("da", "Danish", "dan"), ("fi", "Finnish", "fin"), ("is", "Icelandic", "ice isl"),
        ("de", "German", "ger deu"), ("nl", "Dutch", "dut nld"), ("fr", "French", "fre fra"), ("es", "Spanish", "spa"), ("pt", "Portuguese", "por pob"), ("it", "Italian", "ita"),
        ("pl", "Polish", "pol"), ("cs", "Czech", "cze ces"), ("hu", "Hungarian", "hun"), ("ro", "Romanian", "rum ron"), ("el", "Greek", "gre ell"), ("tr", "Turkish", "tur"),
        ("ru", "Russian", "rus"), ("uk", "Ukrainian", "ukr"), ("ar", "Arabic", "ara"), ("fa", "Persian", "per fas"), ("he", "Hebrew", "heb iw"), ("hi", "Hindi", "hin"),
        ("ja", "Japanese", "jpn"), ("ko", "Korean", "kor"), ("zh", "Chinese", "chi zho cn cmn yue"), ("th", "Thai", "tha"), ("vi", "Vietnamese", "vie"), ("id", "Indonesian", "ind"),
    ];
    private static readonly Dictionary<string, string> ByCode = All.SelectMany(l => l.Codes.Split(' ').Append(l.Id).Select(c => (c, l.Id))).ToDictionary(x => x.c, x => x.Id);

    /// <summary>Two letters when it is a language this knows, the code as it is when not, null for no label.</summary>
    public static string? Two(string? code)
    {
        var c = code?.Trim().ToLowerInvariant().Split('-', '_')[0];
        return c is null or "" or "und" or "unk" or "mis" or "mul" or "zxx" or "xx" ? null : ByCode.GetValueOrDefault(c, c);
    }

    public static string Name(string id) => All.FirstOrDefault(l => l.Id == id).Name ?? id;
}

/// <summary>The check-up's view of the server around it.</summary>
public sealed class CheckWorld(Func<ServerContext> server, Tmdb tmdb) : ICheckWorld
{
    private ServerContext S => server();

    public async Task<bool> BusyAsync(CancellationToken ct)
    {
        var s = S;
        if (s.Households.Loaded.SelectMany(h => h.Streams.Active).Any(x => DateTime.UtcNow - x.LastUsed < TimeSpan.FromMinutes(1)) || s.Shrinker is { Paused: false, Current: not null } || s.Clips.Busy || s.Scenes.Busy)
        {
            return true;
        }
        return (await s.Jellyfin.SessionsAsync(ct)).EnumerateArray().Any(x => x.TryGetProperty("NowPlayingItem", out var n) && n.ValueKind == JsonValueKind.Object);
    }

    public async Task<List<CheckFile>> ListAsync(string? titleId, CancellationToken ct)
    {
        // Jellyfin needs a minute after a start.
        while (titleId == null && !S.Jellyfin.Ready)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
        const string fields = "&Fields=MediaSources,Path,ProviderIds,DateCreated&EnableImages=false&EnableUserData=false";
        var all = new List<JsonElement>();
        if (titleId != null)
        {
            var r = await S.Jellyfin.QueryAsync($"/Items?Ids={Uri.EscapeDataString(titleId)}{fields}", ct);
            all.AddRange(Items(r));
            if (all.Any(i => Str(i, "Type") == "Series"))
            {
                all.AddRange(await PagesAsync($"/Items?ParentId={Uri.EscapeDataString(titleId)}&Recursive=true&IncludeItemTypes=Episode{fields}", ct));
            }
        }
        else
        {
            all = await PagesAsync($"/Items?Recursive=true&IncludeItemTypes=Movie,Series,Episode{fields}", ct);
        }
        return Files(all);
    }

    private async Task<List<JsonElement>> PagesAsync(string query, CancellationToken ct)
    {
        const int size = 300;
        var all = new List<JsonElement>();
        for (var start = 0; ; start += size)
        {
            var page = Items(await S.Jellyfin.QueryAsync($"{query}&SortBy=DateCreated,SortName&SortOrder=Descending&StartIndex={start}&Limit={size}", ct)).ToList();
            all.AddRange(page);
            if (page.Count < size)
            {
                return all;
            }
        }
    }

    /// <summary>Every file once: two episodes can share one, and a film can have several.</summary>
    internal static List<CheckFile> Files(IReadOnlyList<JsonElement> items)
    {
        static string? Tmdb(JsonElement i, string kind) => i.TryGetProperty("ProviderIds", out var p) && Str(p, "Tmdb") is { } id && int.TryParse(id, out _) ? $"{kind}/{id}" : null;
        var shows = items.Where(i => Str(i, "Type") == "Series" && Str(i, "Id") != null).DistinctBy(i => Str(i, "Id")).ToDictionary(i => Str(i, "Id")!);
        var seen = new HashSet<string>();
        var files = new List<CheckFile>();
        foreach (var i in items)
        {
            if (Str(i, "Type") is not ("Movie" or "Episode") || Str(i, "Id") is not { } id || Str(i, "LocationType") == "Virtual" || !i.TryGetProperty("MediaSources", out var sources) || sources.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            var show = Str(i, "Type") == "Episode";
            var of = show ? Str(i, "SeriesId") : id;
            if (of == null)
            {
                continue;
            }
            JsonElement? series = show && shows.TryGetValue(of, out var x) ? x : null;
            foreach (var m in sources.EnumerateArray())
            {
                if (Str(m, "Path") is not { } path || !path.StartsWith('/') || Str(m, "Protocol") is not (null or "File") || !seen.Add(path))
                {
                    continue;
                }
                var streams = m.TryGetProperty("MediaStreams", out var ms) && ms.ValueKind == JsonValueKind.Array ? ms.EnumerateArray().ToList() : [];
                files.Add(new CheckFile(Str(m, "Id") ?? id, id, of, (show ? Str(i, "SeriesName") : Str(i, "Name")) ?? "", Num(series ?? i, "ProductionYear"), show,
                    show ? (Num(i, "ParentIndexNumber"), Num(i, "IndexNumber")) is ({ } s, { } n) ? $"S{s:00}E{n:00} · {Str(i, "Name")}" : Str(i, "Name") : sources.GetArrayLength() > 1 ? Str(m, "Name") : null,
                    path, show ? series is { } y ? Tmdb(y, "tv") : null : Tmdb(i, "movie"),
                    streams.Where(t => Str(t, "Type") == "Audio").Select(t => Tongues.Two(Str(t, "Language"))).ToList(),
                    streams.Where(t => Str(t, "Type") == "Subtitle" && !(t.TryGetProperty("IsForced", out var f) && f.ValueKind == JsonValueKind.True)).Select(t => Tongues.Two(Str(t, "Language"))).ToList(),
                    streams.Any(t => Str(t, "Type") == "Video")));
            }
        }
        return files;
    }

    public async Task<List<string>> RootsAsync(CancellationToken ct) =>
        (await S.Jellyfin.LibrariesAsync(ct)).EnumerateArray()
            .SelectMany(l => l.TryGetProperty("Locations", out var p) && p.ValueKind == JsonValueKind.Array ? p.EnumerateArray().Select(x => x.GetString()).OfType<string>() : []).Distinct().ToList();

    public async Task<string?> OriginalAsync(string id, CancellationToken ct)
    {
        if (!tmdb.Ready)
        {
            return null;
        }
        try
        {
            return Tongues.Two(Tmdb.Str(await tmdb.GetAsync("/3/" + id, TimeSpan.FromDays(30), ct), "original_language")) ?? "";
        }
        catch (TmdbException)
        {
            return null;
        }
    }

    public void Found()
    {
        foreach (var a in S.Accounts.All.Where(a => a.IsAdmin))
        {
            S.Notices.Add(a.Id, "checkup", "checkup");
        }
    }

    private static IEnumerable<JsonElement> Items(JsonElement r) => r.TryGetProperty("Items", out var i) && i.ValueKind == JsonValueKind.Array ? i.EnumerateArray() : [];
    private static string? Str(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static int? Num(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
}
