using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>
/// Lines a text subtitle up with what is said in the film. It listens to a few minutes of sound from eight
/// parts of the film, marks where someone seems to speak, and finds the shift (and frame rate
/// difference, such as 25 against 23.976) that puts the most lines on speech. When the parts of the film
/// don't agree on one answer it says so instead of guessing.
/// </summary>
public static class SubtitleSync
{
    /// <summary>A line at t belongs at t * Ratio + Offset.</summary>
    public sealed record Result(double Offset, double Ratio, double Score, double Margin, double Sigmas);

    public const double Step = 0.05;       // seconds per sample of both signals
    public const double MaxShift = 90;
    private const double WindowLength = 150;
    private const int Windows = 8;
    private const int Rate = 8000;
    // Subtitles of another film reached a margin of 0.05 and 4.6 sigmas by chance; the right ones 0.10 and 5.3 or more.
    private const double MinMargin = 0.08;
    private const double MinSigmas = 5;

    private static readonly double[] Ratios =
        [1, 25 / (24000 / 1001.0), (24000 / 1001.0) / 25, 24 / (24000 / 1001.0), (24000 / 1001.0) / 24, 25 / 24.0, 24 / 25.0];

    /// <summary>Loudness of the speech band for each step, from Start in the film.</summary>
    public sealed record Sound(double Start, float[] Level);

