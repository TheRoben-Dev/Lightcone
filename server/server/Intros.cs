using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <param name="By">"chapter" when the file names it, "sound" when it was heard.</param>
public sealed record IntroSpan(double Start, double End, string By);

/// <summary>What was found in a file of this size and date. Another size or date, and it is listened to again.</summary>
/// <param name="ItemId">Jellyfin's id of the episode.</param>
/// <param name="With">How many other episodes there were to compare it with. More later on, and it is done again.</param>
/// <param name="Tries">How often the file couldn't be read.</param>
public sealed record IntroResult(string ItemId, long Size, DateTime Written, double Length, IntroSpan? Intro, IntroSpan? Credits, int With, int Tries = 0);

/// <summary>What it asks of the rest of the server.</summary>
public interface IIntroWorld
{
    /// <summary>Is someone watching, or is the machine or a drive at other work? Then this waits.</summary>
    Task<bool> BusyAsync(CancellationToken ct);

    /// <summary>Every movie and episode, the newest first; or one title's.</summary>
    Task<List<CheckFile>> ListAsync(string? titleId, CancellationToken ct);
}

/// <summary>
/// Finds where the intro and the end credits of every episode are (intros.json). The sound of a title song is the
/// same in every episode, so it listens to the start and the end of each and looks for what its neighbours in the
/// season have too. Chapters that say where they are go first. One file at a time, and not while anyone watches.
/// It only ever reads.
/// </summary>
public sealed class Intros
{
    private sealed record Saved(bool Enabled, Dictionary<string, IntroResult> Files, HashSet<string> Off);
    private sealed record Season(string Show, int Number, List<(CheckFile File, int Episode)> Episodes)
    {
        public Queue<(CheckFile File, int Episode)>? Todo { get; set; }
    }
    private sealed record Probe(double Length, IReadOnlyList<Chapter> Chapters, bool Sound);

    /// <summary>How many neighbours an episode is compared with, and how many of them it takes to be sure.</summary>
    private const int Neighbours = 4, Enough = 3;
    private const double ShortestIntro = 15, LongestIntro = 180, ShortestCredits = 15;

    private readonly string _file;
    private readonly IIntroWorld _world;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly Dictionary<string, IntroResult> _results;
    private readonly HashSet<string> _off;
    private Dictionary<string, List<IntroResult>>? _byItem;
    private bool _enabled;
    private List<CheckFile>? _list;
    private readonly LinkedList<Season> _seasons = new();
    private readonly List<string> _soon = [];
    private readonly Dictionary<string, DateTime> _asked = [];
    private DateTime _listed, _saved;
    private bool _again;
    // What was heard, for the neighbours still to come. A season is done in order, so each file is read once.
    private readonly Dictionary<string, (Probe? Probe, uint[]? Head, uint[]? Tail)> _heard = [];
    private readonly Queue<string> _order = new();

    public TimeSpan Beat { get; init; } = TimeSpan.FromSeconds(5);
    /// <summary>A file younger than this may still be on its way in.</summary>
    public TimeSpan Settle { get; init; } = TimeSpan.FromMinutes(10);
    /// <summary>How long one file may take, not counting the time it stands still for someone.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan Round = TimeSpan.FromHours(2);

