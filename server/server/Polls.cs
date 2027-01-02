using Lightcone.Host.Library;
using System.Text.Json;

namespace Lightcone.Web;

/// <summary>A title someone may clear away: what it takes up, and how much it is watched.</summary>
/// <param name="Id">Jellyfin's id.</param>
/// <param name="People">How many people watched any of it, the ones in the middle of it included.</param>
/// <param name="Folders">The library folders its files are in.</param>
/// <param name="Also">Jellyfin's other ids for it: a show whose seasons are in separate folders is one show to everyone and several to Jellyfin.</param>
/// <param name="Midway">How many of them haven't finished what they started.</param>
public sealed record SpaceTitle(string Id, string Title, int? Year, string Kind, long Size, int Episodes, int People, int Midway, int Plays, DateTime? Last, DateTime? Added, bool Removed = false, List<string>? Folders = null, List<string>? Also = null);

/// <param name="Votes">Per account: the titles they can do without. An empty list keeps everything.</param>
/// <param name="Reminded">Everyone was told that it ends within a day. That happens once, or again when more time moved that day.</param>
public sealed record Poll(string Id, string By, string? Message, DateTime Asked, DateTime? Ends, DateTime? Closed, List<SpaceTitle> Options, Dictionary<string, List<string>> Votes, bool Reminded = false)
{
    public bool IsOpen => Closed == null && (Ends == null || Ends > DateTime.UtcNow);
}

/// <summary>Questions to everyone about what to remove (polls.json). Votes only advise: nothing here deletes anything.</summary>
public sealed class Polls
{
    public const int MostOptions = 12;
    public const int UsualDays = 7;
    private readonly string _file;
    private readonly object _gate = new();
    private readonly List<Poll> _all;

    public Polls(string file)
    {
        _file = file;
        try
        {
            _all = File.Exists(file) ? JsonSerializer.Deserialize<List<Poll>>(File.ReadAllText(file), Json.Options) ?? [] : [];
        }
        catch (JsonException)
        {
            _all = [];
        }
        // Polls used to be able to stay open until someone closed them. Now every poll has an end, and those get a week from today.
        Change(p => p.Closed == null && p.Ends == null, p => p with { Ends = DateTime.UtcNow.AddDays(UsualDays) });
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<Poll> All
    {
        get
        {
            lock (_gate)
            {
                return _all.OrderByDescending(p => p.Asked).ToList();
            }
        }
    }

    /// <summary>Null while another one is still open.</summary>
    public Poll? Ask(string by, string? message, DateTime? ends, IEnumerable<SpaceTitle> options)
    {
        lock (_gate)
        {
            if (_all.Any(p => p.IsOpen))
            {
                return null;
            }
            var poll = new Poll(Social.NewId(), by, message, DateTime.UtcNow, ends ?? DateTime.UtcNow.AddDays(UsualDays), null, options.Take(MostOptions).ToList(), []);
            _all.Add(poll);
            _all.RemoveAll(p => !p.IsOpen && p.Asked < DateTime.UtcNow.AddDays(-365));
            Json.Save(_file, _all);
            return poll;
        }
    }

    public Poll? Vote(string id, string accountId, IReadOnlyCollection<string> titles) =>
        Change(p => p.Id == id && p.IsOpen, p => p with { Votes = new(p.Votes) { [accountId] = p.Options.Where(o => !o.Removed && titles.Contains(o.Id)).Select(o => o.Id).ToList() } });

    /// <summary>More time for a poll that is still open. The reminder moves along with the end.</summary>
    public Poll? Extend(string id, int days) => Change(p => p.Id == id && p.IsOpen, p => p.Ends!.Value.AddDays(days) is var end
        ? p with { Ends = end, Reminded = p.Reminded && end - DateTime.UtcNow <= TimeSpan.FromDays(1) } : p);

    /// <summary>The poll that has a day left, once, for a word to everyone. Not for one that runs a day or less. It is saved before anyone is told, so a restart can't tell them twice.</summary>
    public Poll? LastDay(DateTime now) => Change(
        p => p is { Closed: null, Reminded: false, Ends: { } end } && end > now && end - now <= TimeSpan.FromDays(1) && end - p.Asked > TimeSpan.FromDays(1),
        p => p with { Reminded = true });

    public Poll? Close(string id) => Change(p => p.Id == id && p.Closed == null, p => p with { Closed = p.Ends < DateTime.UtcNow ? p.Ends : DateTime.UtcNow });

    public bool Drop(string id)
    {
        lock (_gate)
        {
            var gone = _all.RemoveAll(p => p.Id == id) > 0;
            if (gone)
            {
                Json.Save(_file, _all);
            }
            return gone;
        }
    }

    /// <summary>The title was deleted from the server.</summary>
    public void Removed(string titleId) => Change(p => p.Options.Any(o => o.Id == titleId && !o.Removed),
        p => p with { Options = p.Options.Select(o => o.Id == titleId ? o with { Removed = true } : o).ToList() });

    public void ForgetAccount(string accountId) => Change(p => p.Votes.ContainsKey(accountId), p => p with { Votes = p.Votes.Where(v => v.Key != accountId).ToDictionary() });

    private Poll? Change(Func<Poll, bool> which, Func<Poll, Poll> how)
    {
        lock (_gate)
        {
            Poll? last = null;
            for (var i = 0; i < _all.Count; i++)
            {
                if (which(_all[i]))
                {
                    last = _all[i] = how(_all[i]);
                }
            }
            if (last != null)
            {
                Json.Save(_file, _all);
            }
            return last;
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
                Json.Save(_file, _all);
            }
        }
    }
}

