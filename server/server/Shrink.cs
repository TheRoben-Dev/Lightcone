using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>A sound track as the space saver sees it.</summary>
/// <param name="Bitrate">Bits per second; 0 when nobody knows.</param>
public sealed record ShrinkSound(int Index, string Codec, int Channels, long Bitrate, string? Title = null);

/// <summary>What is needed to know how small a file can get. Read from Jellyfin for the estimate and from the file itself before converting.</summary>
public sealed record ShrinkFacts(string Container, long Size, double Duration, string VideoCodec, int Width, int Height, double Fps, bool TenBit, string? Transfer, bool Interlaced, int? DvProfile, int? DvBase,
    IReadOnlyList<ShrinkSound> Sound);

/// <param name="Why">Set when the file is better left alone.</param>
public sealed record ShrinkPlan(string? Why, int Width, int Height, long VideoBitrate, long Expected);

/// <param name="Target">"same" (keep the resolution), "1080" or "720".</param>
/// <param name="State">queued, converting, checking, waiting (someone is watching it), swapping, done, skipped, failed or cancelled.</param>
/// <param name="TitleId">Jellyfin's id of the movie or show; <paramref name="ItemId"/> of the movie or episode; <paramref name="VersionId"/> of this very file.</param>
public sealed record ShrinkJob(string Id, string TitleId, string ItemId, string VersionId, string Title, string? Part, string Path, string Target, string By, DateTime Added, string State,
    long Before, long Expected, double Duration, long? After = null, string? Error = null, DateTime? Ended = null)
{
    public bool Open => State is "queued" or "converting" or "checking" or "waiting" or "swapping";
}

/// <summary>What the space saver asks of the rest of the server.</summary>
public interface IShrinkWorld
{
    /// <summary>Is someone playing this right now? Throws when it can't be known.</summary>
    Task<bool> WatchedAsync(ShrinkJob job, CancellationToken ct);

    /// <summary>Is someone's stream being converted as they watch? That goes first.</summary>
    Task<bool> LiveAsync(CancellationToken ct);

    /// <summary>Makes sure files can be replaced in this folder. Null when they can, else why not.</summary>
    Task<string?> OpenFolderAsync(string dir, CancellationToken ct);

    void Own(string file);

    /// <summary>The file has changed: everything that remembers what was in it looks again.</summary>
    Task SwappedAsync(ShrinkJob job);
}

/// <summary>
/// Makes smaller copies of movies and episodes and puts them in the originals' place, one file at a time
/// (shrink.json). The original goes only after its copy passed every check, and the copy takes its exact
/// name: Jellyfin knows a title by its path, so what people watched, rated and saved stays with it.
/// </summary>
public sealed class Shrinker
{
    private sealed record Saved(bool Paused, List<ShrinkJob> Jobs, long Freed = 0);

    private const string Render = "/dev/dri/renderD128";
    private readonly string _file;
    private readonly string _hw;
    private readonly IShrinkWorld _world;
    private readonly object _gate = new();
    private readonly List<ShrinkJob> _jobs;
    private readonly SemaphoreSlim _wake = new(0);
    private long _freed;
    private bool _paused;
    private string? _encoder;
    private CancellationTokenSource? _stop;   // the current file's
    private string? _current;
    private double _progress;
    private readonly Stopwatch _active = new();
    private double _rate;   // seconds of work per second of film, from the last file

    /// <summary>How often a running conversion looks whether it should step aside.</summary>
    public TimeSpan Beat { get; init; } = TimeSpan.FromSeconds(5);

    public Shrinker(string file, string hwAccel, IShrinkWorld world)
    {
        _file = file;
        _hw = hwAccel;
        _world = world;
        Saved? s = null;
        try
        {
            s = File.Exists(file) ? JsonSerializer.Deserialize<Saved>(File.ReadAllText(file), Json.Options) : null;
        }
        catch (JsonException e)
        {
            AppLog.Error($"shrink: shrink.json can't be read ({e.Message})");
        }
        _jobs = s?.Jobs ?? [];
        _paused = s?.Paused ?? false;
        _freed = s?.Freed ?? 0;
    }

