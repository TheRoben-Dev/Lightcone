using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>One video file of the library, as Jellyfin lists it.</summary>
/// <param name="Id">Jellyfin's id of this very file (a film can have several).</param>
/// <param name="TitleId">The movie or show.</param>
/// <param name="Tmdb">"movie/603" or "tv/1399"; null when Jellyfin doesn't know.</param>
/// <param name="Sound">Languages of the sound tracks, two letters, null for one without a label.</param>
/// <param name="Subs">The same for subtitles, without the ones for foreign lines only. Files beside the film count.</param>
/// <param name="Known">False when Jellyfin couldn't tell what is in the file.</param>
public sealed record CheckFile(string Id, string ItemId, string TitleId, string Title, int? Year, bool Show, string? Part, string Path, string? Tmdb, IReadOnlyList<string?> Sound, IReadOnlyList<string?> Subs, bool Known = true);

/// <param name="Kind">gone, empty, locked, unreadable, nopicture, stops, damaged, drive, slow, nosound, soundbad or silent; dub and nosubs are worked out when they are shown.</param>
/// <param name="At">Seconds into the film. For "stops": the last place that plays, and <paramref name="To"/> the first that doesn't.</param>
public sealed record CheckFault(string Kind, double? At = null, double? To = null, double? Length = null, int Count = 0);

/// <summary>What was found in a file of this size and date. Another size or date, and it is looked at again.</summary>
/// <param name="Tries">How often the drive didn't answer properly; it counts as a fault from the third time.</param>
/// <param name="Full">When it was last played from start to finish.</param>
public sealed record CheckResult(long Size, DateTime Written, DateTime At, List<CheckFault> Faults, int Tries = 0, DateTime? Full = null);

/// <summary>A title an admin asked to have checked.</summary>
/// <param name="State">queued, checking, done or cancelled.</param>
/// <param name="Bad">Files with something wrong.</param>
public sealed record CheckAsk(string Id, string TitleId, string Title, List<string> Files, bool Full, DateTime At, string State = "queued", int Done = 0, int Bad = 0);

/// <summary>What the check-up asks of the rest of the server.</summary>
public interface ICheckWorld
{
    /// <summary>Is someone watching, or is the machine at other heavy work? Then this waits.</summary>
    Task<bool> BusyAsync(CancellationToken ct);

    /// <summary>Every movie and episode, the newest first; or one title's.</summary>
    Task<List<CheckFile>> ListAsync(string? titleId, CancellationToken ct);

    /// <summary>The libraries' folders.</summary>
    Task<List<string>> RootsAsync(CancellationToken ct);

    /// <summary>The language a title was made in: two letters, "" when nobody knows, null when it can't be asked now.</summary>
    Task<string?> OriginalAsync(string tmdb, CancellationToken ct);

    /// <summary>Files that broke or came in broken.</summary>
    void Found();
}

/// <summary>
/// Looks for broken files before someone runs into them (checkup.json). It opens each file once and plays a
/// few seconds at several places, one file at a time, and not while anyone watches. It only ever reads.
/// </summary>
public sealed class CheckUp
{
    private sealed record Saved(bool Enabled, List<string>? Languages, Dictionary<string, CheckResult> Files, Dictionary<string, string> Originals, HashSet<string> Hidden, List<CheckAsk>? Asks);

    private readonly string _file;
    private readonly ICheckWorld _world;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _wake = new(0), _asked = new(0);
    private readonly Dictionary<string, CheckResult> _results;
    private readonly Dictionary<string, string> _originals;
    private readonly HashSet<string> _hidden;
    private readonly List<CheckAsk> _asks;
    private bool _enabled;
    private List<string>? _languages;
    private List<CheckFile>? _list;
    private DateTime _listed, _saved, _told;
    private bool _again, _news;
    private List<string> _roots = [], _away = [];
    private string? _stopAsk;
    private CancellationTokenSource? _stop;
    private bool _young;   // files were passed over because they may still be on their way in
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task> _hung = new();   // by folder: questions a drive never answered

