using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>A file or folder and the place it gets.</summary>
public sealed record MoveTree(string From, string To);

/// <param name="Tree">Which of the job's trees it is in; <paramref name="Path"/> is its place in there ("" when the tree is a single file).</param>
public sealed record MoveFile(int Tree, string Path, long Size, DateTime Written);

/// <param name="TitleId">Jellyfin's id of the movie or show; null for something picked in Files.</param>
/// <param name="Root">The folder it goes into. The copy is made in here, out of Jellyfin's sight.</param>
/// <param name="State">queued, copying, away (a drive stopped answering), waiting (someone is watching it), settling (the copy is in place, Jellyfin gets to know it),
/// removing, done, failed or cancelled.</param>
public sealed record MoveJob(string Id, string? TitleId, string Title, bool Show, List<MoveTree> Trees, string Root, string By, DateTime Added, string State, long Size, int Files,
    string? Error = null, string? Note = null, DateTime? Ended = null)
{
    public bool Open => State is not ("done" or "failed" or "cancelled");
    /// <summary>Until then the copy can be thrown away as if nothing happened.</summary>
    public bool MayCancel => State is "queued" or "copying" or "away" or "waiting";
    /// <summary>The drive under each place when the move was asked for. A share that dropped out leaves an empty folder on the system disk, which mustn't be taken for it.</summary>
    public Dictionary<string, string> Drives { get; init; } = [];
    /// <summary>What is copied and checked, for going on after a restart.</summary>
    public List<MoveFile> Ready { get; init; } = [];
    /// <summary>Jellyfin's old ids and the new ones, once it knows the copy.</summary>
    public Dictionary<string, string> Ids { get; init; } = [];
}

/// <summary>What the mover asks of the rest of the server.</summary>
public interface IMoveWorld
{
    /// <summary>Is anyone watching anything? Copying waits for that. Throws when it can't be known.</summary>
    /// <param name="close">Something is about to go: someone who paused a while ago counts too.</param>
    Task<bool> BusyAsync(bool close, CancellationToken ct);

    /// <summary>Makes sure everything of this can be taken away. Null when it can, else why not.</summary>
    Task<string?> OpenAsync(MoveTree tree, CancellationToken ct);

    void Own(string path, bool folder);

    /// <summary>The copy is in place beside the original: Jellyfin gets to know it, and everything it keeps about the title goes along.
    /// Returns old id → new id. Throws <see cref="MoveFailed"/> when Jellyfin won't see it there.</summary>
    Task<Dictionary<string, string>> CarryAsync(MoveJob job, CancellationToken ct);

    /// <summary>Right before the original goes: where people got to in the meantime.</summary>
    Task LastLookAsync(MoveJob job, CancellationToken ct);

    /// <summary>The original is gone. Everything Lightcone keeps gets the new ids.</summary>
    Task GoneAsync(MoveJob job, CancellationToken ct);
}

/// <summary>Said to the person as it is.</summary>
public sealed class MoveFailed(string why) : Exception(why);

/// <summary>
/// Moves titles, files and folders to another place, one at a time (moves.json). Every file is copied, read back
/// and compared; the copy gets its final name only when all of it is right, and the original goes last. So
/// whatever stops it halfway, there is always a whole one.
/// </summary>
public sealed class Mover
{
    private sealed record Saved(List<MoveJob> Jobs, Dictionary<string, string>? Ids);

    private readonly string _file;
    private readonly IMoveWorld _world;
    private readonly object _gate = new();
    private readonly List<MoveJob> _jobs;
    private readonly Dictionary<string, string> _ids;
    private readonly SemaphoreSlim _wake = new(0);
    private CancellationTokenSource? _stop;
    private string? _current;
    private long _done, _speedFrom;
    private DateTime _speedSince;
    private DateTime _asked;

    /// <summary>How often a running copy looks whether someone started watching.</summary>
    public TimeSpan Beat { get; init; } = TimeSpan.FromSeconds(5);
    /// <summary>How long a drive that went away may take to come back.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromMinutes(30);

