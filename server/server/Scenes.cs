using System.Globalization;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <summary>A few seconds of a movie or an episode, cut out as a small video of its own.</summary>
public sealed record Scene
{
    public required string Id { get; init; }
    public required string AccountId { get; init; }

    /// <summary>The movie or the episode.</summary>
    public required string ItemId { get; init; }

    /// <summary>"movie" or "show".</summary>
    public required string Kind { get; init; }

    /// <summary>The movie's name, or the show's.</summary>
    public required string Title { get; init; }
    public int? Year { get; init; }
    public string? PosterUrl { get; init; }

    // An episode: its show, and which one it is.
    public string? ShowId { get; init; }
    public int? Season { get; init; }
    public int? Number { get; init; }
    public string? Episode { get; init; }

    /// <summary>Where it begins in the film, in seconds.</summary>
    public double Start { get; init; }
    public double Length { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    public string? Text { get; init; }

    /// <summary>It gives something away: covered until it is tapped, or for whoever has seen the title.</summary>
    public bool Spoiler { get; init; }

    /// <summary>It stands in the Social feed. One that doesn't is only for who it was sent to (<see cref="Message.Scene"/>).</summary>
    public bool Shared { get; init; }

    /// <summary>The video is there. Until then nobody is told about it.</summary>
    public bool Ready { get; init; }
    public DateTime Added { get; init; } = DateTime.UtcNow;
    public List<string> Likes { get; init; } = [];
    public List<ClipComment> Comments { get; init; } = [];

    /// <summary>"Heat", or "The Show · S1 E2".</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Name => Kind == "movie" ? Title : $"{Title} · S{Season} E{Number}";
}

/// <summary>What to cut, and with which sound and subtitles.</summary>
/// <param name="Url">What the film is read from: a file, an address, or a test picture ("av://lavfi:").</param>
/// <param name="Ass">A text subtitle, already moved so that the scene starts at 0.</param>
/// <param name="ImageSub">A picture subtitle's track in the film.</param>
public sealed record SceneCut(string Url, double Start, double Length, ProbeInfo Probe, int? Audio, string? Ass = null, int? ImageSub = null, double SubDelay = 0, double AudioDelay = 0);

/// <summary>
/// Scenes people shared (scenes.json, and their videos in the scenes folder of the server's own data, so no library
/// ever picks them up). Nothing larger than a few megabytes: a scene is at most <see cref="MaxLength"/> seconds.
/// </summary>
public sealed class Scenes : Shelf<Scene>
{
    public const double MinLength = 1, MaxLength = 15;
    public const int MaxText = 500;
    private const int MaxWaiting = 3;
    private const long Reserve = 1L << 30;

    private readonly string _dir;
    private readonly SemaphoreSlim _cutting = new(1);

    public Scenes(string dataDir) : base(Path.Combine(dataDir, "scenes.json"))
    {
        _dir = Path.Combine(dataDir, "scenes");
        Directory.CreateDirectory(_dir);
        // The server stopped while these were being cut. Nobody was told about them yet.
        lock (Gate)
        {
            if (Rows.Any(x => !x.Ready))
            {
                AppLog.Warn($"scenes: {Rows.Count(x => !x.Ready)} unfinished, dropped");
                Put(Rows.Where(x => x.Ready).ToList());
            }
            var known = Rows.Select(x => x.Id).ToHashSet();
            foreach (var f in Directory.EnumerateFiles(_dir).Where(f => !known.Contains(Path.GetFileName(f).Split('.')[0])))
            {
                TryDelete(f);
            }
        }
    }

    /// <summary>One is being cut: not the time for an update.</summary>
    public bool Busy => All.Any(x => !x.Ready);

    public Scene? Get(string id) => All.FirstOrDefault(x => x.Id == id);
    public string VideoPath(string id) => Path.Combine(_dir, id + ".mp4");
    public string ThumbPath(string id) => Path.Combine(_dir, id + ".jpg");

    public void Add(Scene scene)
    {
        lock (Gate)
        {
            if (Rows.Count(x => !x.Ready && x.AccountId == scene.AccountId) >= MaxWaiting)
            {
                throw new ClipException("Your last scenes are still being made. Try again in a moment.", 429);
            }
            if (Ingest.FreeBytes(_dir) is { } free && free < Reserve)
            {
                throw new ClipException("The server’s disk is almost full, so it can’t make a scene right now.", 507);
            }
            Put([.. Rows, scene]);
        }
    }