    /// <summary>How often it looks whether it is in the way.</summary>
    public TimeSpan Beat { get; init; } = TimeSpan.FromSeconds(5);
    /// <summary>A file younger than this may still be on its way in.</summary>
    public TimeSpan Settle { get; init; } = TimeSpan.FromMinutes(10);
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan Round = TimeSpan.FromHours(6), SoonAgain = TimeSpan.FromMinutes(30);

    public CheckUp(string file, ICheckWorld world)
    {
        _file = file;
        _world = world;
        Saved? s = null;
        try
        {
            s = File.Exists(file) ? JsonSerializer.Deserialize<Saved>(File.ReadAllText(file), Json.Options) : null;
        }
        catch (JsonException e)
        {
            AppLog.Error($"checkup: checkup.json can't be read, starting over ({e.Message})");
        }
        _enabled = s?.Enabled ?? true;
        _languages = s?.Languages;
        _results = s?.Files ?? [];
        _originals = s?.Originals ?? [];
        _hidden = s?.Hidden ?? [];
        _asks = s?.Asks?.Select(a => a.State == "checking" ? a with { State = "queued", Done = 0, Bad = 0 } : a).ToList() ?? [];
    }

    // ------------------------------------------------------------------ what people see and choose

    public bool Enabled { get { lock (_gate) { return _enabled; } } }
    /// <summary>The languages an admin picked; null until then.</summary>
    public IReadOnlyList<string>? Languages { get { lock (_gate) { return _languages; } } }
    /// <summary>The library as it was listed last; null before the first time.</summary>
    public IReadOnlyList<CheckFile>? Files { get { lock (_gate) { return _list; } } }
    public IReadOnlyList<CheckAsk> Asks { get { lock (_gate) { return _asks.ToList(); } } }
    /// <summary>Folders that couldn't be reached, such as a NAS that is off.</summary>
    public IReadOnlyList<string> Away { get { lock (_gate) { return _away; } } }
    /// <summary>"watching" while it stands back for someone.</summary>
    public string? Waiting { get; private set; }
    /// <summary>The file it is at, with how far along when it plays all of it.</summary>
    public (CheckFile File, bool Full, double Progress)? Now { get; private set; }
    public CheckResult? Of(CheckFile f) { lock (_gate) { return _results.GetValueOrDefault(f.Path); } }
    public string? Original(CheckFile f) { lock (_gate) { return f.Tmdb != null && _originals.GetValueOrDefault(f.Tmdb) is { Length: > 0 } l ? l : null; } }
    public bool Hidden(CheckFile f, string group) { lock (_gate) { return _hidden.Contains(group + "|" + f.Path); } }

    public void Set(bool? enabled, List<string>? languages)
    {
        lock (_gate)
        {
            _enabled = enabled ?? _enabled;
            _languages = languages ?? _languages;
            Save(true);
        }
        _wake.Release();
    }

    public void Hide(IEnumerable<CheckFile> files, string group, bool on)
    {
        lock (_gate)
        {
            foreach (var f in files)
            {
                _ = on ? _hidden.Add(group + "|" + f.Path) : _hidden.Remove(group + "|" + f.Path);
            }
            Save(true);
        }
    }

    /// <summary>Goes through the library again now: new and changed files.</summary>
    public void Look()
    {
        lock (_gate)
        {
            _again = true;
        }
        _wake.Release();
    }

    /// <summary>A title's files as they are now.</summary>
    public Task<List<CheckFile>> TitleAsync(string titleId, CancellationToken ct) => _world.ListAsync(titleId, ct);