/// <summary>
/// What every movie and show on this server takes up, and how much everyone here watches it. Asked from
/// Jellyfin in one go and kept for a while: it reads every file's entry and everyone's history.
/// </summary>
public sealed class Space(JellyfinAdmin jellyfin, AccountStore accounts)
{
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(10);
    /// <summary>While a scan adds one file after another, not every look has to count them all.</summary>
    private static readonly TimeSpan Breath = TimeSpan.FromSeconds(15);
    private string _counts = "";
    private readonly SemaphoreSlim _one = new(1, 1);
    private (DateTime At, IReadOnlyDictionary<string, SpaceTitle> Titles)? _last;

    /// <summary>The size of a file that was just replaced, which Jellyfin takes a minute to notice.</summary>
    public Func<string, long?>? Replaced { get; set; }

    /// <summary>What was found last, however old; null before the first time.</summary>
    public IReadOnlyDictionary<string, SpaceTitle>? Known => _last?.Titles;

    public void Stale() => _last = _last is { } l ? (DateTime.MinValue, l.Titles) : null;

    public async Task<IReadOnlyDictionary<string, SpaceTitle>> TitlesAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            // Something added since then is worth looking again for.
            var counts = (await jellyfin.QueryAsync("/Items/Counts", ct)).GetRawText();
            if (_last is { } l && (DateTime.UtcNow - l.At < Keep && counts == _counts || DateTime.UtcNow - l.At < Breath))
            {
                return l.Titles;
            }
            const string what = "Recursive=true&IncludeItemTypes=Movie,Series,Episode&Fields=MediaSources,DateCreated,ProviderIds&EnableImages=false&EnableUserData=false";
            var items = await PagesAsync($"/Items?{what}", ct);
            // Jellyfin answers that one from memory, which can lag behind, and one for a person from its database, which shows a title in two folders once.
            IReadOnlyDictionary<string, string>? same = null;
            if (accounts.All.FirstOrDefault(a => a.IsAdmin && a.JellyfinUserId is { Length: > 0 }) is { } admin)
            {
                var shown = await PagesAsync($"/Items?userId={Uri.EscapeDataString(admin.JellyfinUserId)}&{what}", ct);
                items = items.Concat(shown).DistinctBy(i => Str(i, "Id")).ToList();
                same = Same(items, shown);
            }
            var roots = (await jellyfin.LibrariesAsync(ct)).EnumerateArray().Where(l => l.TryGetProperty("Locations", out _))
                .SelectMany(l => l.GetProperty("Locations").EnumerateArray()).Select(x => x.GetString()?.TrimEnd('/') ?? "").Where(x => x.Length > 0).Distinct().ToList();
            var seen = new List<(string Account, bool Finished, JsonElement Item)>();
            foreach (var a in accounts.All.Where(a => a.JellyfinUserId is { Length: > 0 }))
            {
                var user = $"/Items?userId={Uri.EscapeDataString(a.JellyfinUserId)}&Recursive=true&IncludeItemTypes=Movie,Episode&EnableImages=false&EnableUserData=true&Filters=";
                seen.AddRange((await PagesAsync(user + "IsPlayed", ct)).Select(i => (a.Id, true, i)));
                seen.AddRange((await PagesAsync(user + "IsResumable", ct)).Select(i => (a.Id, false, i)));
            }
            var titles = Count(items, seen, Replaced, roots, await FileLook.AtAsync(items.SelectMany(Sources).Select(m => Str(m, "Path")).OfType<string>(), TimeSpan.FromSeconds(20)), same);
            _counts = counts;
            _last = (DateTime.UtcNow, titles);
            return titles;
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>The title everyone sees, for each one Jellyfin shows as part of it: the same show in another folder.</summary>
    internal static IReadOnlyDictionary<string, string> Same(IReadOnlyList<JsonElement> all, IReadOnlyList<JsonElement> shown)
    {
        static IEnumerable<string> Keys(JsonElement i) => i.TryGetProperty("ProviderIds", out var p) && p.ValueKind == JsonValueKind.Object
            ? p.EnumerateObject().Where(x => x.Name is "Tvdb" or "Tmdb" or "Imdb" && x.Value.ValueKind == JsonValueKind.String && x.Value.GetString() is { Length: > 0 }).Select(x => $"{Str(i, "Type")} {x.Name} {x.Value.GetString()}") : [];
        static bool Title(JsonElement i) => Str(i, "Type") is "Movie" or "Series";
        var seen = shown.Where(Title).Select(i => Str(i, "Id")!).ToHashSet();
        var by = new Dictionary<string, string>();
        foreach (var i in shown.Where(Title))
        {
            foreach (var k in Keys(i))
            {
                by.TryAdd(k, Str(i, "Id")!);
            }
        }
        var same = new Dictionary<string, string>();
        foreach (var i in all.Where(i => Title(i) && !seen.Contains(Str(i, "Id")!)))
        {
            if (Keys(i).Select(k => by.GetValueOrDefault(k)).FirstOrDefault(x => x != null) is { } main)
            {
                same[Str(i, "Id")!] = main;
            }
        }
        return same;
    }