    public Scene? Update(string id, Func<Scene, Scene> change)
    {
        lock (Gate)
        {
            if (Get(id) is not { } s)
            {
                return null;
            }
            var next = change(s);
            Put(Rows.Select(x => x.Id == id ? next : x).ToList());
            return next;
        }
    }

    /// <summary>Takes it away with its video.</summary>
    public void Remove(string id)
    {
        lock (Gate)
        {
            Put(Rows.Where(x => x.Id != id).ToList());
        }
        TryDelete(VideoPath(id));
        TryDelete(ThumbPath(id));
    }

    public Scene? Like(string id, string accountId, bool on) =>
        Update(id, r => r.Likes.Contains(accountId) == on ? r : r with { Likes = on ? [.. r.Likes, accountId] : r.Likes.Where(x => x != accountId).ToList() });

    public Scene? Comment(string id, Account who, string? text, string? to = null) =>
        Update(id, r => r with { Comments = ClipComment.Add(r.Comments, who, text, to, "This scene") });

    public Scene? Uncomment(string id, string commentId) => Update(id, r => r with { Comments = r.Comments.Where(x => x.Id != commentId).ToList() });

    /// <summary>An account was removed. Its comments stay, with the name, as they do under clips.</summary>
    public void ForgetAccount(string accountId)
    {
        foreach (var x in All.Where(x => x.AccountId == accountId))
        {
            Remove(x.Id);
        }
        lock (Gate)
        {
            if (Rows.Any(x => x.Likes.Contains(accountId)))
            {
                Put(Rows.Select(x => x with { Likes = x.Likes.Where(l => l != accountId).ToList() }).ToList());
            }
        }
    }

    // ------------------------------------------------------------------ cutting

