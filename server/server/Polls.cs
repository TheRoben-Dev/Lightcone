using Lightcone.Host.Library;
using System.Text.Json;

namespace Lightcone.Web;

/// <summary>A title someone may clear away: what it takes up, and how much it is watched.</summary>
/// <param name="Id">Jellyfin's id.</param>
/// <param name="People">How many people watched any of it, the ones in the middle of it included.</param>
/// <param name="Midway">How many of them haven't finished what they started.</param>
public sealed record SpaceTitle(string Id, string Title, int? Year, string Kind, long Size, int Episodes, int People, int Midway, int Plays, DateTime? Last, DateTime? Added, bool Removed = false);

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
            if (_last is { } l && DateTime.UtcNow - l.At < Keep)
            {
                return l.Titles;
            }
            var items = await PagesAsync("/Items?Recursive=true&IncludeItemTypes=Movie,Series,Episode&Fields=MediaSources,DateCreated&EnableImages=false&EnableUserData=false", ct);
            var seen = new List<(string Account, bool Finished, JsonElement Item)>();
            foreach (var a in accounts.All.Where(a => a.JellyfinUserId is { Length: > 0 }))
            {
                var user = $"/Items?userId={Uri.EscapeDataString(a.JellyfinUserId)}&Recursive=true&IncludeItemTypes=Movie,Episode&EnableImages=false&EnableUserData=true&Filters=";
                seen.AddRange((await PagesAsync(user + "IsPlayed", ct)).Select(i => (a.Id, true, i)));
                seen.AddRange((await PagesAsync(user + "IsResumable", ct)).Select(i => (a.Id, false, i)));
            }
            var titles = Count(items, seen, Replaced);
            _last = (DateTime.UtcNow, titles);
            return titles;
        }
        finally
        {
            _one.Release();
        }
    }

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

    internal static IReadOnlyDictionary<string, SpaceTitle> Count(IReadOnlyList<JsonElement> items, IReadOnlyList<(string Account, bool Finished, JsonElement Item)> seen, Func<string, long?>? replaced = null)
    {
        // An episode counts for its show.
        static string? Of(JsonElement i) => Str(i, "Type") == "Episode" ? Str(i, "SeriesId") : Str(i, "Id");

        var size = new Dictionary<string, long>();
        var episodes = new Dictionary<string, int>();
        var files = new HashSet<string>();
        foreach (var i in items)
        {
            if (Str(i, "Type") is not ("Movie" or "Episode") || Of(i) is not { } id)
            {
                continue;
            }
            episodes[id] = episodes.GetValueOrDefault(id) + 1;
            foreach (var m in i.TryGetProperty("MediaSources", out var ms) && ms.ValueKind == JsonValueKind.Array ? ms.EnumerateArray().ToList() : [])
            {
                // Two episodes can share a file, and a film can have several versions.
                var path = Str(m, "Path");
                if (path == null || files.Add(path))
                {
                    size[id] = size.GetValueOrDefault(id) + ((path == null ? null : replaced?.Invoke(path)) ?? (m.TryGetProperty("Size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var n) ? n : 0));
                }
            }
        }

        var watched = seen.Where(x => Of(x.Item) != null).ToLookup(x => Of(x.Item)!);
        var titles = new Dictionary<string, SpaceTitle>();
        foreach (var i in items)
        {
            if (Str(i, "Type") is not ("Movie" or "Series") || Str(i, "Id") is not { } id || Str(i, "Name") is not { } name)
            {
                continue;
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
                Date(i, "DateCreated"));
        }
        return titles;
    }

    private static JsonElement? Data(JsonElement i) => i.TryGetProperty("UserData", out var u) && u.ValueKind == JsonValueKind.Object ? u : null;
    private static string? Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static DateTime? Date(JsonElement e, string name) => Str(e, name) is { } s && DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
}