    /// <summary>Where the lines are, without music notes and sound descriptions.</summary>
    public static List<(double From, double To)> Cues(string ass)
    {
        var cues = new List<(double From, double To)>();
        foreach (var raw in ass.Split('\n'))
        {
            var p = raw.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase) ? raw.TrimEnd('\r').Split(',', 10) : [];
            if (p.Length < 10 || SubtitleStyling.Time(p[1]) is not { } a || SubtitleStyling.Time(p[2]) is not { } b || b <= a || b - a > 15)
            {
                continue;
            }
            var text = Regex.Replace(p[9], @"\{[^}]*\}|\[[^\]]*\]|\([^)]*\)", "").Replace("\\N", " ").Replace("\\n", " ");
            if (!text.Contains('♪') && !text.Contains('♫') && text.Any(char.IsLetterOrDigit))
            {
                cues.Add((a, b));
            }
        }
        return cues.OrderBy(c => c.From).ToList();
    }

    /// <summary>The parts of the film to listen to: in each eighth, the stretch with the most lines.</summary>
    internal static List<(double Start, double Length)> Pick(List<(double From, double To)> cues, double duration)
    {
        var part = duration / Windows;
        var length = Math.Min(WindowLength, part);
        var list = new List<(double, double)>();
        for (var i = 0; i < Windows; i++)
        {
            double best = -1, at = i * part;
            for (var s = i * part; s + length <= (i + 1) * part + 0.01; s += 15)
            {
                var talk = cues.Sum(c => Math.Max(0, Math.Min(c.To, s + length) - Math.Max(c.From, s)));
                if (talk > best)
                {
                    (best, at) = (talk, s);
                }
            }
            list.Add((at, length));
        }
        return list;
    }

    public static async Task<Result?> RunAsync(string input, AudioTrack audio, double duration, string ass, CancellationToken ct)
    {
        var cues = Cues(ass);
        if (cues.Count < 20 || duration < 120)
        {
            return null;
        }
        var sound = new List<Sound>();
        foreach (var (start, length) in Pick(cues, duration))
        {
            if (await ListenAsync(input, audio, start, length, ct) is { } s)
            {
                sound.Add(s);
            }
        }
        return Match(cues, sound);
    }

    private static async Task<Sound?> ListenAsync(string input, AudioTrack audio, double start, double length, CancellationToken ct)
    {
        // Films with surround sound keep the voices in the centre speaker, away from most of the music.
        var voices = (audio.Channels is 6 or 8 ? "pan=mono|c0=FC," : "") + "highpass=f=250,lowpass=f=3500,"
            // Sound that starts late or has gaps after a seek is padded, so sample 0 is always the asked moment.
            + "aresample=async=1:first_pts=0";
        var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var x in new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-threads", "1", "-ss", Num(start), "-t", Num(length), "-i", input,
            "-map", $"0:{audio.Index}", "-vn", "-sn", "-dn", "-af", voices, "-ac", "1", "-ar", Rate.ToString(CultureInfo.InvariantCulture), "-f", "s16le", "-" })
        {
            psi.ArgumentList.Add(x);
        }
        using var p = Process.Start(psi)!;
        try
        {
            try
            {
                p.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }
            var err = p.StandardError.ReadToEndAsync(ct);
            using var pcm = new MemoryStream();
            await p.StandardOutput.BaseStream.CopyToAsync(pcm, ct);
            await p.WaitForExitAsync(ct);
            if (p.ExitCode != 0)
            {
                AppLog.Warn($"web: subtitle sync couldn't listen at {start:0}s: {AppLog.Scrub(await err)}");
            }
            return pcm.Length < Rate * 2 * 20 ? null : new Sound(start, Levels(pcm.GetBuffer().AsSpan(0, (int)pcm.Length)));
        }
        finally
        {
            if (!p.HasExited)
            {
                p.Kill(true);
            }
        }
    }

    /// <summary>Loudness in dB above the quiet moments nearby, capped so a shout or a bang doesn't outweigh talk.</summary>
    internal static float[] Levels(ReadOnlySpan<byte> pcm)
    {
        const int frame = (int)(Rate * Step);
        var n = pcm.Length / 2 / frame;
        var db = new float[n];
        for (var i = 0; i < n; i++)
        {
            double sum = 0;
            for (var j = 0; j < frame; j++)
            {
                double v = BitConverter.ToInt16(pcm.Slice((i * frame + j) * 2, 2));
                sum += v * v;
            }
            db[i] = (float)(10 * Math.Log10(sum / frame + 10));
        }
        var level = new float[n];
        var around = (int)(6 / Step);
        var near = new List<float>(2 * around + 1);
        var floor = 0f;
        for (var i = 0; i < n; i++)
        {
            if (i % 10 == 0)
            {
                near.Clear();
                for (var j = Math.Max(0, i - around); j < Math.Min(n, i + around); j++)
                {
                    near.Add(db[j]);
                }
                near.Sort();
                floor = near[near.Count / 5];
            }
            level[i] = Math.Clamp(db[i] - floor, 0, 20);
        }
        return level;
    }

    /// <summary>The best shift and frame rate for these lines, or null when the film doesn't back one up.</summary>
    public static Result? Match(List<(double From, double To)> cues, IReadOnlyList<Sound> sound)
    {
        var best = Best(cues, sound);
        if (best is { } b)
        {
            AppLog.Info(string.Create(CultureInfo.InvariantCulture, $"web: subtitle sync {b.Offset:+0.00;-0.00}s x{b.Ratio:0.#####}, score {b.Score:0.000}, margin {b.Margin:0.000}, {b.Sigmas:0.0} sigmas"));
        }
        return best is { } r && r.Margin >= MinMargin && r.Sigmas >= MinSigmas ? r : null;
    }

    internal static Result? Best(List<(double From, double To)> cues, IReadOnlyList<Sound> sound)
    {
        if (sound.Count == 0 || cues.Count == 0)
        {
            return null;
        }
        var max = (int)(MaxShift / Step);
        var results = Ratios.AsParallel().WithDegreeOfParallelism(2).Select(ratio =>
        {
            var length = (int)((sound.Max(s => s.Start + s.Level.Length * Step) + 2 * MaxShift) / Step) + 1;
            // Lines as 0 / 1 on the film's clock, with MaxShift of room in front.
            var on = new float[length];
            foreach (var (from, to) in cues)
            {
                var a = Math.Max(0, (int)Math.Round((from * ratio + MaxShift) / Step));
                var z = Math.Min(length, (int)Math.Round((to * ratio + MaxShift) / Step));
                for (var i = a; i < z; i++)
                {
                    on[i] = 1;
                }
            }
            var sums = new int[length + 1];
            for (var i = 0; i < length; i++)
            {
                sums[i + 1] = sums[i] + (int)on[i];
            }
            var score = new double[2 * max + 1];
            foreach (var s in sound)
            {
                var n = s.Level.Length;
                var mean = s.Level.Average();
                var level = s.Level.Select(v => v - mean).ToArray();
                var power = Math.Sqrt(level.Sum(v => (double)v * v));
                if (power <= 0)
                {
                    continue;
                }
                var at = (int)Math.Round((s.Start + MaxShift) / Step);
                for (var k = -max; k <= max; k++)
                {
                    // Lines shifted by k steps: the film's moment i shows what the file has at i - k.
                    var j = at - k;
                    if (j < 0 || j + n > length)
                    {
                        continue;
                    }
                    double ones = sums[j + n] - sums[j];
                    var spread = Math.Sqrt(ones * (1 - ones / n));
                    if (spread < 1)
                    {
                        continue;
                    }
                    score[k + max] += Dot(level, on.AsSpan(j, n)) / (power * spread) / sound.Count;
                }
            }
            return (Ratio: ratio, Score: score);
        }).ToList();

        var pick = results.OrderByDescending(r => r.Score.Max()).ThenBy(r => Math.Abs(r.Ratio - 1)).First();
        // The file's own frame rate stays unless another one is clearly better.
        var same = results.First(r => r.Ratio == 1);
        if (same.Score.Max() > pick.Score.Max() - 0.02)
        {
            pick = same;
        }
        var top = Array.IndexOf(pick.Score, pick.Score.Max());
        var away = (int)(4 / Step);
        var second = pick.Score.Where((_, i) => Math.Abs(i - top) > away).Max();
        var noise = pick.Score.Where((_, i) => Math.Abs(i - top) > away).ToList();
        var middle = noise.Average();
        var sigma = Math.Sqrt(noise.Average(v => (v - middle) * (v - middle)));
        return new Result(Math.Round((top - max) * Step, 2), pick.Ratio, pick.Score[top], pick.Score[top] - second, sigma > 0 ? (pick.Score[top] - middle) / sigma : 0);
    }

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var va = System.Runtime.InteropServices.MemoryMarshal.Cast<float, System.Numerics.Vector<float>>(a);
        var vb = System.Runtime.InteropServices.MemoryMarshal.Cast<float, System.Numerics.Vector<float>>(b);
        var sum = System.Numerics.Vector<float>.Zero;
        for (var i = 0; i < va.Length; i++)
        {
            sum += va[i] * vb[i];
        }
        var dot = System.Numerics.Vector.Sum(sum);
        for (var i = va.Length * System.Numerics.Vector<float>.Count; i < a.Length; i++)
        {
            dot += a[i] * b[i];
        }
        return dot;
    }

    private static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>