    /// <summary>Makes the video and its picture. Null when that failed, or when the scene was taken back meanwhile.</summary>
    public async Task<Scene?> CutAsync(string id, SceneCut cut)
    {
        var (video, thumb, ass) = (VideoPath(id), ThumbPath(id), Path.Combine(_dir, id + ".ass"));
        await _cutting.WaitAsync();
        try
        {
            if (Get(id) == null)
            {
                return null;
            }
            if (cut.Ass != null)
            {
                await File.WriteAllTextAsync(ass, cut.Ass);
            }
            var (code, _) = await Clips.RunAsync("ffmpeg", Args(cut, cut.Ass == null ? null : ass, video + ".tmp"), null, TimeSpan.FromMinutes(5));
            if (code != 0)
            {
                return null;
            }
            var (pc, json) = await Clips.RunAsync("ffprobe", ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", video + ".tmp"], null);
            if (pc != 0 || Clips.Probe(json) is not { Info: { VideoCodec: "h264", Width: > 0, Duration: > 0.5 } made })
            {
                AppLog.Warn($"scenes: {id} came out empty");
                return null;
            }
            var (tc, _) = await Clips.RunAsync("ffmpeg", ["-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-ss", Num(made.Duration / 2), "-i", video + ".tmp", "-map", "0:v:0", "-frames:v", "1",
                "-vf", "scale='min(960,iw)':-2", "-q:v", "4", "-f", "image2", "-update", "1", thumb + ".tmp"], null);
            if (tc != 0 || !File.Exists(thumb + ".tmp"))
            {
                return null;
            }
            File.Move(thumb + ".tmp", thumb, overwrite: true);
            File.Move(video + ".tmp", video, overwrite: true);
            if (Update(id, x => x with { Ready = true, Added = DateTime.UtcNow, Width = made.Width, Height = made.Height, Length = Math.Round(made.Duration, 1) }) is { } done)
            {
                return done;
            }
            TryDelete(video);
            TryDelete(thumb);
            return null;
        }
        finally
        {
            _cutting.Release();
            foreach (var f in new[] { ass, video + ".tmp", thumb + ".tmp" })
            {
                TryDelete(f);
            }
        }
    }

    /// <summary>Picture subtitles that came up before the scene began are only known to who reads the film from a bit earlier.</summary>
    private const double Before = 10;

    internal static List<string> Args(SceneCut c, string? ass, string output)
    {
        var lavfi = Streams.Lavfi(c.Url);
        var p = c.Probe;
        var pre = c.ImageSub != null && lavfi == null ? Math.Min(Before, c.Start) : 0;
        List<string> a = ["-hide_banner", "-loglevel", "error", "-nostdin", "-y"];
        if (lavfi != null)
        {
            a.AddRange(["-f", "lavfi", "-i", lavfi, "-f", "lavfi", "-i", "sine=frequency=330:sample_rate=48000"]);
        }
        else
        {
            a.AddRange(["-ss", Num(c.Start - pre), "-t", Num(c.Length + pre + Math.Abs(c.AudioDelay)), "-i", c.Url]);
        }

        // Up to 1080p, with square pixels, and in the colours of an ordinary screen.
        var vf = lavfi != null ? $"trim=start={Num(c.Start)},setpts=PTS-STARTPTS," : "";
        vf += "scale=w='trunc(iw*sar/2)*2':h=ih,setsar=1,scale=w='min(iw,1920)':h='min(ih,1080)':force_original_aspect_ratio=decrease:force_divisible_by=2";
        if (p.Hdr)
        {
            vf += ",zscale=t=linear:npl=203,format=gbrpf32le,zscale=p=bt709,tonemap=hable:desat=0,zscale=t=bt709:m=bt709:r=tv";
        }
        vf += ",format=yuv420p";
        var graph = $"[0:v:0]{vf}[pic]";
        if (ass != null)
        {
            graph += $";[pic]ass=filename={Escape(ass)}[out]";
        }
        else if (c.ImageSub is { } sub && lavfi == null)
        {
            // They are drawn for the whole screen, also when the film's black bars were cut off: the same width, and centred.
            // A wide film gets the bars back, or the lines that stand in them would be lost.
            var width = (int)(p.Width * Math.Min(1, Math.Min(1920d / Math.Max(1, p.Width), 1080d / Math.Max(1, p.Height)))) / 2 * 2;
            graph = $"[0:v:0]{vf},pad=w=iw:h='max(ih,trunc(iw*9/32)*2)':x=0:y=(oh-ih)/2[pic]";
            graph += $";[0:{sub}]scale={width}:-2{(c.SubDelay == 0 ? "" : $",setpts=PTS+{Num(c.SubDelay)}/TB")}[sub];[pic][sub]overlay=(W-w)/2:(H-h)/2:eof_action=pass,trim=start={Num(pre)},setpts=PTS-STARTPTS,format=yuv420p[out]";
        }
        else
        {
            graph += ";[pic]null[out]";
        }
        a.AddRange(["-filter_complex", graph, "-map", "[out]"]);

        var sound = lavfi != null ? "1:a:0" : c.Audio is { } i ? $"0:{i}" : null;
        if (sound != null)
        {
            var af = pre > 0 ? $"atrim=start={Num(pre)},asetpts=PTS-STARTPTS" : "";
            a.AddRange(["-map", sound, "-af", (Streams.WithDelay(af, c.AudioDelay) is { Length: > 0 } f ? f + "," : "") + "aresample=async=1", "-c:a", "aac", "-b:a", "160k", "-ac", "2", "-ar", "48000"]);
        }
        a.AddRange(["-t", Num(c.Length), "-c:v", "libx264", "-preset", "veryfast", "-crf", "22", "-maxrate", "6M", "-bufsize", "12M", "-profile:v", "high", "-g", "48",
            "-sn", "-dn", "-map_metadata", "-1", "-map_chapters", "-1", "-movflags", "+faststart", "-f", "mp4", output]);
        return a;
    }

    /// <summary>A file name inside a filter: once for the option, once for the graph around it.</summary>
    internal static string Escape(string path)
    {
        var s = path.Replace("\\", "\\\\").Replace(":", "\\:").Replace("'", "\\'");
        return System.Text.RegularExpressions.Regex.Replace(s, @"[\\'\[\],;]", m => "\\" + m.Value);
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
            AppLog.Warn($"scenes: {e.Message}");
        }
    }
}