    /// <summary>
    /// Checks these files now (a few seconds each), or from start to finish when nobody is watching. Damage that
    /// only showed when all of it was played is looked for the same way again.
    /// </summary>
    public CheckAsk? Ask(IReadOnlyList<CheckFile> files, bool full)
    {
        if (files.Count == 0)
        {
            return null;
        }
        CheckAsk ask;
        lock (_gate)
        {
            full |= files.Any(f => _results.GetValueOrDefault(f.Path) is { Full: not null } r && r.Faults.Any(x => x.Kind == "damaged"));
            var ids = files.Select(f => f.Path).ToList();
            if (_asks.FirstOrDefault(a => a.State is "queued" or "checking" && a.Full == full && a.Files.SequenceEqual(ids)) is { } same)
            {
                return same;
            }
            ask = new CheckAsk(Social.NewId(), files[0].TitleId, files[0].Title + (files.Count == 1 && files[0].Part is { } p ? " · " + p : ""), ids, full, DateTime.UtcNow);
            _asks.RemoveAll(a => a.State is "done" or "cancelled" && a.TitleId == ask.TitleId && a.Title == ask.Title);
            _asks.Add(ask);
            while (_asks.Count(a => a.State is "done" or "cancelled") > 20)
            {
                _asks.Remove(_asks.First(a => a.State is "done" or "cancelled"));
            }
            Save(true);
        }
        (full ? _wake : _asked).Release();
        return ask;
    }

    /// <summary>Stops one that is under way or waiting, or takes a finished one off the list.</summary>
    public void Drop(string id)
    {
        lock (_gate)
        {
            _asks.RemoveAll(a => a.Id == id);
            if (_stopAsk == id)
            {
                _stop?.Cancel();
            }
            Save(true);
        }
    }

    /// <summary>Files have other places and ids now: what was found in them stays found.</summary>
    public void Moved(Func<string, string> place, IReadOnlyDictionary<string, string> ids)
    {
        lock (_gate)
        {
            foreach (var (path, result) in _results.ToList())
            {
                if (place(path) is var now && now != path)
                {
                    _results.Remove(path);
                    _results[now] = result;
                }
            }
            foreach (var key in _hidden.ToList())
            {
                var at = key.IndexOf('|') + 1;
                _hidden.Remove(key);
                _hidden.Add(key[..at] + place(key[at..]));
            }
            for (var i = 0; i < _asks.Count; i++)
            {
                _asks[i] = _asks[i] with { TitleId = ids.GetValueOrDefault(_asks[i].TitleId, _asks[i].TitleId), Files = _asks[i].Files.Select(place).ToList() };
            }
            _list = _list?.Select(f => f with { Path = place(f.Path), Id = ids.GetValueOrDefault(f.Id, f.Id), ItemId = ids.GetValueOrDefault(f.ItemId, f.ItemId), TitleId = ids.GetValueOrDefault(f.TitleId, f.TitleId) }).ToList();
            _again = true;
            Save(true);
        }
    }

    private void Save(bool now = false)
    {
        // Under the lock. A big library is a megabyte of results, so not after every file.
        if (now || DateTime.UtcNow - _saved > TimeSpan.FromSeconds(30))
        {
            _saved = DateTime.UtcNow;
            Json.Save(_file, new Saved(_enabled, _languages, _results, _originals, _hidden, _asks));
        }
    }

    // ------------------------------------------------------------------ the rounds

    public Task RunAsync(CancellationToken ct) => Task.WhenAll(Keep(RoundsAsync, ct), Keep(AskedAsync, ct));