/// What Lightcone keeps about a title's subtitles between plays: the ones found online, and how far
/// automatic sync moved each one.
/// </summary>
public sealed class SubtitleStore(string dir)
{
    public sealed record Saved(int Index, string? Language, string? Title);

    /// <param name="Duration">Length of the film it was worked out for: another file of the title starts over.</param>
    public sealed record Sync(double Offset, double Ratio, double Duration);

    public sealed class Notes
    {
        public List<Saved> Found { get; set; } = [];
        public Dictionary<int, Sync> Syncs { get; set; } = [];
    }

    private readonly object _gate = new();

    private string DirOf(string itemId) => Path.Combine(dir, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(itemId)))[..24].ToLowerInvariant());

    /// <summary>A title has another id now: its subtitles go with it.</summary>
    public void Rename(string was, string now)
    {
        lock (_gate)
        {
            if (Directory.Exists(DirOf(was)) && !Directory.Exists(DirOf(now)))
            {
                Directory.Move(DirOf(was), DirOf(now));
            }
        }
    }

    public string FileOf(string itemId, int index) => Path.Combine(DirOf(itemId), $"sub{index}.ass");

    public Notes Of(string itemId)
    {
        lock (_gate)
        {
            try
            {
                var file = Path.Combine(DirOf(itemId), "notes.json");
                return File.Exists(file) ? JsonSerializer.Deserialize<Notes>(File.ReadAllText(file)) ?? new Notes() : new Notes();
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                AppLog.Warn($"web: subtitle notes unreadable: {e.Message}");
                return new Notes();
            }
        }
    }

    private void Change(string itemId, Action<Notes> change)
    {
        lock (_gate)
        {
            var notes = Of(itemId);
            change(notes);
            Directory.CreateDirectory(DirOf(itemId));
            var file = Path.Combine(DirOf(itemId), "notes.json");
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(notes));
            File.Move(file + ".tmp", file, overwrite: true);
        }
    }

    /// <summary>Keeps a converted subtitle for the title and gives it a track number (1000 and up).</summary>
    public Saved Add(string itemId, string ass, string? language, string? title)
    {
        Saved? made = null;
        Change(itemId, n =>
        {
            made = new Saved(n.Found.Select(f => f.Index).DefaultIfEmpty(999).Max() + 1, language, title);
            Directory.CreateDirectory(DirOf(itemId));
            File.Move(ass, FileOf(itemId, made.Index), overwrite: true);
            n.Found.Add(made);
        });
        return made!;
    }

    public Sync? SyncOf(string itemId, int index, double duration) =>
        Of(itemId).Syncs.GetValueOrDefault(index) is { } s && Math.Abs(s.Duration - duration) < 1 ? s : null;

    public void SetSync(string itemId, int index, Sync? sync) => Change(itemId, n =>
    {
        n.Syncs.Remove(index);
        if (sync != null)
        {
            n.Syncs[index] = sync;
        }
    });
}