    public Intros(string file, IIntroWorld world)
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
            AppLog.Error($"intros: intros.json can't be read, starting over ({e.Message})");
        }
        _enabled = s?.Enabled ?? true;
        _results = s?.Files ?? [];
        _off = s?.Off ?? [];
    }

    // ------------------------------------------------------------------ what players and admins see

    public bool Enabled { get { lock (_gate) { return _enabled; } } }
    /// <summary>The episodes as they were listed last; null before the first time.</summary>
    public IReadOnlyList<CheckFile>? Files { get { lock (_gate) { return _list; } } }
    public bool Waiting { get; private set; }
    public CheckFile? Now { get; private set; }
    public IntroResult? Of(CheckFile f) { lock (_gate) { return _results.GetValueOrDefault(f.Path); } }
    public bool IsOff(string showId) { lock (_gate) { return _off.Contains(showId); } }

    /// <summary>Where to skip in an episode. Times only count for a file of the same length: it may have been replaced.</summary>
    public IReadOnlyList<Marker> Markers(string itemId, string? showId, double? length)
    {
        lock (_gate)
        {
            if (showId != null && _off.Contains(showId))
            {
                return [];
            }
            _byItem ??= _results.Values.GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => g.ToList());
            var r = _byItem.GetValueOrDefault(itemId)?.Where(r => length is not > 0 || Math.Abs(r.Length - length.Value) <= 5).MinBy(r => Math.Abs(r.Length - (length ?? r.Length)));
            return r == null ? [] : Markers(r.Intro, r.Credits, r.Length);
        }
    }

    internal static List<Marker> Markers(IntroSpan? intro, IntroSpan? credits, double length)
    {
        var l = new List<Marker>();
        if (intro != null)
        {
            l.Add(new Marker(Marker.Intro, intro.Start, intro.End));
        }
        if (credits != null)
        {
            // Nothing but a logo after them: the next episode can come.
            l.Add(new Marker(Marker.Credits, credits.Start, credits.End, length - credits.End < 15));
        }
        return l;
    }

    public void Set(bool enabled)
    {
        lock (_gate)
        {
            _enabled = enabled;
            Save(true);
        }
        _wake.Release();
    }

    /// <summary>Found in the wrong place: no skipping in this show.</summary>
    public void TurnOff(string showId, bool off)
    {
        lock (_gate)
        {
            _ = off ? _off.Add(showId) : _off.Remove(showId);
            Save(true);
        }
    }

    /// <summary>Goes through the library again now, or starts one show over.</summary>
    public void Look(string? showId = null)
    {
        lock (_gate)
        {
            if (showId == null)
            {
                _again = true;
            }
            else
            {
                foreach (var f in _list?.Where(f => f.TitleId == showId) ?? [])
                {
                    _results.Remove(f.Path);
                }
                _byItem = null;
                _soon.Remove(showId);
                _soon.Add(showId);
                Save(true);
            }
        }
        _wake.Release();
    }

    /// <summary>Someone is at this show: it goes before the others, and new episodes are noticed.</summary>
    public void Soon(string showId)
    {
        lock (_gate)
        {
            if (!_enabled || _asked.TryGetValue(showId, out var at) && DateTime.UtcNow - at < TimeSpan.FromMinutes(20))
            {
                return;
            }
            _asked[showId] = DateTime.UtcNow;
            if (!_soon.Contains(showId))
            {
                _soon.Add(showId);
            }
        }
        _wake.Release();
    }

    /// <summary>Files have other places and ids now: what was found in them stays found.</summary>
    public void Moved(Func<string, string> place, IReadOnlyDictionary<string, string> ids)
    {
        string Id(string id) => ids.GetValueOrDefault(id, id);
        lock (_gate)
        {
            foreach (var (path, r) in _results.ToList())
            {
                _results.Remove(path);
                _results[place(path)] = r with { ItemId = Id(r.ItemId) };
            }
            foreach (var show in _off.Where(x => Id(x) != x).ToList())
            {
                _off.Remove(show);
                _off.Add(Id(show));
            }
            _list = _list?.Select(f => f with { Path = place(f.Path), Id = Id(f.Id), ItemId = Id(f.ItemId), TitleId = Id(f.TitleId) }).ToList();
            _byItem = null;
            _again = true;
            Save(true);
        }
        _wake.Release();
    }

    private void Save(bool now = false)
    {
        // Under the lock.
        if (now || DateTime.UtcNow - _saved > TimeSpan.FromSeconds(30))
        {
            _saved = DateTime.UtcNow;
            Json.Save(_file, new Saved(_enabled, _results, _off));
        }
    }

    // ------------------------------------------------------------------ the rounds

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RoundsAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                // Jellyfin restarting, mostly.
                AppLog.Warn($"intros: {e.GetType().Name}: {e.Message}");
                await Task.WhenAny(Task.Delay(TimeSpan.FromMinutes(1), ct));
            }
        }
        lock (_gate)
        {
            Save(true);
        }
    }

    private async Task RoundsAsync(CancellationToken ct)
    {
        while (true)
        {
            string? soon;
            bool list;
            lock (_gate)
            {
                list = _again || _list == null || DateTime.UtcNow - _listed > Round;
                soon = _soon.FirstOrDefault();
            }
            if (list)
            {
                lock (_gate)
                {
                    _again = false;
                }
                await ListAsync(ct);
                continue;
            }
            if (soon != null)
            {
                await SoonAsync(soon, ct);
                continue;
            }
            if (!Enabled || _seasons.First?.Value is not { } season)
            {
                Waiting = false;
                _heard.Clear();
                _order.Clear();
                lock (_gate)
                {
                    Save(true);
                }
                await _wake.WaitAsync(TimeSpan.FromMinutes(5), ct);
                continue;
            }
            season.Todo ??= Todo(season);
            if (season.Todo.Count == 0)
            {
                _seasons.RemoveFirst();
                continue;
            }
            if (!await QuietAsync(ct))
            {
                await _wake.WaitAsync(Beat * 6, ct);
                continue;
            }
            var (f, n) = season.Todo.Dequeue();
            Now = f;
            try
            {
                await ListenAsync(season, f, n, ct);
            }
            finally
            {
                Now = null;
            }
        }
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
        Waiting = busy;
        return !busy;
    }

    private async Task ListAsync(CancellationToken ct)
    {
        var all = (await _world.ListAsync(null, ct)).Where(f => f.Show).ToList();
        lock (_gate)
        {
            (_list, _listed) = (all, DateTime.UtcNow);
            // Forget what was deleted. A drive that is away takes the show's folder along, and then nothing is forgotten.
            var here = all.Select(f => f.Path).ToHashSet();
            foreach (var path in _results.Keys.Where(p => !here.Contains(p) && !Drives.Away(p) && Directory.Exists(Path.GetDirectoryName(Path.GetDirectoryName(p))) && !File.Exists(p)).ToList())
            {
                _results.Remove(path);
                _byItem = null;
            }
            Save(true);
        }
        _seasons.Clear();
        foreach (var s in Seasons(all))
        {
            _seasons.AddLast(s);
        }
    }

    private async Task SoonAsync(string show, CancellationToken ct)
    {
        var fresh = (await _world.ListAsync(show, ct)).Where(f => f.Show).ToList();
        lock (_gate)
        {
            _soon.Remove(show);
            _list = (_list ?? []).Where(f => f.TitleId != show).Concat(fresh).ToList();
        }
        foreach (var s in _seasons.Where(s => s.Show == show).ToList())
        {
            _seasons.Remove(s);
        }
        foreach (var s in Enumerable.Reverse(Seasons(fresh)))
        {
            _seasons.AddFirst(s);
        }
    }

    /// <summary>In the order they came in. Specials have no intro in common, and a file without a number has no neighbours.</summary>
    private static List<Season> Seasons(IEnumerable<CheckFile> files) =>
        files.Select(f => (File: f, At: NumberOf(f))).Where(x => x.At is { Season: > 0 })
            .GroupBy(x => (x.File.TitleId, x.At!.Value.Season))
            .Select(g => new Season(g.Key.TitleId, g.Key.Season, g.Select(x => (x.File, x.At!.Value.Episode)).OrderBy(x => x.Episode).ToList())).ToList();

    private static (int Season, int Episode)? NumberOf(CheckFile f) =>
        f.Part != null && Regex.Match(f.Part, @"^S(\d+)E(\d+)") is { Success: true } m ? (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)) : null;

    private static List<CheckFile> NeighboursOf(Season s, int episode) =>
        s.Episodes.Where(x => x.Episode != episode).DistinctBy(x => x.Episode).OrderBy(x => Math.Abs(x.Episode - episode)).ThenBy(x => x.Episode).Take(Neighbours).Select(x => x.File).ToList();

    private Queue<(CheckFile, int)> Todo(Season s)
    {
        var todo = new Queue<(CheckFile, int)>();
        foreach (var (f, n) in s.Episodes)
        {
            if (Drives.Away(f.Path) || Stat(f.Path) is not { } stat || DateTime.UtcNow - stat.Written is var age && age < Settle && age > TimeSpan.FromMinutes(-5))
            {
                continue;
            }
            var possible = Math.Min(Enough, NeighboursOf(s, n).Count);
            if (Of(f) is { } r && r.Size == stat.Size && r.Written == stat.Written && (r.Tries == 0 ? r.With >= possible : r.Tries >= 3))
            {
                continue;
            }
            todo.Enqueue((f, n));
        }
        return todo;
    }

    private static (long Size, DateTime Written)? Stat(string path)
    {
        try
        {
            return new FileInfo(path) is { Exists: true } f ? (f.Length, f.LastWriteTimeUtc) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ one episode

    private async Task ListenAsync(Season season, CheckFile f, int episode, CancellationToken ct)
    {
        if (Stat(f.Path) is not { } stat)
        {
            return;
        }
        var near = NeighboursOf(season, episode);
        var result = new IntroResult(f.ItemId, stat.Size, stat.Written, 0, null, null, near.Count);
        if (await ProbeAsync(f, ct) is not { Length: > 0 } p)
        {
            if (!Drives.Away(f.Path))
            {
                Keep(f, result with { Tries = (Of(f) is { } old && old.Size == stat.Size && old.Written == stat.Written ? old.Tries : 0) + 1 });
            }
            return;
        }
        var (intro, credits) = FromChapters(p.Chapters, p.Length, film: false);
        if (p.Sound && p.Length >= 300)
        {
            if (intro == null && await AgreedAsync(f, near, false, ShortestIntro, LongestIntro, ct) is { } head)
            {
                intro = new IntroSpan(Math.Round(head.From < 8 ? 0 : SoundMatch.Seconds(head.From), 2), Math.Round(SoundMatch.Seconds(head.To), 2), "sound");
            }
            if (credits == null && await AgreedAsync(f, near, true, ShortestCredits, TailOf(p.Length) * 0.95, ct) is { } tail)
            {
                var from = p.Length - TailOf(p.Length);
                credits = new IntroSpan(Math.Round(from + SoundMatch.Seconds(tail.From), 2), Math.Round(Math.Min(p.Length, from + SoundMatch.Seconds(tail.To)), 2), "sound");
            }
        }
        if (Drives.Away(f.Path))
        {
            return;   // it dropped out on the way: later
        }
        Keep(f, result with { Length = p.Length, Intro = intro, Credits = credits });
    }

    private async Task<(int From, int To)?> AgreedAsync(CheckFile f, List<CheckFile> near, bool tail, double least, double most, CancellationToken ct)
    {
        if (near.Count == 0 || await HearAsync(f, tail, ct) is not { Length: > 0 } mine)
        {
            return null;
        }
        var shared = new List<List<Shared>>();
        foreach (var o in near)
        {
            if (!Drives.Away(o.Path) && await HearAsync(o, tail, ct) is { Length: > 0 } theirs)
            {
                shared.Add(SoundMatch.Find(mine, theirs, least, ct));
            }
        }
        return SoundMatch.Agree(shared, most);
    }

    private void Keep(CheckFile f, IntroResult r)
    {
        lock (_gate)
        {
            _results[f.Path] = r;
            _byItem = null;
            Save();
        }
        AppLog.Info($"intros: {f.Title} {f.Part?.Split(' ')[0]}: intro {Say(r.Intro)}, credits {Say(r.Credits)}{(r.Tries > 0 ? $", can't be read (try {r.Tries})" : "")}");

        static string Say(IntroSpan? s) => s == null ? "none" : string.Create(CultureInfo.InvariantCulture, $"{s.Start:0}-{s.End:0} s by {s.By}");
    }

    /// <summary>How much of the start is listened to: title songs come late in some shows, after the first scene.</summary>
    internal static double HeadOf(double length) => Math.Min(length * 0.35, 720);
    internal static double TailOf(double length) => Math.Min(length * 0.25, 300);

    /// <summary>What the file itself says, from the names of its chapters.</summary>
    public static (IntroSpan? Intro, IntroSpan? Credits) FromChapters(IReadOnlyList<Chapter> chapters, double length, bool film)
    {
        const RegexOptions o = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        double End(int i) => i + 1 < chapters.Count ? chapters[i + 1].Start : length;
        IntroSpan? Named(string names, Func<double, double, bool> ok, bool last = false)
        {
            var hits = Enumerable.Range(0, chapters.Count).Where(i => chapters[i].Title is { } t && Regex.IsMatch(t.Trim(), $"^(?:{names})$", o) && ok(chapters[i].Start, End(i))).ToList();
            return hits.Count == 0 ? null : (last ? hits[^1] : hits[0]) is var at ? new IntroSpan(chapters[at].Start, End(at), "chapter") : null;
        }
        bool Early(double s, double e) => s < length / 2 && e - s is >= 10 and <= 240;
        var credits = Named(@"(?:end(?:ing)?|closing|final) (?:credits?|titles?|theme|song)|credits?(?: roll)?|outro|ending(?: theme)?|ed ?\d*|ncs?ed ?\d*", (s, e) => s > length * 0.6 && e - s >= 10, last: true);
        // "Intro" is now and then the scene before the titles: a better name goes first. A film's opening is the film.
        var intro = film ? null : Named(@"opening(?: credits?| titles?| theme| song)?|op ?\d*|(?:main )?titles?(?: sequence| credits?)?|theme(?: song)?", Early) ?? Named("intro(?:duction)?", Early);
        return (intro, credits);
    }

    // ------------------------------------------------------------------ listening

    private void Remember(string path, Func<(Probe? Probe, uint[]? Head, uint[]? Tail), (Probe?, uint[]?, uint[]?)> how)
    {
        if (!_heard.TryGetValue(path, out var h))
        {
            _order.Enqueue(path);
            while (_order.Count > 40)
            {
                _heard.Remove(_order.Dequeue());
            }
        }
        _heard[path] = how(h);
    }

    private async Task<Probe?> ProbeAsync(CheckFile f, CancellationToken ct)
    {
        if (_heard.GetValueOrDefault(f.Path).Probe is { } known)
        {
            return known;
        }
        var (code, bytes) = await RunAsync("ffprobe", ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", "-show_chapters", f.Path], ct);
        if (code != 0)
        {
            return null;
        }
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        var length = root.TryGetProperty("format", out var x) && x.TryGetProperty("duration", out var d) && double.TryParse(d.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
        var sound = root.TryGetProperty("streams", out var ss) && ss.EnumerateArray().Any(s => s.TryGetProperty("codec_type", out var t) && t.GetString() == "audio");
        var p = new Probe(length, Streams.ParseChapters(root), sound);
        Remember(f.Path, h => (p, h.Head, h.Tail));
        return p;
    }

    /// <summary>The fingerprints of the start or the end. Empty when there is nothing to hear.</summary>
    private async Task<uint[]?> HearAsync(CheckFile f, bool tail, CancellationToken ct)
    {
        var known = _heard.GetValueOrDefault(f.Path);
        if ((tail ? known.Tail : known.Head) is { } had)
        {
            return had;
        }
        if (await ProbeAsync(f, ct) is not { Length: > 0, Sound: true } p)
        {
            return null;
        }
        var heard = await FingerprintAsync(f.Path, tail ? p.Length - TailOf(p.Length) : 0, tail ? TailOf(p.Length) : HeadOf(p.Length), ct);
        Remember(f.Path, h => tail ? (h.Probe, h.Head, heard) : (h.Probe, heard, h.Tail));
        return heard;
    }

    internal async Task<uint[]> FingerprintAsync(string path, double from, double length, CancellationToken ct)
    {
        List<string> a = ["-hide_banner", "-loglevel", "error", "-nostdin", "-threads", "1"];
        if (from > 0)
        {
            a.AddRange(["-ss", Num(from)]);
        }
        // Sound that starts later than the picture gets silence in front, so the times are the film's.
        a.AddRange(["-t", Num(length), "-i", path, "-map", "0:a:0", "-vn", "-sn", "-dn", "-af", "aresample=11025:async=1:first_pts=0", "-ac", "1", "-f", "chromaprint", "-fp_format", "raw", "pipe:1"]);
        var (_, bytes) = await RunAsync("ffmpeg", a, ct);
        return MemoryMarshal.Cast<byte, uint>(bytes.AsSpan(0, bytes.Length / 4 * 4)).ToArray();
    }

    private static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Runs a tool out of everyone's way: last in line for the processor, and standing still while someone watches.</summary>
    private async Task<(int Code, byte[] Out)> RunAsync(string tool, IEnumerable<string> args, CancellationToken ct)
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
        var manners = StandBackAsync(p, over);
        try
        {
            using var data = new MemoryStream();
            var errors = p.StandardError.ReadToEndAsync(over.Token);
            await p.StandardOutput.BaseStream.CopyToAsync(data, over.Token);
            await errors;
            await p.WaitForExitAsync(over.Token);
            return (p.ExitCode, data.ToArray());
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            AppLog.Warn($"intros: {tool} took too long");
            return (-1, []);
        }
        finally
        {
            Shrinker.Kill(p);
            over.Cancel();
            await manners;
        }
    }

    private async Task StandBackAsync(Process p, CancellationTokenSource over)
    {
        var (still, ran) = (false, TimeSpan.Zero);
        try
        {
            while (true)
            {
                await Task.Delay(Beat, over.Token);
                var stop = !await QuietAsync(over.Token);
                if (stop != still && !p.HasExited)
                {
                    Shrinker.Signal(p.Id, stop ? 19 : 18);   // SIGSTOP, SIGCONT
                    still = stop;
                }
                ran += still ? TimeSpan.Zero : Beat;
                if (ran > Patience)
                {
                    over.Cancel();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