    private async Task Keep(Func<CancellationToken, Task> what, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await what(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                // Jellyfin restarting, mostly.
                AppLog.Warn($"checkup: {e.GetType().Name}: {e.Message}");
                await Task.WhenAny(Task.Delay(TimeSpan.FromMinutes(1), ct));
            }
        }
        lock (_gate)
        {
            Save(true);
        }
    }

    /// <summary>What was asked for and takes seconds, at once.</summary>
    private async Task AskedAsync(CancellationToken ct)
    {
        while (true)
        {
            CheckAsk? ask;
            lock (_gate)
            {
                ask = _asks.FirstOrDefault(a => a is { State: "queued", Full: false });
            }
            if (ask == null)
            {
                await _asked.WaitAsync(ct);
                continue;
            }
            await DoAskAsync(ask, ct);
        }
    }

    private async Task RoundsAsync(CancellationToken ct)
    {
        var todo = new Queue<CheckFile>();
        while (true)
        {
            CheckAsk? ask;
            bool list;
            lock (_gate)
            {
                ask = _asks.FirstOrDefault(a => a is { State: "queued", Full: true });
                list = _again || _list == null || DateTime.UtcNow - _listed > ((_away.Count > 0 || _young) && todo.Count == 0 ? SoonAgain : Round);
                _again = false;
            }
            if (ask != null)
            {
                await DoAskAsync(ask, ct);
                continue;
            }
            if (list)
            {
                _young = false;
                todo = await ListAsync(ct);
                continue;
            }
            if (todo.Count == 0 || !Enabled)
            {
                Tell(todo.Count == 0);
                Waiting = null;
                await _wake.WaitAsync(TimeSpan.FromMinutes(5), ct);
                continue;
            }
            var f = todo.Peek();
            var stat = await StatAsync(f.Path, ct);
            if (stat is { Exists: true } s && Of(f) is { Tries: 0 } r && r.Size == s.Size && r.Written == s.Written || IsNew(stat))
            {
                _young |= IsNew(stat);
                todo.Dequeue();
                await OriginalAsync(f, ct);
                continue;
            }
            if (!await QuietAsync(ct))
            {
                // Someone is watching: look again in a while, or at once when something is asked.
                await _wake.WaitAsync(Beat * 6, ct);
                continue;
            }
            todo.Dequeue();
            await OriginalAsync(f, ct);
            await CheckAsync(f, false, ct);
            Tell(false);
        }

        bool IsNew(Stat? s) => s is { Exists: true } n && DateTime.UtcNow - n.Written is var age && age < Settle && age > TimeSpan.FromMinutes(-5);
    }

    private async Task<bool> QuietAsync(CancellationToken ct)
    {
        bool busy;
        try
        {
            busy = await _world.BusyAsync(ct);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || e is TaskCanceledException && !ct.IsCancellationRequested)
        {
            busy = true;   // not knowing counts as watched
        }
        Waiting = busy ? "watching" : null;
        return !busy;
    }

    private async Task<Queue<CheckFile>> ListAsync(CancellationToken ct)
    {
        var all = await _world.ListAsync(null, ct);
        var roots = await _world.RootsAsync(ct);
        var away = new List<string>();
        foreach (var r in roots)
        {
            if (!await ThereAsync(r, ct))
            {
                away.Add(r);
            }
        }
        lock (_gate)
        {
            (_list, _listed, _roots, _away) = (all, DateTime.UtcNow, roots, away);
            // Files that left the library take their results along, unless their drive is only away for a while.
            var here = all.Select(f => f.Path).ToHashSet();
            foreach (var path in _results.Keys.Where(p => !here.Contains(p) && RootOf(p) is { } r && !away.Contains(r)).ToList())
            {
                _results.Remove(path);
                _hidden.RemoveWhere(h => h.EndsWith("|" + path, StringComparison.Ordinal));
            }
            Save(true);
            // What was never looked at goes first.
            return new Queue<CheckFile>(all.Where(f => RootOf(f.Path) is not { } r || !away.Contains(r)).OrderBy(f => _results.ContainsKey(f.Path)));
        }
    }

    private async Task DoAskAsync(CheckAsk ask, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (!Step(ask.Id, a => a with { State = "checking" }))
        {
            return;
        }
        if (ask.Full)
        {
            lock (_gate)
            {
                (_stopAsk, _stop) = (ask.Id, stop);
            }
        }
        try
        {
            // Subtitles may have come in, or another file taken its place.
            var fresh = (await _world.ListAsync(ask.TitleId, stop.Token)).ToDictionary(f => f.Path);
            lock (_gate)
            {
                _list = _list?.Where(f => f.TitleId != ask.TitleId || fresh.ContainsKey(f.Path)).Select(f => fresh.GetValueOrDefault(f.Path) ?? f).ToList();
            }
            foreach (var path in ask.Files)
            {
                var bad = false;
                if (fresh.TryGetValue(path, out var f))
                {
                    while (ask.Full && !await QuietAsync(stop.Token))
                    {
                        await Task.Delay(Beat, stop.Token);
                    }
                    await OriginalAsync(f, stop.Token);
                    bad = await CheckAsync(f, ask.Full, stop.Token) is { Faults.Count: > 0 };
                }
                if (!Step(ask.Id, a => a with { Done = a.Done + 1, Bad = a.Bad + (bad ? 1 : 0) }))
                {
                    return;
                }
            }
            Step(ask.Id, a => a with { State = "done", At = DateTime.UtcNow });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            Step(ask.Id, a => a with { State = "queued", Done = 0, Bad = 0 });   // Jellyfin is away: later
            throw;
        }
        finally
        {
            if (ask.Full)
            {
                lock (_gate)
                {
                    (_stopAsk, _stop) = (null, null);
                }
            }
        }
    }

    /// <summary>False when it was taken off the list meanwhile.</summary>
    private bool Step(string id, Func<CheckAsk, CheckAsk> how)
    {
        lock (_gate)
        {
            var i = _asks.FindIndex(a => a.Id == id);
            if (i < 0)
            {
                return false;
            }
            _asks[i] = how(_asks[i]);
            Save(_asks[i].State == "done");
            return true;
        }
    }

    private async Task OriginalAsync(CheckFile f, CancellationToken ct)
    {
        lock (_gate)
        {
            if (f.Tmdb == null || _originals.ContainsKey(f.Tmdb))
            {
                return;
            }
        }
        if (await _world.OriginalAsync(f.Tmdb, ct) is { } l)
        {
            lock (_gate)
            {
                _originals[f.Tmdb] = l;
            }
        }
    }

    /// <summary>News goes out when the round is done, or twice a day during a long one.</summary>
    private void Tell(bool done)
    {
        lock (_gate)
        {
            if (!_news || !done && DateTime.UtcNow - _told < TimeSpan.FromHours(12))
            {
                return;
            }
            (_news, _told) = (false, DateTime.UtcNow);
            Save(true);
        }
        _world.Found();
    }

    // ------------------------------------------------------------------ one file

    internal readonly record struct Stat(bool Exists, long Size, DateTime Written);

    /// <summary>Null when the drive doesn't answer: a network share that is gone can hold a question for minutes.</summary>
    private async Task<Stat?> StatAsync(string path, CancellationToken ct) =>
        await AnswerAsync(RootOf(path) ?? "", () => new FileInfo(path) is { Exists: true } f ? new Stat(true, f.Length, f.LastWriteTimeUtc) : new Stat(false, 0, default), ct);

    /// <summary>A share that isn't mounted leaves an empty folder.</summary>
    private async Task<bool> ThereAsync(string root, CancellationToken ct) => await AnswerAsync<bool>(root, () => Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any(), ct) == true;

    private async Task<T?> AnswerAsync<T>(string drive, Func<T> ask, CancellationToken ct) where T : struct
    {
        if (_hung.TryGetValue(drive, out var h) && !h.IsCompleted)
        {
            return null;
        }
        var t = Task.Run(ask, CancellationToken.None);
        try
        {
            return await t.WaitAsync(TimeSpan.FromSeconds(20), ct);
        }
        catch (TimeoutException)
        {
            _hung[drive] = t;
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string? RootOf(string path) => Volatile.Read(ref _roots).Where(r => path.StartsWith(r.TrimEnd('/') + "/", StringComparison.Ordinal)).MaxBy(r => r.Length);

    /// <summary>The drive didn't answer; that says nothing about the file yet.</summary>
    private sealed class DriveTrouble(string kind) : Exception(kind);

    /// <summary>Null when the file's drive is away.</summary>
    internal async Task<CheckResult?> CheckAsync(CheckFile f, bool full, CancellationToken ct)
    {
        var old = Of(f);
        var stat = await StatAsync(f.Path, ct);
        string? root;
        lock (_gate)
        {
            root = RootOf(f.Path);
        }
        async Task<bool> AwayAsync()
        {
            if (root == null || await ThereAsync(root, ct))
            {
                return false;
            }
            lock (_gate)
            {
                _away = _away.Append(root).Distinct().ToList();
            }
            return true;
        }
        if (stat is not { Exists: true } s)
        {
            if (stat == null || await AwayAsync())
            {
                return null;
            }
            return Keep(f, old, new CheckResult(0, default, DateTime.UtcNow, [new("gone")]));
        }
        var same = old != null && old.Size == s.Size && old.Written == s.Written;
        if (!full)
        {
            Now = (f, false, 0);
        }
        try
        {
            var faults = s.Size == 0 ? [new("empty")] : await LookAsync(f, ct);
            DateTime? played = same ? old!.Full : null;
            if (full && !faults.Any(x => x.Kind is "empty" or "unreadable" or "locked" or "nopicture"))
            {
                if (await PlayAsync(f, ct) is { } damage)
                {
                    faults.RemoveAll(x => x.Kind == "damaged");
                    faults.Add(damage);
                }
                played = DateTime.UtcNow;
            }
            else if (!full && played != null && !faults.Any(x => x.Kind == "damaged"))
            {
                // Found by playing all of it, and the file is the same.
                faults.AddRange(old!.Faults.Where(x => x.Kind == "damaged"));
            }
            return Keep(f, old, new CheckResult(s.Size, s.Written, DateTime.UtcNow, faults, 0, played));
        }
        catch (DriveTrouble e)
        {
            if (await AwayAsync())
            {
                return null;
            }
            var tries = same ? old!.Tries + 1 : 1;
            AppLog.Info($"checkup: {f.Path}: {e.Message}, try {tries}");
            return Keep(f, old, new CheckResult(s.Size, s.Written, DateTime.UtcNow, tries >= 3 ? [new(e.Message)] : [], tries));
        }
        finally
        {
            Now = null;
        }
    }

    public static bool IsFile(string kind) => kind is not ("nosound" or "soundbad" or "silent" or "dub" or "nosubs");

    private CheckResult Keep(CheckFile f, CheckResult? old, CheckResult now)
    {
        lock (_gate)
        {
            _results[f.Path] = now;
            if (old != null && (old.Size != now.Size || old.Written != now.Written))
            {
                _hidden.Remove("file|" + f.Path);
                _hidden.Remove("sound|" + f.Path);
            }
            if (now.Faults.Any(x => IsFile(x.Kind) && old?.Faults.Any(o => o.Kind == x.Kind) != true))
            {
                _news = true;
                AppLog.Info($"checkup: {f.Path}: {string.Join(", ", now.Faults.Select(x => x.Kind))}");
            }
            Save();
        }
        return now;
    }

    /// <summary>What a look at a few places shows.</summary>
    /// <param name="Pictures">How many pictures came.</param>
    /// <param name="Loudest">Per sound track, in dB; missing when none came.</param>
    /// <param name="NoDecoder">This ffmpeg can't play the format, which says nothing about the file.</param>
    internal sealed record Glimpse(double At, int Pictures, IReadOnlyDictionary<int, double> Loudest, bool SoundFailed, bool NoDecoder);

    private async Task<List<CheckFault>> LookAsync(CheckFile f, CancellationToken ct)
    {
        var (code, json, err) = await RunAsync("ffprobe", ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", f.Path], ct);
        if (code != 0)
        {
            if (err.Contains("Permission denied", StringComparison.Ordinal))
            {
                return [new("locked")];
            }
            ThrowIfDrive(err);
            return [new("unreadable")];
        }
        var streams = Shrinker.StreamsOf(json);
        if (streams.FirstOrDefault(s => s.Kind == "video" && !s.Cover) is not { } film)
        {
            return [new("nopicture")];
        }
        var sounds = streams.Count(s => s.Kind == "audio");
        var length = Length(json);
        if (film.Duration is > 1 and var d && (length <= 0 || d < length))
        {
            length = d;   // sound and subtitles can go on after the last picture
        }
        var seen = new List<Glimpse>();
        foreach (var at in Places(length))
        {
            var g = await GlimpseAsync(f.Path, film.Index, sounds, at, ct);
            if (g is { Pictures: 0, NoDecoder: false } && length > 0)
            {
                // Once more close by: one bad seek isn't a broken film.
                var near = at + 20 >= length ? length * 0.95 : at + 7;
                g = await GlimpseAsync(f.Path, film.Index, sounds, near, ct) is { Pictures: > 0 } ok ? ok with { At = at } : g;
            }
            seen.Add(g);
        }
        return Judge(seen, sounds, length);
    }

    internal static double[] Places(double length) => length < 60 ? length < 15 ? [0] : [0, length / 2, length - 5] : [0, length * 0.25, length * 0.5, length * 0.75, length - 20];

    internal static List<CheckFault> Judge(IReadOnlyList<Glimpse> seen, int sounds, double length)
    {
        var faults = new List<CheckFault>();
        if (seen.Any(g => g.NoDecoder))
        {
            return faults;
        }
        if (seen.All(g => g.Pictures == 0))
        {
            return [new("unreadable")];
        }
        var last = seen.Last(g => g.Pictures > 0);
        var end = seen.SkipWhile(g => g != last).Skip(1).FirstOrDefault();
        if (end != null)
        {
            faults.Add(new("stops", last.At, end.At, length));
        }
        var holes = seen.TakeWhile(g => g != last).Where(g => g.Pictures == 0).ToList();
        if (holes.Count > 0)
        {
            faults.Add(new("damaged", holes[0].At, Length: length, Count: holes.Count));
        }
        var plays = seen.Where(g => g.Pictures > 0).ToList();
        if (sounds == 0)
        {
            faults.Add(new("nosound"));
        }
        else if (plays.All(g => g.SoundFailed))
        {
            faults.Add(new("soundbad"));
        }
        else if (plays.Count >= 3)
        {
            // Not a sound anywhere: an empty track. A quiet scene has at least some hiss.
            for (var i = 0; i < sounds; i++)
            {
                var heard = plays.Where(g => g.Loudest.ContainsKey(i)).Select(g => g.Loudest[i]).ToList();
                if (heard.Count >= 3 && heard.Max() <= -75)
                {
                    faults.Add(new("silent", Count: i));
                }
            }
        }
        return faults;
    }

    private async Task<Glimpse> GlimpseAsync(string path, int film, int sounds, double at, CancellationToken ct)
    {
        List<string> head = ["-hide_banner", "-loglevel", "info", "-nostdin", "-nostats", "-progress", "pipe:1", "-threads", "2", "-ss", Num(at), "-i", path, "-t", "3"];
        string[] picture = ["-map", $"0:{film}", "-f", "null", "-"];
        List<string> args = [.. head];
        if (sounds > 0)
        {
            args.AddRange(["-filter_complex", string.Join(';', Enumerable.Range(0, sounds).Select(i => $"[0:a:{i}]volumedetect@a{i}[x{i}]"))]);
            for (var i = 0; i < sounds; i++)
            {
                args.AddRange(["-map", $"[x{i}]"]);
            }
        }
        var (code, text, err) = await RunAsync("ffmpeg", [.. args, .. picture], ct);
        var failed = false;
        if (code != 0 && sounds > 0)
        {
            ThrowIfDrive(err);
            // The sound can't be opened here. The picture by itself may still be fine.
            failed = !NoDecoder(err);
            (code, text, err) = await RunAsync("ffmpeg", [.. head, .. picture], ct);
        }
        var pictures = Regex.Matches(text, @"^frame=\s*(\d+)", RegexOptions.Multiline).LastOrDefault() is { } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        if (pictures == 0)
        {
            ThrowIfDrive(err);
        }
        var loud = new Dictionary<int, double>();
        foreach (Match v in Regex.Matches(err, @"volumedetect@a(\d+) .*max_volume: (-?[\d.]+|-inf) dB"))
        {
            loud[int.Parse(v.Groups[1].Value, CultureInfo.InvariantCulture)] = double.TryParse(v.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var db) ? db : -200;
        }
        return new Glimpse(at, pictures, loud, failed, pictures == 0 && NoDecoder(err));
    }

    /// <summary>Plays all of it, and notes where it breaks. Null when it doesn't.</summary>
    private async Task<CheckFault?> PlayAsync(CheckFile f, CancellationToken ct)
    {
        var (_, json, _) = await RunAsync("ffprobe", ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", f.Path], ct);
        var (length, film) = (Length(json), Shrinker.StreamsOf(json).First(s => s.Kind == "video" && !s.Cover).Index);
        Now = (f, true, 0);
        var (at, spots, drive, fresh) = (0d, new List<double>(), false, false);
        await RunAsync("ffmpeg", ["-hide_banner", "-loglevel", "error", "-nostdin", "-nostats", "-stats_period", "0.2", "-progress", "pipe:1", "-threads", "2", "-i", f.Path, "-map", $"0:{film}", "-map", "0:a?", "-f", "null", "-"], ct, full: true,
            line =>
            {
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal) && long.TryParse(line.AsSpan(12), out var us))
                {
                    var was = at;
                    at = Math.Max(at, us / 1e6);
                    if (fresh)
                    {
                        // It broke between the last word on how far it was and this one.
                        (spots[^1], fresh) = ((was + at) / 2, false);
                    }
                    Now = (f, true, length > 0 ? Math.Clamp(at / length, 0, 1) : 0);
                }
            },
            line =>
            {
                drive |= IsDrive(line);
                // Lines come in bunches: one place is one minute.
                if (IsDamage(line) && (spots.Count == 0 || at - spots[^1] > 60))
                {
                    spots.Add(at);
                    fresh = true;
                }
            });
        if (drive)
        {
            throw new DriveTrouble("drive");
        }
        return spots.Count == 0 ? null : new("damaged", spots[0], Length: length, Count: spots.Count);
    }

    /// <summary>What ffmpeg says when data is missing or wrong, and not its grumbling about odd but healthy files.</summary>
    internal static bool IsDamage(string line) => Regex.IsMatch(line,
        @"corrupt|error while decoding|concealing|invalid nal unit|error splitting|partial file|prematurely|exceeds (max|containing)|invalid data found|error submitting|sync error|ac-tex damaged|slice mismatch|out of range intra|exponent out-of-range|cabac", RegexOptions.IgnoreCase);

    private static bool IsDrive(string err) => Regex.IsMatch(err, "Input/output error|Stale file handle|Host is down|No such device|Connection timed out|Transport endpoint|No such file or directory|Remote I/O error|Resource temporarily", RegexOptions.IgnoreCase);

    private static void ThrowIfDrive(string err)
    {
        if (IsDrive(err))
        {
            throw new DriveTrouble("drive");
        }
    }

    private static bool NoDecoder(string err) => Regex.IsMatch(err, @"no decoder|decoder.*not found|unknown decoder|cannot find a (matching )?decoder", RegexOptions.IgnoreCase);

    private static double Length(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("format", out var f) && f.TryGetProperty("duration", out var d) && double.TryParse(d.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    private static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Runs a tool out of everyone's way. A short look has a minute; a full one stands still while someone is watching.</summary>
    private async Task<(int Code, string Out, string Error)> RunAsync(string tool, IEnumerable<string> args, CancellationToken ct, bool full = false, Action<string>? onOut = null, Action<string>? onError = null)
    {
        var psi = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }
        using var over = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"{tool} didn't start.");
        try
        {
            p.PriorityClass = ProcessPriorityClass.Idle;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
        var manners = Task.CompletedTask;
        if (full)
        {
            manners = StandBackAsync(p, over.Token);
        }
        else
        {
            over.CancelAfter(Patience);
        }
        var text = new[] { new System.Text.StringBuilder(), new System.Text.StringBuilder() };
        async Task Read(StreamReader from, int to, Action<string>? each)
        {
            while (await from.ReadLineAsync(over.Token) is { } line)
            {
                each?.Invoke(line);
                if (each == null)
                {
                    text[to].Append(line).Append('\n');
                }
            }
        }
        try
        {
            await Task.WhenAll(Read(p.StandardOutput, 0, onOut), Read(p.StandardError, 1, onError));
            await p.WaitForExitAsync(over.Token);
            return (p.ExitCode, text[0].ToString(), text[1].ToString());
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DriveTrouble("slow");
        }
        finally
        {
            Shrinker.Kill(p);
            over.Cancel();
            await manners;
        }
    }

    private async Task StandBackAsync(Process p, CancellationToken over)
    {
        var still = false;
        try
        {
            while (true)
            {
                var stop = !await QuietAsync(over);
                if (stop != still && !p.HasExited)
                {
                    Shrinker.Signal(p.Id, stop ? 19 : 18);   // SIGSTOP, SIGCONT
                    still = stop;
                }
                await Task.Delay(Beat, over);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