    public IReadOnlyList<ShrinkJob> Jobs { get { lock (_gate) { return _jobs.ToList(); } } }
    public bool Paused { get { lock (_gate) { return _paused; } } }
    /// <summary>Bytes freed since the space saver was first used.</summary>
    public long Freed { get { lock (_gate) { return _freed; } } }
    /// <summary>The real size of a file this has replaced, or null for any other file.</summary>
    public long? SizeNow(string path)
    {
        lock (_gate)
        {
            if (!_jobs.Any(j => j.State == "done" && j.Path == path))
            {
                return null;
            }
        }
        try
        {
            return !Drives.Away(path) && new FileInfo(path) is { Exists: true } f ? f.Length : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A live conversion has the graphics chip: ours stands still.</summary>
    public bool SteppedAside { get; private set; }
    /// <summary>"vaapi", "nvenc" or "cpu"; null until the first file was started.</summary>
    public string? Encoder => _encoder;
    public (string Id, double Progress, double? Left)? Current
    {
        get
        {
            lock (_gate)
            {
                if (_current is not { } id || _jobs.FirstOrDefault(j => j.Id == id) is not { } job)
                {
                    return null;
                }
                // The first moments say nothing about the rest.
                double? left = job.State is "converting" or "checking" && _progress > 0.01 && _active.Elapsed.TotalSeconds > 5 ? _active.Elapsed.TotalSeconds * (1 - _progress) / _progress : null;
                return (id, _progress, left);
            }
        }
    }

    /// <summary>Seconds until the queue is empty, once one file's speed is known.</summary>
    public double? QueueLeft
    {
        get
        {
            var now = Current;
            lock (_gate)
            {
                var job = now is { } n ? _jobs.First(j => j.Id == n.Id) : null;
                var rate = _rate > 0 ? _rate : now?.Left is { } l && job!.Duration > 0 ? (l + _active.Elapsed.TotalSeconds) / job.Duration : 0;
                return rate <= 0 ? null : (now?.Left ?? 0) + _jobs.Where(j => j.State == "queued").Sum(j => j.Duration) * rate;
            }
        }
    }

    // ------------------------------------------------------------------ the queue

    /// <summary>Adds what isn't waiting already. Returns how many files were added.</summary>
    public int Add(IEnumerable<ShrinkJob> jobs)
    {
        var n = 0;
        lock (_gate)
        {
            foreach (var j in jobs)
            {
                if (_jobs.Any(x => x.Open && x.Path == j.Path))
                {
                    continue;
                }
                _jobs.RemoveAll(x => !x.Open && x.Path == j.Path);   // the last try's row makes room for this one
                _jobs.Add(j);
                n++;
            }
            while (_jobs.Count(x => !x.Open) > 300)
            {
                _jobs.Remove(_jobs.First(x => !x.Open));
            }
            Save();
        }
        _wake.Release();
        return n;
    }

    public void SetPaused(bool paused)
    {
        lock (_gate)
        {
            _paused = paused;
            Save();
        }
        _wake.Release();
    }

    /// <summary>Stops these files; null stops all. What was swapped already stays.</summary>
    public void Cancel(IReadOnlyCollection<string>? ids)
    {
        lock (_gate)
        {
            for (var i = 0; i < _jobs.Count; i++)
            {
                // Past its checks and on its way in: too late.
                if (_jobs[i].Open && _jobs[i].State != "swapping" && (ids == null || ids.Contains(_jobs[i].Id)))
                {
                    _jobs[i] = _jobs[i] with { State = "cancelled", Ended = DateTime.UtcNow };
                    if (_jobs[i].Id == _current)
                    {
                        _stop?.Cancel();
                    }
                }
            }
            Save();
        }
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

    /// <summary>Files have other places and ids now.</summary>
    public void Moved(Func<string, string> place, IReadOnlyDictionary<string, string> ids)
    {
        string Id(string id) => ids.GetValueOrDefault(id, id);
        lock (_gate)
        {
            for (var i = 0; i < _jobs.Count; i++)
            {
                var j = _jobs[i];
                _jobs[i] = j with { Path = place(j.Path), TitleId = Id(j.TitleId), ItemId = Id(j.ItemId), VersionId = Id(j.VersionId) };
            }
            Save();
        }
    }

    private void Save() => Json.Save(_file, new Saved(_paused, _jobs, _freed));

    /// <summary>False when the job was cancelled meanwhile.</summary>
    private bool Set(string id, Func<ShrinkJob, ShrinkJob> how)
    {
        lock (_gate)
        {
            var i = _jobs.FindIndex(j => j.Id == id);
            if (i < 0 || !_jobs[i].Open)
            {
                return false;
            }
            _jobs[i] = how(_jobs[i]);
            Save();
            return true;
        }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        Recover();
        while (!ct.IsCancellationRequested)
        {
            ShrinkJob? job;
            lock (_gate)
            {
                job = _paused ? null : _jobs.FirstOrDefault(j => j.State == "queued");
                if (job != null)
                {
                    _current = job.Id;
                    _progress = 0;
                    _active.Reset();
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
            var part = PartOf(job);
            try
            {
                await DoAsync(job, part, _stop!.Token);
            }
            catch (OperationCanceledException)
            {
                // Cancelled, or the server is stopping: then the file stays open and starts over next time.
            }
            catch (Left e)
            {
                AppLog.Info($"shrink: left {job.Path}: {e.Message}");
                Set(job.Id, j => j with { State = "skipped", Error = e.Message, Ended = DateTime.UtcNow });
            }
            catch (Exception e)
            {
                AppLog.Warn($"shrink: {job.Path}: {e.GetType().Name}: {e.Message}");
                Set(job.Id, j => j with { State = "failed", Error = e is Failed ? e.Message : "Something went wrong, so the original was kept. The log has the details.", Ended = DateTime.UtcNow });
            }
            finally
            {
                TryDelete(part);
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

    /// <summary>After a restart: what was under way starts over, and half-made copies go.</summary>
    private void Recover()
    {
        lock (_gate)
        {
            for (var i = 0; i < _jobs.Count; i++)
            {
                var j = _jobs[i];
                if (!j.Open || j.State == "queued")
                {
                    continue;
                }
                var part = PartOf(j);
                // Stopped between the swap and writing it down.
                if (j is { State: "swapping", After: { } after } && !File.Exists(part) && new FileInfo(j.Path) is { Exists: true } f && f.Length == after)
                {
                    _jobs[i] = j with { State = "done", Ended = DateTime.UtcNow };
                    _freed += j.Before - after;
                    _ = _world.SwappedAsync(j);
                    continue;
                }
                TryDelete(part);
                _jobs[i] = j with { State = "queued", After = null };
            }
            Save();
        }
    }

    /// <summary>The copy while it is made: next to the original (the same disk), with a name Jellyfin doesn't take for a video.</summary>
    internal static string PartOf(ShrinkJob j) => Path.Combine(Path.GetDirectoryName(j.Path)!, $".lightcone-{j.Id}.part");

    // ------------------------------------------------------------------ one file

    /// <summary>Nothing is wrong, but this file is better left as it is.</summary>
    private sealed class Left(string why) : Exception(why);
    private sealed class Failed(string why) : Exception(why);

    private async Task DoAsync(ShrinkJob job, string part, CancellationToken ct)
    {
        var original = new FileInfo(job.Path);
        if (!original.Exists)
        {
            throw new Failed("The file isn’t there any more.");
        }
        var (size, written) = (original.Length, original.LastWriteTimeUtc);
        var facts = await ProbeAsync(job.Path, ct) ?? throw new Failed("This file can’t be read.");
        if (!Fits(job.Path))
        {
            facts = facts with { Container = "" };
        }
        var plan = Plan(facts, job.Target);
        if (plan.Why != null)
        {
            throw new Left(plan.Why);
        }
        if (await _world.OpenFolderAsync(original.DirectoryName!, ct) is { } locked)
        {
            throw new Failed(locked);
        }
        if (new DriveInfo(original.DirectoryName!).AvailableFreeSpace is var free && free < plan.Expected * 1.15 + 512L * 1024 * 1024)
        {
            throw new Failed("There isn’t enough free space on the drive for the smaller copy. It needs room next to the original first.");
        }
        if (!Set(job.Id, j => j with { State = "converting", Before = size, Expected = plan.Expected, Duration = facts.Duration }))
        {
            return;
        }
        _encoder ??= await FindEncoderAsync(ct);
        AppLog.Info($"shrink: {job.Path}: {facts.Width}x{facts.Height} {facts.VideoCodec} to {plan.Width}x{plan.Height} at {plan.VideoBitrate / 1000} kbit/s ({_encoder})");

        var hdr = _encoder == "cpu" && facts.Transfer == "smpte2084" ? await HdrAsync(job.Path, ct) : null;
        var source = await StreamsAsync(job.Path, ct);
        var made = false;
        // ffmpeg doesn't say so when the last of it gets lost on the way to a NAS, but whoever has the file open is told.
        // So it's open here from before the first byte, and what is written gets confirmed all along.
        using var kept = File.OpenHandle(part, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        // The graphics chip can't read every format it can write: then the processor reads and the chip writes.
        foreach (var hwRead in _encoder == "vaapi" && !facts.Interlaced ? new[] { true, false } : [false])
        {
            _progress = 0;
            var (code, err) = await KeepingAsync(kept, RunAsync(Args(job.Path, part, facts, plan, source, _encoder, hwRead, hdr), facts.Duration, 0, 0.85, ct), ct);
            if (made = code == 0)
            {
                break;
            }
            AppLog.Warn($"shrink: ffmpeg exited {code} ({_encoder}{(hwRead ? ", reading on the graphics chip" : "")}): {err}");
        }
        if (!made)
        {
            throw new Failed("The conversion failed, so the original was kept.");
        }

        if (!Set(job.Id, j => j with { State = "checking" }))
        {
            return;
        }
        Arrived(kept);
        Steady.Forget(kept);   // the checks look at what is on the disk, not at what Linux remembers
        await CheckAsync(job.Path, part, facts, plan, source, ct);
        var after = new FileInfo(part).Length;
        if (after > size * (1 - LeastSaving))
        {
            throw new Left("The smaller copy wouldn’t save enough to be worth it.");
        }
        _world.Own(part);
        Arrived(kept);   // all of it is on the disk before the original goes

        lock (_gate)
        {
            _progress = 1;
            _active.Stop();
            _rate = facts.Duration > 0 ? _active.Elapsed.TotalSeconds / facts.Duration : 0;
        }
        // Nobody's film is changed under them.
        for (var told = false; ; told = true)
        {
            var watched = true;
            try
            {
                watched = await _world.WatchedAsync(job, ct);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException || e is TaskCanceledException && !ct.IsCancellationRequested)
            {
                // Jellyfin is away for a moment. Not knowing counts as watched.
            }
            if (!watched)
            {
                break;
            }
            if (!told && !Set(job.Id, j => j with { State = "waiting" }))
            {
                return;
            }
            await Task.Delay(Beat * 3, ct);
        }
        original.Refresh();
        if (!original.Exists || original.Length != size || original.LastWriteTimeUtc != written)
        {
            throw new Failed("The original changed while it was being converted, so it was kept.");
        }
        if (!Set(job.Id, j => j with { State = "swapping", After = after }))
        {
            return;
        }
        File.Move(part, job.Path, overwrite: true);
        lock (_gate)
        {
            _freed += size - after;
        }
        Set(job.Id, j => j with { State = "done", Ended = DateTime.UtcNow });
        AppLog.Info($"shrink: {job.Path}: {size / 1048576} MB is now {after / 1048576} MB");
        try
        {
            await _world.SwappedAsync(job);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException)
        {
            AppLog.Warn($"shrink: Jellyfin hasn't looked at {job.Path} again yet: {e.Message}");
        }
    }

    // ------------------------------------------------------------------ how small

    /// <summary>Less than this isn't worth a worse picture.</summary>
    public const double LeastSaving = 0.2;

    /// <summary>The kinds that can keep their name.</summary>
    public static bool Fits(string path) => Path.GetExtension(path).ToLowerInvariant() is ".mkv" or ".mp4" or ".m4v";

    /// <summary>The same answer for Jellyfin's facts (the estimate people see) and the file's own (what is done).</summary>
    public static ShrinkPlan Plan(ShrinkFacts f, string target)
    {
        ShrinkPlan No(string why) => new(why, f.Width, f.Height, 0, f.Size);
        if (!f.Container.Contains("matroska", StringComparison.OrdinalIgnoreCase) && !f.Container.Contains("mkv", StringComparison.OrdinalIgnoreCase) && !f.Container.Contains("mp4", StringComparison.OrdinalIgnoreCase))
        {
            return No("Only MKV and MP4 files can be shrunk.");
        }
        if (f.VideoCodec == "" || f.Width <= 0 || f.Height <= 0 || f.Duration < 1)
        {
            return No("The server doesn’t know enough about this file.");
        }
        if (f.DvProfile == 5 || f.DvProfile != null && f.DvBase == 0)
        {
            return No("It’s in a Dolby Vision format whose colours would come out wrong.");
        }
        var (bw, bh) = target switch { "1080" => (1920, 1080), "720" => (1280, 720), _ => (int.MaxValue, int.MaxValue) };
        var scale = Math.Min(1, Math.Min((double)bw / f.Width, (double)bh / f.Height));
        int Even(double v) => Math.Max(2, (int)Math.Round(v / 2) * 2);
        var (w, h) = (Even(f.Width * scale), Even(f.Height * scale));
        // A wide film is 1920×800 and still "1080p".
        var lines = Math.Max(h, w * 9 / 16);
        var video = lines > 1600 ? 16_000_000L : lines > 1200 ? 8_000_000 : lines > 800 ? 5_000_000 : lines > 600 ? 2_500_000 : 1_200_000;
        if (f.Fps > 40)
        {
            video = video * 7 / 5;
        }
        var sound = f.Sound.Sum(s => NewBitrate(s) ?? (s.Bitrate > 0 ? s.Bitrate : Usual(s)));
        var expected = (long)((video + sound) * f.Duration / 8 * 1.01);
        return expected > f.Size * (1 - LeastSaving) ? No("It’s already small for this choice.") : new(null, w, h, video, expected);
    }

    /// <summary>The new bit rate of a lossless or very large track; null for one that is copied as it is.</summary>
    internal static long? NewBitrate(ShrinkSound s)
    {
        var big = s.Codec is "truehd" or "mlp" or "flac" or "alac" or "dts" or "dca" || s.Codec.StartsWith("pcm_", StringComparison.Ordinal) || s.Bitrate > 800_000;
        return !big ? null : s.Channels > 2 ? 640_000 : 224_000;
    }

    private static long Usual(ShrinkSound s) => s.Codec switch { "aac" or "mp3" or "opus" or "vorbis" => s.Channels > 2 ? 384_000 : 160_000, _ => s.Channels > 2 ? 448_000 : 192_000 };

    // ------------------------------------------------------------------ ffmpeg

    /// <param name="Kind">video, audio, subtitle, attachment or data.</param>
    internal sealed record Stream(int Index, string Kind, string Codec, string? Title, bool Cover, double? Duration, int Width, int Height, string? Transfer);

    /// <summary>The tracks the copy has, in the original's order: people's remembered choices are by place.</summary>
    internal static List<Stream> Kept(IReadOnlyList<Stream> all)
    {
        var film = all.First(s => s.Kind == "video" && !s.Cover);
        return all.Where(s => s == film || s.Kind is "audio" or "subtitle" or "attachment").ToList();
    }

    internal static List<string> Args(string src, string output, ShrinkFacts f, ShrinkPlan p, IReadOnlyList<Stream> streams, string encoder, bool hwRead, string? hdr)
    {
        var mp4 = f.Container.Contains("mp4", StringComparison.OrdinalIgnoreCase);
        List<string> a = ["-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-progress", "pipe:1", "-nostats"];
        if (encoder == "vaapi")
        {
            a.AddRange(["-init_hw_device", $"vaapi=va:{Render}", "-filter_hw_device", "va"]);
            if (hwRead)
            {
                a.AddRange(["-hwaccel", "vaapi", "-hwaccel_device", "va", "-hwaccel_output_format", "vaapi"]);
            }
        }
        a.AddRange(["-i", src]);
        var kept = Kept(streams);
        foreach (var s in kept)
        {
            a.AddRange(["-map", $"0:{s.Index}"]);
        }
        a.AddRange(["-map_metadata", "0", "-map_chapters", "0", "-c", "copy"]);

        var fmt = encoder == "cpu" ? f.TenBit ? "yuv420p10le" : "yuv420p" : f.TenBit ? "p010le" : encoder == "nvenc" ? "yuv420p" : "nv12";
        var size = $"{p.Width}:{p.Height}";
        List<string> filters = f.Interlaced ? ["yadif"] : [];
        if (encoder == "vaapi")
        {
            if (!hwRead)
            {
                filters.AddRange([$"format={fmt}", "hwupload"]);
            }
            filters.Add($"scale_vaapi=w={p.Width}:h={p.Height}:format={(f.TenBit ? "p010" : "nv12")}");
        }
        else
        {
            filters.AddRange([$"scale={size}:flags=lanczos", $"format={fmt}"]);
        }
        var (rate, most, buffer) = (p.VideoBitrate.ToString(CultureInfo.InvariantCulture), (p.VideoBitrate * 2).ToString(CultureInfo.InvariantCulture), (p.VideoBitrate * 3).ToString(CultureInfo.InvariantCulture));
        var gop = ((int)Math.Round((f.Fps is > 1 and < 200 ? f.Fps : 24) * 4)).ToString(CultureInfo.InvariantCulture);   // skipping around needs a keyframe nearby
        a.AddRange(["-vf", string.Join(',', filters), "-b:v", rate, "-maxrate", most, "-bufsize", buffer, "-g", gop]);
        switch (encoder)
        {
            case "vaapi":
                a.AddRange(["-c:v", "hevc_vaapi", "-rc_mode", "VBR", "-profile:v", f.TenBit ? "main10" : "main"]);
                break;
            case "nvenc":
                a.AddRange(["-c:v", "hevc_nvenc", "-preset", "p5", "-rc", "vbr", "-profile:v", f.TenBit ? "main10" : "main"]);
                break;
            default:
                a.AddRange(["-c:v", "libx265", "-preset", "fast", "-x265-params", "log-level=error" + (hdr != null ? ":" + hdr : "")]);
                break;
        }
        if (mp4)
        {
            a.AddRange(["-tag:v", "hvc1"]);   // Safari only plays H.265 with this name on it
        }

        var (sound, film) = (0, kept.First(s => s.Kind == "video"));
        foreach (var s in kept)
        {
            var at = kept.IndexOf(s).ToString(CultureInfo.InvariantCulture);
            if (s.Kind == "audio")
            {
                if (f.Sound.FirstOrDefault(x => x.Index == s.Index) is { } track && NewBitrate(track) is { } br)
                {
                    a.AddRange([$"-c:a:{sound}", "eac3", $"-b:a:{sound}", br.ToString(CultureInfo.InvariantCulture), $"-ac:a:{sound}", track.Channels > 2 ? "6" : track.Channels.ToString(CultureInfo.InvariantCulture)]);
                    // "TrueHD Atmos 7.1" isn't true any more; "Commentary" still is.
                    if (s.Title is { } t && Regex.IsMatch(t, @"true-?hd|atmos|\bdts|flac|pcm|lossless|[67]\.1", RegexOptions.IgnoreCase))
                    {
                        a.AddRange([$"-metadata:s:{at}", "title="]);
                    }
                }
                sound++;
            }
            if (s == film || s.Kind == "audio")
            {
                // mkvmerge's notes about the old track, which players read as facts about the new one.
                foreach (var tag in new[] { "BPS", "NUMBER_OF_BYTES", "NUMBER_OF_FRAMES" })
                {
                    a.AddRange([$"-metadata:s:{at}", tag + "=", $"-metadata:s:{at}", tag + "-eng="]);
                }
            }
        }
        a.AddRange(["-dn", "-max_muxing_queue_size", "9999"]);
        a.AddRange(mp4 ? ["-movflags", "+faststart", "-f", "mp4", output] : ["-f", "matroska", output]);
        return a;
    }

    /// <summary>Which encoder works here, found by using it. The processor can always do it, slowly.</summary>
    private async Task<string> FindEncoderAsync(CancellationToken ct)
    {
        string[] src = ["-hide_banner", "-loglevel", "error", "-nostdin", "-y"], film = ["-f", "lavfi", "-i", "testsrc2=s=1280x720:r=24:d=1"];
        (string Name, string[] Args)? test = _hw switch
        {
            "qsv" or "vaapi" => ("vaapi", [.. src, "-init_hw_device", $"vaapi=va:{Render}", "-filter_hw_device", "va", .. film, "-vf", "format=p010le,hwupload", "-c:v", "hevc_vaapi", "-rc_mode", "VBR", "-profile:v", "main10", "-b:v", "2M", "-maxrate", "4M", "-f", "null", "-"]),
            "nvenc" => ("nvenc", [.. src, .. film, "-vf", "format=p010le", "-c:v", "hevc_nvenc", "-profile:v", "main10", "-b:v", "2M", "-f", "null", "-"]),
            _ => null,
        };
        if (test is not { } t)
        {
            return "cpu";
        }
        var (code, err) = await RunAsync([.. t.Args], 0, 0, 0, ct);
        if (code == 0)
        {
            return t.Name;
        }
        AppLog.Warn($"shrink: H.265 on the graphics chip doesn't work here, using the processor: {err}");
        return "cpu";
    }

    // ------------------------------------------------------------------ the checks

    private async Task CheckAsync(string original, string copy, ShrinkFacts was, ShrinkPlan plan, IReadOnlyList<Stream> source, CancellationToken ct)
    {
        Failed Bad(string what)
        {
            AppLog.Warn($"shrink: the copy of {original} didn't pass: {what}");
            return new Failed("The smaller copy didn’t pass its checks, so the original was kept.");
        }
        var facts = await ProbeAsync(copy, ct) ?? throw Bad("it can't be read");
        var got = await StreamsAsync(copy, ct);
        var want = Kept(source);
        if (facts.VideoCodec != "hevc" || facts.Width != plan.Width || facts.Height != plan.Height)
        {
            throw Bad($"the picture is {facts.VideoCodec} {facts.Width}x{facts.Height}");
        }
        foreach (var kind in new[] { "video", "audio", "subtitle", "attachment" })
        {
            if (got.Count(s => s.Kind == kind) != want.Count(s => s.Kind == kind))
            {
                throw Bad($"{got.Count(s => s.Kind == kind)} {kind} tracks instead of {want.Count(s => s.Kind == kind)}");
            }
        }
        if (was.Transfer is "smpte2084" or "arib-std-b67" && facts.Transfer != was.Transfer)
        {
            throw Bad($"HDR is gone ({facts.Transfer})");
        }
        if (Math.Abs(facts.Duration - was.Duration) > 3)
        {
            throw Bad($"{facts.Duration:0.#} s long instead of {was.Duration:0.#}");
        }

        // Every picture and every new sound track, from the first second to the last.
        List<string> read = ["-hide_banner", "-loglevel", "error", "-nostdin", "-xerror", "-progress", "pipe:1", "-nostats"];
        if (_encoder == "vaapi")
        {
            read.AddRange(["-hwaccel", "vaapi", "-hwaccel_device", Render]);
        }
        read.AddRange(["-i", copy, "-map", "0:v:0", "-f", "null", "-"]);
        var end = 0d;
        var (code, err) = await RunAsync(read, facts.Duration, 0.85, 0.97, ct, t => end = t);
        if (code != 0)
        {
            throw Bad("the picture doesn't play through: " + err);
        }
        var length = source.First(s => s.Kind == "video" && !s.Cover).Duration ?? was.Duration;
        if (end < length - 10)
        {
            throw Bad($"the picture ends at {end:0} s of {length:0}");
        }
        var changed = was.Sound.Select((s, i) => (s, i)).Where(x => NewBitrate(x.s) != null).ToList();
        if (changed.Count > 0)
        {
            List<string> listen = ["-hide_banner", "-loglevel", "error", "-nostdin", "-xerror", "-progress", "pipe:1", "-nostats", "-i", copy];
            changed.ForEach(x => listen.AddRange(["-map", $"0:a:{x.i}"]));
            (code, err) = await RunAsync([.. listen, "-f", "null", "-"], facts.Duration, 0.97, 0.99, ct);
            if (code != 0)
            {
                throw Bad("the sound doesn't play through: " + err);
            }
        }

        // It can play through and still be green: a few places are held against the original.
        var alike = new List<double>();
        foreach (var at in new[] { 0.1, 0.3, 0.5, 0.7, 0.9 })
        {
            var t = Num(length * at);
            (code, err) = await RunAsync(["-hide_banner", "-loglevel", "info", "-nostdin", "-nostats", "-ss", t, "-i", copy, "-ss", t, "-i", original, "-filter_complex",
                $"[1:v:0]{(was.Interlaced ? "yadif," : "")}scale={plan.Width}:{plan.Height},format=yuv420p,setpts=PTS-STARTPTS[a];[0:v:0]format=yuv420p,setpts=PTS-STARTPTS[b];[b][a]ssim", "-frames:v", "8", "-an", "-sn", "-f", "null", "-"], 0, 0, 0, ct, null, 4000);
            if (code != 0 || Regex.Match(err, @"SSIM Y:([\d.]+)") is not { Success: true } m)
            {
                throw Bad("it couldn't be compared with the original: " + err);
            }
            alike.Add(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
        }
        if (alike.Average() < 0.7 || alike.Min() < 0.5)
        {
            throw Bad("it doesn't look like the original (" + string.Join(", ", alike.Select(x => x.ToString("0.00", CultureInfo.InvariantCulture))) + ")");
        }
    }

    // ------------------------------------------------------------------ reading files

    internal static async Task<ShrinkFacts?> ProbeAsync(string path, CancellationToken ct) => Facts(await ProbeJsonAsync(path, ct));

    private static async Task<IReadOnlyList<Stream>> StreamsAsync(string path, CancellationToken ct) => StreamsOf(await ProbeJsonAsync(path, ct));

    private static async Task<string> ProbeJsonAsync(string path, CancellationToken ct, params string[] more)
    {
        var psi = new ProcessStartInfo("ffprobe") { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var x in (string[])["-v", "error", "-print_format", "json", .. more.Length > 0 ? more : ["-show_format", "-show_streams"], path])
        {
            psi.ArgumentList.Add(x);
        }
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("ffprobe didn't start.");
        try
        {
            var json = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            return p.ExitCode == 0 ? json : "{}";
        }
        catch (OperationCanceledException)
        {
            Kill(p);
            throw;
        }
    }

    private static string? Str(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null : null;
    private static double? Dbl(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    private static int Int(JsonElement e, string n) => (int)(Dbl(Str(e, n)) ?? 0);
    private static double? Ratio(string? s) => s?.Split('/') is [var n, var d] && Dbl(n) is { } x && Dbl(d) is { } y && y > 0 ? x / y : Dbl(s);
    private static JsonElement Prop(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) ? v : default;
    private static IEnumerable<JsonElement> List(JsonElement e, string n) => Prop(e, n) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];

    internal static IReadOnlyList<Stream> StreamsOf(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return List(doc.RootElement, "streams").Select(s =>
        {
            var tags = Prop(s, "tags");
            // Matroska keeps a track's length in a tag: 01:52:03.120000000.
            var length = Str(tags, "DURATION") ?? Str(tags, "DURATION-eng");
            return new Stream(Int(s, "index"), Str(s, "codec_type") ?? "", Str(s, "codec_name") ?? "", Str(tags, "title"), Int(Prop(s, "disposition"), "attached_pic") == 1,
                Dbl(Str(s, "duration")) ?? (length?.Split(':') is [var h, var m, var sec] && Dbl(h) is { } hh && Dbl(m) is { } mm && Dbl(sec) is { } ss ? hh * 3600 + mm * 60 + ss : null),
                Int(s, "width"), Int(s, "height"), Str(s, "color_transfer"));
        }).ToList();
    }

    internal static ShrinkFacts? Facts(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var format = Prop(doc.RootElement, "format");
        var video = List(doc.RootElement, "streams").FirstOrDefault(s => Str(s, "codec_type") == "video" && Int(Prop(s, "disposition"), "attached_pic") != 1);
        if (video.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        var dv = List(video, "side_data_list").FirstOrDefault(x => (Str(x, "side_data_type") ?? "").Contains("DOVI", StringComparison.OrdinalIgnoreCase));
        var sound = List(doc.RootElement, "streams").Where(s => Str(s, "codec_type") == "audio").Select(s => new ShrinkSound(Int(s, "index"), Str(s, "codec_name") ?? "", Math.Max(1, Int(s, "channels")),
            (long)(Dbl(Str(s, "bit_rate")) ?? Dbl(Str(Prop(s, "tags"), "BPS")) ?? Dbl(Str(Prop(s, "tags"), "BPS-eng")) ?? 0), Str(Prop(s, "tags"), "title"))).ToList();
        return new ShrinkFacts(Str(format, "format_name") ?? "", (long)(Dbl(Str(format, "size")) ?? 0), Dbl(Str(format, "duration")) ?? 0, Str(video, "codec_name") ?? "", Int(video, "width"), Int(video, "height"),
            Ratio(Str(video, "avg_frame_rate")) is { } r and > 0 ? r : Ratio(Str(video, "r_frame_rate")) ?? 0,
            Regex.IsMatch(Str(video, "pix_fmt") ?? "", @"p1[0-6]|10le|12le"), Str(video, "color_transfer"), Str(video, "field_order") is "tt" or "bb" or "tb" or "bt",
            dv.ValueKind == JsonValueKind.Object ? Int(dv, "dv_profile") : null, dv.ValueKind == JsonValueKind.Object ? Int(dv, "dv_bl_signal_compatibility_id") : null, sound);
    }

    /// <summary>HDR10's notes about the screen it was made on, for the one encoder that has to be told.</summary>
    private static async Task<string?> HdrAsync(string path, CancellationToken ct) =>
        HdrOf(await ProbeJsonAsync(path, ct, "-select_streams", "v:0", "-read_intervals", "%+#1", "-show_frames"));

    internal static string? HdrOf(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var sides = List(doc.RootElement, "frames").Take(1).SelectMany(f => List(f, "side_data_list")).ToList();
        var parts = new List<string> { "hdr10=1", "repeat-headers=1" };
        if (sides.FirstOrDefault(s => Str(s, "side_data_type") == "Mastering display metadata") is { ValueKind: JsonValueKind.Object } m)
        {
            long? At(string n, double unit) => Ratio(Str(m, n)) is { } v ? (long)Math.Round(v * unit) : null;
            string? Point(string c) => At(c + "_x", 50000) is { } x && At(c + "_y", 50000) is { } y ? $"({x},{y})" : null;
            if (Point("green") is { } g && Point("blue") is { } b && Point("red") is { } r && Point("white_point") is { } w && At("max_luminance", 10000) is { } hi && At("min_luminance", 10000) is { } lo)
            {
                parts.Add($"master-display=G{g}B{b}R{r}WP{w}L({hi},{lo})");
            }
        }
        if (sides.FirstOrDefault(s => Str(s, "side_data_type") == "Content light level metadata") is { ValueKind: JsonValueKind.Object } l)
        {
            parts.Add($"max-cll={Int(l, "max_content")},{Int(l, "max_average")}");
        }
        return string.Join(':', parts);
    }

    // ------------------------------------------------------------------ processes

    /// <summary>Runs ffmpeg out of everyone's way, and holds it still while paused or while someone's stream needs the machine.</summary>
    private async Task<(int Code, string Error)> RunAsync(List<string> args, double duration, double from, double to, CancellationToken ct, Action<double>? at = null, int keep = 800)
    {
        var psi = new ProcessStartInfo("ffmpeg") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        args.ForEach(psi.ArgumentList.Add);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("ffmpeg didn't start.");
        try
        {
            p.PriorityClass = ProcessPriorityClass.Idle;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
        _active.Start();
        using var over = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var manners = StepAsideAsync(p, over.Token);
        try
        {
            var err = p.StandardError.ReadToEndAsync(ct);
            while (await p.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal) && long.TryParse(line.AsSpan(12), out var us))
                {
                    at?.Invoke(us / 1e6);
                    if (duration > 0)
                    {
                        _progress = from + (to - from) * Math.Clamp(us / 1e6 / duration, 0, 1);
                    }
                }
            }
            await p.WaitForExitAsync(ct);
            var text = AppLog.Scrub(await err).Trim();
            return (p.ExitCode, text.Length > keep ? text[^keep..] : text);
        }
        finally
        {
            Kill(p);
            over.Cancel();
            await manners;
        }
    }

    private static void Arrived(Microsoft.Win32.SafeHandles.SafeFileHandle part)
    {
        try
        {
            Steady.Confirm(part);
        }
        catch (IOException e)
        {
            AppLog.Warn($"shrink: writing the copy: {e.Message}");
            throw new Failed($"The smaller copy didn’t get to the disk or NAS whole ({e.Message}), so the original was kept. If it’s on a NAS, Settings › Storage shows if its connection can lose data.");
        }
    }

    /// <summary>Has the disk or NAS confirm what ffmpeg wrote every few seconds, so that it never piles up.</summary>
    private static async Task<(int Code, string Error)> KeepingAsync(Microsoft.Win32.SafeHandles.SafeFileHandle part, Task<(int Code, string Error)> work, CancellationToken ct)
    {
        var lost = (Failed?)null;
        while (await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(3), CancellationToken.None)) != work)
        {
            try
            {
                await Task.Run(() => Arrived(part), CancellationToken.None);
            }
            catch (Failed e)
            {
                lost ??= e;   // no use going on, but ffmpeg ends by itself and leaves nothing half open
            }
        }
        var done = await work;
        return lost != null ? throw lost : done;
    }

    private async Task StepAsideAsync(Process p, CancellationToken over)
    {
        var still = false;
        try
        {
            while (true)
            {
                var live = false;
                try
                {
                    live = await _world.LiveAsync(over);
                }
                catch (Exception e) when (e is HttpRequestException or JsonException || e is TaskCanceledException && !over.IsCancellationRequested)
                {
                }
                SteppedAside = live;
                var stop = live || Paused;
                if (stop != still && !p.HasExited)
                {
                    Signal(p.Id, stop ? 19 : 18);   // SIGSTOP, SIGCONT
                    still = stop;
                    if (still)
                    {
                        _active.Stop();
                    }
                    else
                    {
                        _active.Start();
                    }
                }
                await Task.Delay(Beat, over);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    [DllImport("libc", EntryPoint = "kill")]
    internal static extern int Signal(int pid, int signal);

    internal static void Kill(Process p)
    {
        try
        {
            if (!p.HasExited)
            {
                p.Kill(true);
                p.WaitForExit(5000);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private static void TryDelete(string f)
    {
        try
        {
            File.Delete(f);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