    /// <summary>How far a scan of the libraries is, in percent; null when none is running. Until it ends, titles and episodes can be missing.</summary>
    public async Task<double?> ScanningAsync(CancellationToken ct)
    {
        foreach (var t in (await jellyfin.TasksAsync(ct)).EnumerateArray().Where(t => Str(t, "Key") == "RefreshLibrary" && Str(t, "State") != "Idle"))
        {
            return t.TryGetProperty("CurrentProgressPercentage", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : 0;
        }
        return null;
    }

    /// <summary>All of Jellyfin's ids for a title, the one asked for first.</summary>
    public async Task<List<string>> IdsAsync(string id, CancellationToken ct) => (await TitlesAsync(ct)).GetValueOrDefault(id)?.Also is { } also ? [id, .. also] : [id];

    private static List<JsonElement> Sources(JsonElement i) => i.TryGetProperty("MediaSources", out var ms) && ms.ValueKind == JsonValueKind.Array ? ms.EnumerateArray().ToList() : [];
    private static long Size(JsonElement m) => m.TryGetProperty("Size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var n) ? n : 0;

    private async Task<List<JsonElement>> PagesAsync(string query, CancellationToken ct)
    {
        const int size = 500;
        var all = new List<JsonElement>();
        for (var start = 0; ; start += size)
        {
            var r = await jellyfin.QueryAsync($"{query}&SortBy=SortName&StartIndex={start}&Limit={size}", ct);
            var page = r.TryGetProperty("Items", out var i) && i.ValueKind == JsonValueKind.Array ? i.EnumerateArray().ToList() : [];
            all.AddRange(page);
            if (page.Count < size)
            {
                return all;
            }
        }
    }

    internal static IReadOnlyDictionary<string, SpaceTitle> Count(IReadOnlyList<JsonElement> items, IReadOnlyList<(string Account, bool Finished, JsonElement Item)> seen, Func<string, long?>? replaced = null,
        IReadOnlyList<string>? roots = null, IReadOnlyDictionary<string, FileLook>? looked = null, IReadOnlyDictionary<string, string>? same = null)
    {
        // An episode counts for its show.
        string? Of(JsonElement i) => (Str(i, "Type") == "Episode" ? Str(i, "SeriesId") : Str(i, "Id")) is { } own ? same?.GetValueOrDefault(own) ?? own : null;

        var size = new Dictionary<string, long>();
        var episodes = new Dictionary<string, int>();
        var files = new HashSet<string>();
        var folders = new Dictionary<string, List<string>>();
        FileLook? Look(JsonElement m) => Str(m, "Path") is { } p ? looked?.GetValueOrDefault(p) : null;
        // What people watched is counted first, so of two entries for the same files that one stays.
        var used = seen.Select(x => Of(x.Item)).OfType<string>().ToHashSet();
        var counted = items.Where(i => Str(i, "Type") is "Movie" or "Episode" && Of(i) != null).OrderBy(i => used.Contains(Of(i)!) ? 0 : 1).ToList();
        // Jellyfin keeps showing what was in a folder that is empty now. Those don't count beside files that are there.
        var here = counted.Where(i => Sources(i).Any(m => Look(m) is { Here: true })).Select(i => Of(i)!).ToHashSet();
        var byKey = new Dictionary<string, string>();
        var doubles = new Dictionary<string, int>();
        foreach (var i in counted)
        {
            var id = Of(i)!;
            var sources = Sources(i);
            if (here.Contains(id) && sources.Count > 0 && sources.All(m => Look(m) is { Here: false }))
            {
                continue;
            }
            // The same file under another path: one file, one episode.
            if (sources.Count > 0 && sources.All(m => Look(m) is { Here: true } l && Str(m, "Path") is { } p && byKey.TryGetValue(l.Key, out var first) && first != p))
            {
                doubles[id] = doubles.GetValueOrDefault(id) + 1;
                continue;
            }
            episodes[id] = episodes.GetValueOrDefault(id) + 1;
            foreach (var m in sources)
            {
                // Two episodes can share a file, and a film can have several versions.
                var path = Str(m, "Path");
                if (path == null || files.Add(path) && !(Look(m) is { Here: false } && here.Contains(id)) && (Look(m) is not { Here: true } look || byKey.TryAdd(look.Key, path)))
                {
                    size[id] = size.GetValueOrDefault(id) + ((path == null ? null : replaced?.Invoke(path)) ?? (Size(m) is > 0 and var n ? n : path == null ? 0 : Look(m)?.Size ?? 0));
                    if (path != null && roots?.Where(r => StorageCheck.Inside(path, r)).MaxBy(r => r.Length) is { } root)
                    {
                        if (!folders.TryGetValue(id, out var list))
                        {
                            folders[id] = list = [];
                        }
                        if (!list.Contains(root))
                        {
                            list.Add(root);
                        }
                    }
                }
            }
        }

        var watched = seen.Where(x => Of(x.Item) != null).ToLookup(x => Of(x.Item)!);
        var titles = new Dictionary<string, SpaceTitle>();
        foreach (var i in items)
        {
            if (Str(i, "Type") is not ("Movie" or "Series") || Str(i, "Id") is not { } id || Str(i, "Name") is not { } name || same?.ContainsKey(id) == true)
            {
                continue;
            }
            if (doubles.ContainsKey(id) && !episodes.ContainsKey(id))
            {
                continue;   // every file of it is listed under another entry
            }
            var w = watched[id].ToList();
            var show = Str(i, "Type") == "Series";
            titles[id] = new SpaceTitle(id, name, i.TryGetProperty("ProductionYear", out var y) && y.ValueKind == JsonValueKind.Number ? y.GetInt32() : null, show ? "show" : "movie",
                size.GetValueOrDefault(id), show ? episodes.GetValueOrDefault(id) : 0,
                w.Select(x => x.Account).Distinct().Count(),
                w.Where(x => !x.Finished).Select(x => x.Account).Distinct().Count(),
                // Marked as watched by hand counts as one.
                w.GroupBy(x => (x.Account, Str(x.Item, "Id"))).Sum(g => Math.Max(1, g.Max(x => Data(x.Item) is { } u && u.TryGetProperty("PlayCount", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : 0))),
                w.Select(x => Data(x.Item) is { } u ? Date(u, "LastPlayedDate") : null).Max(),
                Date(i, "DateCreated"), Folders: folders.GetValueOrDefault(id), Also: same?.Where(x => x.Value == id).Select(x => x.Key).ToList() is { Count: > 0 } also ? also : null);
        }
        return titles;
    }

    private static JsonElement? Data(JsonElement i) => i.TryGetProperty("UserData", out var u) && u.ValueKind == JsonValueKind.Object ? u : null;
    private static string? Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static DateTime? Date(JsonElement e, string name) => Str(e, name) is { } s && DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
}