    public Mover(string file, IMoveWorld world)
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
            AppLog.Error($"move: moves.json can't be read ({e.Message})");
        }
        _jobs = s?.Jobs ?? [];
        _ids = s?.Ids ?? [];
    }

    public IReadOnlyList<MoveJob> Jobs { get { lock (_gate) { return _jobs.ToList(); } } }

    /// <summary>Copying stands still because someone is watching.</summary>
    public bool SteppedAside { get; private set; }

    /// <summary>The one at work, the bytes it has copied and checked, and the seconds left once that can be told.</summary>
    public (string Id, long Done, double? Left)? Current
    {
        get
        {
            lock (_gate)
            {
                if (_current is not { } id || _jobs.FirstOrDefault(j => j.Id == id) is not { } job)
                {
                    return null;
                }
                var (went, spent) = (_done - _speedFrom, (DateTime.UtcNow - _speedSince).TotalSeconds);
                return (id, _done, job.State == "copying" && !SteppedAside && went > 0 && spent > 8 ? (job.Size - _done) * spent / went : null);
            }
        }
    }

    /// <summary>The id a title has now, for one it had before it was moved.</summary>
    public string? Now(string id)
    {
        lock (_gate)
        {
            return _ids.GetValueOrDefault(id);
        }
    }

    /// <summary>Is this, something in it, or the folder it is in on its way?</summary>
    public bool Touches(string path)
    {
        lock (_gate)
        {
            return _jobs.Any(j => j.Open && j.Trees.Any(t => StorageCheck.Inside(path, t.From) || StorageCheck.Inside(t.From, path) || StorageCheck.Inside(path, t.To) || StorageCheck.Inside(t.To, path)));
        }
    }

    // ------------------------------------------------------------------ the queue

    public void Add(IEnumerable<MoveJob> jobs)
    {
        lock (_gate)
        {
            foreach (var j in jobs)
            {
                _jobs.RemoveAll(x => !x.Open && x.Trees.Any(t => j.Trees.Any(y => y.From == t.From)));   // the last try's row makes room
                _jobs.Add(j);
            }
            while (_jobs.Count(x => !x.Open) > 200)
            {
                _jobs.Remove(_jobs.First(x => !x.Open));
            }
            Save();
        }
        _wake.Release();
    }

    /// <summary>Stops these; null stops all. What is in its new place already is finished.</summary>
    public void Cancel(IReadOnlyCollection<string>? ids)
    {
        lock (_gate)
        {
            for (var i = 0; i < _jobs.Count; i++)
            {
                if (_jobs[i].MayCancel && (ids == null || ids.Contains(_jobs[i].Id)))
                {
                    _jobs[i] = _jobs[i] with { State = "cancelled", Ended = DateTime.UtcNow, Ready = [] };
                    if (_jobs[i].Id == _current)
                    {
                        _stop?.Cancel();
                    }
                }
            }
            Save();
        }
    }

    public void Retry(string id)
    {
        lock (_gate)
        {
            var i = _jobs.FindIndex(j => j.Id == id && j.State is "failed" or "cancelled");
            if (i >= 0)
            {
                _jobs[i] = _jobs[i] with { State = "queued", Error = null, Ended = null };
                Save();
            }
        }
        _wake.Release();
    }

    /// <summary>Takes the finished ones off the list.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _jobs.RemoveAll(j => !j.Open);
            Save();
        }
    }

    private void Save() => Json.Save(_file, new Saved(_jobs, _ids));

    /// <summary>False when the job was cancelled meanwhile.</summary>
    private bool Set(string id, Func<MoveJob, MoveJob> how)
    {
        lock (_gate)
        {
            var i = _jobs.FindIndex(j => j.Id == id);
            if (i < 0 || !_jobs[i].Open)
            {
                return false;
            }
            var was = _jobs[i].State;
            _jobs[i] = how(_jobs[i]);
            if (_jobs[i].State != was)
            {
                AppLog.Info($"move: {_jobs[i].Title}: {was}, now {_jobs[i].State}");
            }
            Save();
            return true;
        }
    }

    private MoveJob Get(string id)
    {
        lock (_gate)
        {
            return _jobs.First(j => j.Id == id);
        }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        foreach (var j in Jobs.Where(j => !j.Open && Directory.Exists(StageOf(j))))
        {
            TryDelete(StageOf(j));   // stopped while its drive was off
        }
        while (!ct.IsCancellationRequested)
        {
            MoveJob? job;
            lock (_gate)
            {
                // Under way before a restart goes first.
                job = _jobs.FirstOrDefault(j => j.Open && j.State != "queued") ?? _jobs.FirstOrDefault(j => j.Open);
                if (job != null)
                {
                    _current = job.Id;
                    _stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
                }
            }
            if (job == null)
            {
                try
                {
                    await _wake.WaitAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                continue;
            }
            try
            {
                await DoAsync(job.Id, _stop!.Token, ct);
            }
            catch (OperationCanceledException)
            {
                // Cancelled, or the server is stopping: then it goes on from here next time.
            }
            catch (Exception e)
            {
                AppLog.Warn($"move: {job.Title}: {e.GetType().Name}: {e.Message}");
                Set(job.Id, j => j with { State = "failed", Ready = [], Error = e is MoveFailed ? e.Message : Say(e) + (j.State == "settling" ? $" There can be a second copy in {j.Root}: delete that before you try again." : ""), Ended = DateTime.UtcNow });
            }
            finally
            {
                if (!ct.IsCancellationRequested && Get(job.Id) is { Open: false })
                {
                    TryDelete(StageOf(job));
                }
                lock (_gate)
                {
                    _current = null;
                    SteppedAside = false;
                    _stop?.Dispose();
                    _stop = null;
                }
            }
        }
    }

    // ------------------------------------------------------------------ one job

    /// <summary>The copy while it is made: in the new place (the same disk), in a folder Jellyfin passes over.</summary>
    internal static string StageOf(MoveJob j) => Path.Combine(j.Root, $".lightcone-move-{j.Id}");

    private static string Stage(MoveJob j, int tree) => Path.Combine(StageOf(j), tree.ToString(System.Globalization.CultureInfo.InvariantCulture));
    private static string In(string root, string rel) => rel.Length == 0 ? root : Path.Combine(root, rel);

    /// <summary>Everything in these places. A link inside would point somewhere else from the new place, so those aren't moved.</summary>
    public static (List<MoveFile> Files, List<(int Tree, string Path)> Folders) List(IReadOnlyList<MoveTree> trees)
    {
        var (files, folders) = (new List<MoveFile>(), new List<(int, string)>());
        for (var i = 0; i < trees.Count; i++)
        {
            var from = trees[i].From;
            if (File.Exists(from))
            {
                Look(new FileInfo(from), i, "");
                continue;
            }
            if (!Directory.Exists(from))
            {
                throw new MoveFailed($"{from} isn’t there any more.");
            }
            if (new DirectoryInfo(from).LinkTarget != null)
            {
                throw new MoveFailed($"{from} is a link to somewhere else, so it can’t be moved.");
            }
            folders.Add((i, ""));
            // Nothing that can't be read is passed over: it would be lost with the original.
            foreach (var e in new DirectoryInfo(from).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = 0 }))
            {
                var rel = Path.GetRelativePath(from, e.FullName);
                if (e is FileInfo f)
                {
                    Look(f, i, rel);
                }
                else if (e.LinkTarget != null)
                {
                    throw new MoveFailed($"There’s a link in it ({rel}), and links don’t survive a move. Take it out first.");
                }
                else
                {
                    folders.Add((i, rel));
                }
            }
        }
        return (files, folders);

        void Look(FileInfo f, int tree, string rel)
        {
            if (f.LinkTarget != null)
            {
                throw new MoveFailed($"There’s a link in it ({(rel.Length == 0 ? f.Name : rel)}), and links don’t survive a move. Take it out first.");
            }
            files.Add(new MoveFile(tree, rel, f.Length, f.LastWriteTimeUtc));
        }
    }

    /// <summary>What is mounted under these places.</summary>
    public static Dictionary<string, string> DrivesOf(IEnumerable<string> paths)
    {
        var mounts = StorageCheck.ReadMounts();
        return paths.Distinct().ToDictionary(p => p, p => StorageCheck.MountOf(p, mounts) is { } m ? (m.Network ? $"{m.Source} on {m.Target}" : m.Target) : "");   // a local disk can come back as sdc instead of sdb
    }

    private static void AllThere(MoveJob j)
    {
        var now = DrivesOf(j.Drives.Keys);
        if (j.Drives.FirstOrDefault(d => now[d.Key] != d.Value).Key is { } gone)
        {
            throw new IOException($"the drive under {gone} isn't connected");
        }
        foreach (var dir in j.Drives.Keys.Append(j.Root))
        {
            // Asks the drive itself. "Does it exist" says no for a file on a NAS that is off, as if it were gone.
            using var e = Directory.EnumerateFileSystemEntries(dir).GetEnumerator();
            e.MoveNext();
        }
    }

    private async Task DoAsync(string id, CancellationToken ct, CancellationToken stopping)
    {
        if (Get(id).MayCancel)
        {
            if (!await CopyAsync(id, ct))
            {
                return;
            }
            // From here on it is finished, whatever anyone presses. Each step can be done twice.
            if (!Set(id, j => j with { State = "settling" }))
            {
                return;
            }
        }
        ct = stopping;
        var job = Get(id);
        if (job.State == "settling")
        {
            await Patiently(id, () =>
            {
                AllThere(job);
                Place(job);
                return Task.CompletedTask;
            }, ct);
            TryDelete(StageOf(job));
            Dictionary<string, string> ids;
            while (true)
            {
                try
                {
                    ids = await Steadily(job, () => _world.CarryAsync(job, ct), ct);
                    break;
                }
                catch (MoveFailed)
                {
                    try
                    {
                        AllThere(job);
                    }
                    catch (IOException)
                    {
                        // No wonder Jellyfin doesn't see it.
                        await Patiently(id, () =>
                        {
                            AllThere(job);
                            return Task.CompletedTask;
                        }, ct);
                        continue;
                    }
                    Withdraw(job);
                    throw;
                }
            }
            AppLog.Info($"move: {job.Title}: Jellyfin has it in its new place");
            await UnwatchedAsync(job, ct);
            try
            {
                await Steadily(job, async () =>
                {
                    await _world.LastLookAsync(job with { Ids = ids }, ct);
                    return true;
                }, ct);
            }
            catch (MoveFailed)
            {
                Withdraw(job);
                throw;
            }
            lock (_gate)
            {
                Remember(_ids, ids);
            }
            Set(id, j => j with { State = "removing", Ids = ids });
        }
        job = Get(id);
        string? left = null;
        try
        {
            await Patiently(id, async () =>
            {
                AllThere(job);
                left = await RemoveAsync(job, ct);
                AllThere(job);   // or it dropped out halfway, and what seems gone isn't
            }, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            left = $"It’s in its new place, but not all of the original could be deleted: {e.Message}";
        }
        try
        {
            await Steadily(job, async () =>
            {
                await _world.GoneAsync(job, ct);
                return true;
            }, ct);
        }
        catch (MoveFailed e)
        {
            AppLog.Warn($"move: {job.Title}: {e.Message}");
            left ??= "It’s in its new place, but tidying up in the library didn’t finish. Until the next library scan it may be listed twice.";
        }
        Set(id, j => j with { State = "done", Ready = [], Ids = [], Note = left, Ended = DateTime.UtcNow });
        AppLog.Info($"move: {job.Title}: {job.Files} files are now in {string.Join(", ", job.Trees.Select(t => t.To))}");
    }

    /// <summary>A title can move more than once, and back again.</summary>
    internal static void Remember(Dictionary<string, string> all, IReadOnlyDictionary<string, string> moved)
    {
        foreach (var (was, now) in all.ToList())
        {
            if (moved.TryGetValue(now, out var next))
            {
                all[was] = next;
            }
        }
        foreach (var (was, now) in moved)
        {
            all[was] = now;
        }
        foreach (var now in moved.Values)
        {
            all.Remove(now);
        }
    }

    /// <summary>Makes the whole copy in the staging folder. False when it was cancelled.</summary>
    private async Task<bool> CopyAsync(string id, CancellationToken ct)
    {
        for (var round = 0; ; round++)
        {
            var job = Get(id);
            var (files, folders) = (new List<MoveFile>(), new List<(int Tree, string Path)>());
            await Patiently(id, () =>
            {
                AllThere(job);
                (files, folders) = List(job.Trees);
                return Task.CompletedTask;
            }, ct);
            foreach (var t in job.Trees.Where(t => Path.Exists(t.To)))
            {
                throw new MoveFailed($"There’s already something called {Path.GetFileName(t.To)} in {Path.GetDirectoryName(t.To)}.");
            }
            foreach (var t in job.Trees)
            {
                if (await _world.OpenAsync(t, ct) is { } shut)
                {
                    throw new MoveFailed(shut);
                }
            }
            var ready = job.Ready.Where(r => files.Contains(r) && Right(Stage(job, r.Tree), r)).ToList();
            var todo = files.Except(ready).ToList();
            if (round > 0 && todo.Count == 0 && job.Ready.Count == files.Count)
            {
                return true;
            }
            if (round > 4)
            {
                throw new MoveFailed("The files keep changing while they are copied. Try again when nothing else is working on them.");
            }
            if (!Set(id, j => j with { State = "copying", Size = files.Sum(f => f.Size), Files = files.Count, Ready = ready }))
            {
                return false;
            }
            lock (_gate)
            {
                _done = ready.Sum(f => f.Size);
                Restart();
            }
            await Patiently(id, () =>
            {
                Directory.CreateDirectory(StageOf(job));
                _world.Own(StageOf(job), true);
                foreach (var f in folders)
                {
                    var dir = In(Stage(job, f.Tree), f.Path);
                    Directory.CreateDirectory(dir);
                    _world.Own(dir, true);
                }
                return Task.CompletedTask;
            }, ct);
            var linked = false;
            for (var i = 0; i < todo.Count; i++)
            {
                var f = todo[i];
                var (from, to) = (In(job.Trees[f.Tree].From, f.Path), In(Stage(job, f.Tree), f.Path));
                var lost = new Lost();
                await Patiently(id, async () =>
                {
                    await StandAsideAsync(ct);
                    AllThere(job);
                    TryDelete(to);
                    // On the same disk nothing has to be copied: the file gets a second name, and the first one goes at the end.
                    if ((i == 0 || linked) && link(from, to) == 0)
                    {
                        linked = true;
                        Did(f.Size);
                        return;
                    }
                    if (i == 0 && Ingest.FreeBytes(job.Root) is { } free && free < todo.Sum(x => x.Size) + Spare)
                    {
                        throw new MoveFailed($"There isn’t enough room: it needs {Ingest.Gb(todo.Sum(x => x.Size))}, and {job.Root} has {Ingest.Gb(free)} free.");
                    }
                    await CopyAsync(from, to, f, job.Root, lost, ct);
                    _world.Own(to, false);
                }, ct);
                if (!Set(id, j => j with { State = "copying", Ready = [.. j.Ready, f] }))
                {
                    return false;
                }
            }
            await UnwatchedAsync(job, ct);
            // Then once more from the top: was anything added or changed in the meantime?
        }
    }

    /// <summary>Kept free on the disk it goes to.</summary>
    private const long Spare = 256L * 1024 * 1024;

    /// <summary>Is the copy made before a restart still there, whole?</summary>
    private static bool Right(string stage, MoveFile f) => new FileInfo(In(stage, f.Path)) is { Exists: true } x && x.Length == f.Size;

    private void Did(long bytes)
    {
        lock (_gate)
        {
            _done += bytes;
        }
    }

    private void Restart()
    {
        // Under the lock: time spent waiting says nothing about the speed.
        (_speedFrom, _speedSince) = (_done, DateTime.UtcNow);
    }

    /// <summary>One file, read back from the disk and compared with what was read from the original.</summary>
    private async Task CopyAsync(string from, string to, MoveFile f, string root, Lost lost, CancellationToken ct)
    {
        var start = _done;
        for (var again = false; ; again = true)
        {
            long both = 0;   // reading it back is the other half
            string? differs;
            try
            {
                differs = await Steady.CopyAsync(from, to, f.Size, n =>
                {
                    lock (_gate)
                    {
                        _done = start + Math.Min(f.Size, (both += n) / 2);
                    }
                }, () => StandAsideAsync(ct), ct);
            }
            catch (Exception e)
            {
                lock (_gate)
                {
                    _done = start;
                    Restart();
                }
                if (e is IOException && !Final(e))
                {
                    AppLog.Warn($"move: copying {from} to {to}: {e.Message}");
                    if (++lost.Times >= 3)
                    {
                        throw new MoveFailed($"{Path.GetFileName(from)} couldn’t be copied to {root}: {e.Message.TrimEnd('.')}. Lightcone tried {lost.Times} times. If that is a NAS, Settings › Storage shows if its connection can lose data. The original is untouched.");
                    }
                }
                throw;
            }
            if (differs == null)
            {
                lock (_gate)
                {
                    _done = start + f.Size;
                }
                break;
            }
            AppLog.Warn($"move: the copy of {from} isn't the same as the original{(again ? ", again" : "")}: {differs}");
            lock (_gate)
            {
                _done = start;
            }
            if (again)
            {
                throw new MoveFailed($"The copy of {Path.GetFileName(from)} came out different from the original, twice: {differs}. The original is untouched.");
            }
        }
        File.SetLastWriteTimeUtc(to, f.Written);
    }

    /// <summary>How often a file went wrong halfway. A drive that is off is waited for; one that keeps losing things isn't.</summary>
    private sealed class Lost
    {
        public int Times;
    }

    private async Task StandAsideAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (DateTime.UtcNow - _asked < Beat)
        {
            return;
        }
        while (true)
        {
            bool busy;
            try
            {
                busy = await _world.BusyAsync(false, ct);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException || e is TaskCanceledException && !ct.IsCancellationRequested)
            {
                busy = false;   // Jellyfin is away: nobody is watching through it, and copying harms nothing
            }
            _asked = DateTime.UtcNow;
            if (!busy)
            {
                break;
            }
            SteppedAside = true;
            await Task.Delay(Beat, ct);
        }
        if (SteppedAside)
        {
            SteppedAside = false;
            lock (_gate)
            {
                Restart();
            }
        }
    }

    /// <summary>Nobody's film is taken away under them. Not knowing counts as watched.</summary>
    private async Task UnwatchedAsync(MoveJob job, CancellationToken ct)
    {
        for (var told = false; ; told = true)
        {
            try
            {
                if (!await _world.BusyAsync(true, ct))
                {
                    return;
                }
            }
            catch (Exception e) when (e is HttpRequestException or JsonException || e is TaskCanceledException && !ct.IsCancellationRequested)
            {
            }
            if (!told && Get(job.Id).MayCancel)
            {
                Set(job.Id, j => j with { State = "waiting" });
            }
            await Task.Delay(Beat, ct);
        }
    }

    private static void Place(MoveJob job)
    {
        if (Enumerable.Range(0, job.Trees.Count).FirstOrDefault(i => Path.Exists(Stage(job, i)) && Path.Exists(job.Trees[i].To), -1) is >= 0 and var taken)
        {
            // What had its new name already goes back out of sight, and then away with the rest.
            for (var i = 0; i < job.Trees.Count; i++)
            {
                if (!Path.Exists(Stage(job, i)) && Path.Exists(job.Trees[i].To))
                {
                    Directory.Move(job.Trees[i].To, Stage(job, i));
                }
            }
            var to = job.Trees[taken].To;
            throw new MoveFailed($"Something called {Path.GetFileName(to)} turned up in {Path.GetDirectoryName(to)}. The original is untouched.");
        }
        for (var i = 0; i < job.Trees.Count; i++)
        {
            var (from, to) = (Stage(job, i), job.Trees[i].To);
            if (Directory.Exists(from))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                Directory.Move(from, to);
            }
            else if (File.Exists(from))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Move(from, to, overwrite: false);
            }
            else if (!Path.Exists(to))
            {
                throw new MoveFailed("The copy isn’t there any more. The original is untouched.");
            }
        }
    }

    /// <summary>Takes the copy away again. Only what was copied, and only while the original is there.</summary>
    private static void Withdraw(MoveJob job)
    {
        foreach (var f in job.Ready.Where(f => File.Exists(In(job.Trees[f.Tree].From, f.Path))))
        {
            TryDelete(In(job.Trees[f.Tree].To, f.Path));
        }
        foreach (var t in job.Trees)
        {
            Prune(t.To);
        }
    }

    /// <summary>Removes the originals of what was copied, and the folders that are empty then. Returns what stayed, if anything.</summary>
    private async Task<string?> RemoveAsync(MoveJob job, CancellationToken ct)
    {
        foreach (var t in job.Trees.Where(t => Path.Exists(t.From)))
        {
            if (await _world.OpenAsync(t, ct) is { } shut)
            {
                return $"It’s in its new place, but the original could not be deleted: {shut}";
            }
        }
        var changed = 0;
        foreach (var f in job.Ready)
        {
            var (from, to) = (new FileInfo(In(job.Trees[f.Tree].From, f.Path)), new FileInfo(In(job.Trees[f.Tree].To, f.Path)));
            if (!from.Exists)
            {
                continue;
            }
            // The last look before something goes for good.
            if (!to.Exists || to.Length != f.Size || from.Length != f.Size || from.LastWriteTimeUtc != f.Written)
            {
                changed++;
                continue;
            }
            try
            {
                from.Delete();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && Final(e))
            {
                changed++;
            }
        }
        foreach (var t in job.Trees)
        {
            Prune(t.From);
        }
        return changed > 0 || job.Trees.Any(t => Path.Exists(t.From)) ? $"Not all of the original could be taken away, because something changed at the last moment or Lightcone may not delete it. What is left is in {Path.GetDirectoryName(job.Trees[0].From)}." : null;
    }

    private static void Prune(string dir)
    {
        if (!Directory.Exists(dir))
        {
            return;
        }
        foreach (var d in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).Append(dir).ToList())
        {
            if (!Directory.EnumerateFileSystemEntries(d).Any())
            {
                Directory.Delete(d);
            }
        }
    }

    // ------------------------------------------------------------------ drives and Jellyfin that go away

    /// <summary>A NAS that drops out gets time to come back; then the step is done again.</summary>
    private async Task Patiently(string id, Func<Task> step, CancellationToken ct)
    {
        var (since, was) = ((DateTime?)null, (string?)null);
        while (true)
        {
            try
            {
                await step();
                if (was is { } s)
                {
                    Set(id, j => j.State == "away" ? j with { State = s } : j);
                }
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && !Final(e) && DateTime.UtcNow - (since ??= DateTime.UtcNow) < Patience)
            {
                if (was == null)
                {
                    AppLog.Info($"move: waiting for a drive: {e.Message}");
                    var state = Get(id).State;
                    was = state;
                    if (Get(id).MayCancel)
                    {
                        Set(id, j => j with { State = "away" });
                    }
                }
                await Task.Delay(Beat * 2, ct);
            }
        }
    }

    /// <summary>Waits for Jellyfin when it's away. When it is there and keeps refusing, waiting won't help.</summary>
    private async Task<T> Steadily<T>(MoveJob job, Func<Task<T>> step, CancellationToken ct)
    {
        var refused = 0;
        for (var wait = 1; ; wait = Math.Min(wait * 2, 24))
        {
            try
            {
                return await step();
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or IOException || e is TaskCanceledException && !ct.IsCancellationRequested)
            {
                if ((e is JsonException || e is HttpRequestException { StatusCode: { } code } && (int)code is not (429 or 502 or 503 or 504)) && ++refused >= 3)
                {
                    AppLog.Error($"move: {job.Title}: given up: {e.Message}");
                    throw new MoveFailed($"Jellyfin kept giving an error while the title got its new place, so the copy was taken away again. The original is untouched. The error: {e.Message}");
                }
                AppLog.Warn($"move: {job.Title}: trying again: {e.Message}");
                await Task.Delay(Beat * wait, ct);
            }
        }
    }

    /// <summary>A full disk, a name the other side won't take and a closed door don't get better by waiting.</summary>
    private static bool Final(Exception e) => e is UnauthorizedAccessException or PathTooLongException || (e.HResult & 0xFFFF) is 28 or 122 or 22 or 36 or 30 or 27 or 13 or 1;

    private static string Say(Exception e) => "The original is untouched. " + (e is UnauthorizedAccessException || (e.HResult & 0xFFFF) is 13 or 1 or 30 ? "Lightcone isn’t allowed to write there. Settings › Storage shows why and what to do."
        : (e.HResult & 0xFFFF) is 28 or 122 ? "The disk it was going to is full."
        : (e.HResult & 0xFFFF) is 22 or 36 ? "The other disk doesn’t take one of the names, for example because of a : or a ? in it."
        : (e.HResult & 0xFFFF) is 27 ? "One of the files is too big for the kind of disk it was going to."
        : e is IOException ? "The drive stopped answering and didn’t come back." : "Something went wrong. The log has the details.");

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
            else
            {
                File.Delete(path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int link([MarshalAs(UnmanagedType.LPUTF8Str)] string from, [MarshalAs(UnmanagedType.LPUTF8Str)] string to);
}
