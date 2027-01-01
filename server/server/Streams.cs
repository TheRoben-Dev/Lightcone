using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Lightcone.Host;
using Lightcone.Host.Library;
using Lightcone.Playback;

namespace Lightcone.Web;

/// <summary>
/// What the device says it can decode (from canPlayType / MediaSource checks in the app, or a TV shell's
/// native player). Mkv: plays Matroska / WebM files as they are. Tracks: switches audio and subtitle
/// tracks inside a direct-played file itself, so a file with several audio tracks still direct plays.
/// Dts / TrueHd / Opus: decodes or passes those through (to a soundbar or receiver).
/// </summary>
public sealed record DeviceCaps(bool Hls = true, bool Hevc = false, bool Av1 = false, bool Hdr = false, bool DolbyVision = false, bool Ac3 = false, bool Eac3 = false, bool Flac = true,
    bool Mkv = false, bool Tracks = false, bool Dts = false, bool TrueHd = false, bool Opus = false)
{
    /// <summary>Tallest H.264 picture it decodes (0: any). Older Chromecasts stop at 1080p.</summary>
    public int MaxH264Height { get; init; }
}

public sealed record AudioTrack(int Index, string Codec, int Channels, string? Language, string? Title, bool Default);

public sealed record SubtitleTrack(int Index, string Codec, string? Language, string? Title, bool Default, bool Forced, bool Image)
{
    /// <summary>Seconds automatic sync moved this track by (null: not synced).</summary>
    public double? Synced { get; init; }
}

/// <param name="Bitrate">Overall bit rate in bits per second (0 when ffprobe didn't say).</param>
public sealed record ProbeInfo(string Container, double Duration, string VideoCodec, int Width, int Height, bool Hdr, bool DolbyVision, IReadOnlyList<AudioTrack> Audio, IReadOnlyList<SubtitleTrack> Subtitles, long Bitrate = 0)
{
    public IReadOnlyList<Chapter> Chapters { get; init; } = [];
}

/// <summary>A chapter in the file (seconds); the title is null for the plain "Chapter 3" kind.</summary>
public sealed record Chapter(double Start, string? Title);

public sealed record PlayRequest(string Id, double Start = 0, int? Audio = null, DeviceCaps? Caps = null, string? Quality = null, double? AudioDelay = null)
{
    /// <summary>Always an HLS stream, never the file itself: a TV that fetches it (AirPlay) can then show the subtitles too.</summary>
    public bool Hls { get; init; }
}

/// <summary>The answer to a play request: where the video element should point and how its clock maps to the film.</summary>
public sealed record PlayResponse(
    string Session,
    string Mode,
    string Url,
    double Offset,
    double Duration,
    int? Audio,
    IReadOnlyList<AudioTrack> AudioTracks,
    IReadOnlyList<SubtitleTrack> Subtitles,
    IReadOnlyList<Marker> Markers,
    string Reason)
{
    public IReadOnlyList<Chapter> Chapters { get; init; } = [];

    /// <summary>Dubbed anime: only a subtitle track for signs and songs shows by itself.</summary>
    public bool SignsOnly { get; init; }

    /// <summary>Tracks, speed and delays remembered for this show or movie.</summary>
    public TrackChoice? Choice { get; init; }

    /// <summary>The remembered subtitle in this file (null: none remembered, or nothing like it here).</summary>
    public int? SubtitlePick { get; init; }

    /// <summary>Audio delay in effect, in seconds (0 when the server can't shift this stream).</summary>
    public double AudioDelay { get; init; }

    /// <summary>
    /// The same stream at an address that needs no sign-in, for a TV that fetches it by itself (AirPlay,
    /// Google Cast): those never send this browser's cookie. The key in it lasts as long as the stream.
    /// </summary>
    public string TvUrl { get; init; } = "";

    /// <summary>The quality asked for, and whether other qualities can be picked.</summary>
    public string Quality { get; init; } = "original";
    public bool CanConvert { get; init; }
}

/// <summary>
/// Gets a film to Safari with as little work as possible: direct play for MP4 it can decode, a
/// remux to HLS (video copied untouched, audio converted only when needed) for MKV and friends, and
/// a full conversion (by Plex / Jellyfin when they can, else ffmpeg) only for codecs the device can't
/// play. Each play is a session with its own folder; idle sessions are stopped.
/// </summary>
public sealed class Streams : IDisposable
{
    private readonly AppHost _host;
    private readonly WebOptions _opts;
    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<string, Session> _sessions = new();
    private readonly ConcurrentDictionary<string, ProbeInfo> _probes = new();
    private readonly Timer _reaper;
    private readonly SubtitleStore _subs;
    private readonly SemaphoreSlim _syncing = new(1);

    public Streams(AppHost host, WebOptions opts, HttpClient http)
    {
        _host = host;
        _opts = opts;
        _http = http;
        _subs = new SubtitleStore(Path.Combine(opts.DataDir, "subtitles"));
        if (Directory.Exists(opts.StreamsDir))
        {
            try
            {
                Directory.Delete(opts.StreamsDir, true);
            }
            catch (IOException)
            {
            }
        }
        Directory.CreateDirectory(opts.StreamsDir);
        _reaper = new Timer(_ => Reap(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    public sealed class Session
    {
        public required string Id { get; init; }
        /// <summary>Opens this stream without signing in (see <see cref="PlayResponse.TvUrl"/>).</summary>
        public string Key { get; } = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        public required string Device { get; init; }
        public required string ItemId { get; init; }
        public required string Mode { get; init; }
        public required string Dir { get; init; }
        public required string Input { get; init; }
        public string? RemoteBase { get; init; }
        public Process? Ffmpeg { get; set; }
        public DateTime LastUsed { get; set; } = DateTime.UtcNow;
        public IReadOnlyList<SubtitleTrack> Subtitles { get; set; } = [];
        /// <summary>Content type for direct play (the original container).</summary>
        public string ContentType { get; init; } = "video/mp4";

        // For the stats API (who is watching what, and how).
        public DateTime Started { get; } = DateTime.UtcNow;
        public string Reason { get; set; } = "";
        public int? AudioIndex { get; set; }
        /// <summary>Video / audio reach the device untouched (false: converted by ffmpeg or the media server).</summary>
        public bool VideoDirect { get; set; } = true;
        public bool AudioDirect { get; set; } = true;
        /// <summary>Last position the player reported (/api/progress), in seconds of the film.</summary>
        public double? Position { get; set; }
        public bool Paused { get; set; }
        public DateTime? Reported { get; set; }
    }

    /// <summary>Every stream running now (the stats API merges these with Jellyfin's sessions).</summary>
    public IReadOnlyList<Session> Active => _sessions.Values.ToList();

    public ProbeInfo? ProbeOf(string itemId) => _probes.GetValueOrDefault(itemId);

    /// <summary>The file behind these items changed: what was read from it doesn't count any more.</summary>
    public void Forget(Func<string, bool> which)
    {
        foreach (var id in _probes.Keys.Where(which).ToList())
        {
            _probes.TryRemove(id, out _);
        }
    }

    /// <summary>Notes a device's playback position on its stream (from /api/progress).</summary>
    public void Report(string device, string itemId, double position, string? state)
    {
        foreach (var s in _sessions.Values.Where(s => s.Device == device && s.ItemId == itemId))
        {
            s.Position = position;
            s.Paused = state == "paused";
            s.Reported = DateTime.UtcNow;
            if (state != "stopped")
            {
                s.LastUsed = DateTime.UtcNow;
            }
        }
    }

    /// <summary>True while someone streamed in the last few minutes (updates wait).</summary>
    public bool Busy => _sessions.Values.Any(s => DateTime.UtcNow - s.LastUsed < TimeSpan.FromMinutes(5));

    public Session? Get(string id)
    {
        if (_sessions.TryGetValue(id, out var s))
        {
            s.LastUsed = DateTime.UtcNow;
            return s;
        }
        return null;
    }

    /// <summary>The stream a sign-in-free address belongs to.</summary>
    public Session? ByKey(string key)
    {
        var s = _sessions.Values.FirstOrDefault(s => s.Key == key);
        if (s != null)
        {
            s.LastUsed = DateTime.UtcNow;
        }
        return s;
    }

    /// <summary>Seconds of the film a remux has ready, counted from its start.</summary>
    public static double Ready(Session s)
    {
        try
        {
            return File.ReadLines(Path.Combine(s.Dir, "index.m3u8")).Where(l => l.StartsWith("#EXTINF:", StringComparison.Ordinal))
                .Sum(l => double.TryParse(l[8..].TrimEnd(','), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0);
        }
        catch (IOException)
        {
            return 0;
        }
    }

    // ---------------- probing ----------------

    public async Task<ProbeInfo?> ProbeAsync(MediaItem item, CancellationToken ct)
    {
        if (_probes.TryGetValue(item.Id, out var cached))
        {
            return cached;
        }
        if (item.PlayUrl is not { } url)
        {
            return null;
        }
        if (Lavfi(url) is not null)
        {
            var demo = new ProbeInfo("lavfi", item.Duration ?? 60, item.IsMusic ? "" : "rawvideo", 1280, 720, false, false,
                item.IsMusic ? [new AudioTrack(0, "pcm", 2, "en", null, true)] : [], []);
            return _probes[item.Id] = demo;
        }
        var psi = new ProcessStartInfo("ffprobe")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in new[] { "-v", "error", "-print_format", "json", "-show_format", "-show_streams", "-show_chapters", "-analyzeduration", "5000000", url })
        {
            psi.ArgumentList.Add(a);
        }
        using var p = Process.Start(psi)!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        string json;
        try
        {
            json = await p.StandardOutput.ReadToEndAsync(timeout.Token);
            await p.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch (InvalidOperationException) { }
            AppLog.Warn($"web: ffprobe timed out for {item.Id}");
            return null;
        }
        if (p.ExitCode != 0)
        {
            AppLog.Warn($"web: ffprobe failed for {item.Id}: {AppLog.Scrub(await p.StandardError.ReadToEndAsync(ct))}");
            return null;
        }
        var info = ParseProbe(json, item.Duration);
        if (info != null)
        {
            _probes[item.Id] = info;
        }
        return info;
    }

    internal static ProbeInfo? ParseProbe(string json, double? fallbackDuration)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var format = root.TryGetProperty("format", out var f) ? f : default;
        var container = format.ValueKind == JsonValueKind.Object && format.TryGetProperty("format_name", out var fn) ? fn.GetString() ?? "" : "";
        var duration = format.ValueKind == JsonValueKind.Object && format.TryGetProperty("duration", out var d) &&
                       double.TryParse(d.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var dd) ? dd : fallbackDuration ?? 0;
        var bitrate = format.ValueKind == JsonValueKind.Object && format.TryGetProperty("bit_rate", out var br) &&
                      long.TryParse(br.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bb) ? bb : 0;
        string vcodec = "";
        int w = 0, h = 0;
        bool hdr = false, dv = false;
        var audio = new List<AudioTrack>();
        var subs = new List<SubtitleTrack>();
        if (!root.TryGetProperty("streams", out var streams))
        {
            return null;
        }
        foreach (var s in streams.EnumerateArray())
        {
            var type = Str(s, "codec_type");
            var codec = Str(s, "codec_name") ?? "";
            var index = s.TryGetProperty("index", out var ix) ? ix.GetInt32() : 0;
            var tags = s.TryGetProperty("tags", out var t) ? t : default;
            var lang = tags.ValueKind == JsonValueKind.Object ? Str(tags, "language") : null;
            var title = tags.ValueKind == JsonValueKind.Object ? Str(tags, "title") : null;
            var disp = s.TryGetProperty("disposition", out var dsp) ? dsp : default;
            bool Flag(string name) => disp.ValueKind == JsonValueKind.Object && disp.TryGetProperty(name, out var v) && v.GetInt32() == 1;
            switch (type)
            {
                case "video" when vcodec == "" && !Flag("attached_pic"):
                    vcodec = codec;
                    w = s.TryGetProperty("width", out var ww) ? ww.GetInt32() : 0;
                    h = s.TryGetProperty("height", out var hh) ? hh.GetInt32() : 0;
                    hdr = Str(s, "color_transfer") is "smpte2084" or "arib-std-b67";
                    dv = s.TryGetProperty("side_data_list", out var sd) && sd.EnumerateArray().Any(x => (Str(x, "side_data_type") ?? "").Contains("DOVI", StringComparison.OrdinalIgnoreCase));
                    break;
                case "audio":
                    audio.Add(new AudioTrack(index, codec, s.TryGetProperty("channels", out var ch) ? ch.GetInt32() : 2, lang, title, Flag("default")));
                    break;
                case "subtitle":
                    subs.Add(new SubtitleTrack(index, codec, lang, title, Flag("default"), Flag("forced"), codec is "hdmv_pgs_subtitle" or "dvd_subtitle" or "dvb_subtitle"));
                    break;
            }
        }
        return new ProbeInfo(container, duration, vcodec, w, h, hdr, dv, audio, subs, bitrate) { Chapters = ParseChapters(root) };
    }

    /// <summary>Chapters worth showing: more than one, with generic names ("Chapter 01", "00:10:00.000") left out.</summary>
    internal static IReadOnlyList<Chapter> ParseChapters(JsonElement root)
    {
        var list = new List<Chapter>();
        if (root.TryGetProperty("chapters", out var chapters) && chapters.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in chapters.EnumerateArray())
            {
                if (double.TryParse(Str(c, "start_time"), NumberStyles.Float, CultureInfo.InvariantCulture, out var at))
                {
                    var title = c.TryGetProperty("tags", out var tags) ? Str(tags, "title")?.Trim() : null;
                    var generic = string.IsNullOrEmpty(title) || System.Text.RegularExpressions.Regex.IsMatch(title, @"^(chapter|kapitel)?\s*[\d:.]+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    list.Add(new Chapter(at, generic ? null : title));
                }
            }
        }
        return list.Count > 1 ? list.OrderBy(c => c.Start).ToList() : [];
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // ---------------- deciding ----------------

    internal static bool VideoOk(ProbeInfo p, DeviceCaps c) => p.VideoCodec switch
    {
        "h264" => c.MaxH264Height == 0 || p.Height <= c.MaxH264Height,
        "hevc" => c.Hevc,
        "av1" => c.Av1,
        _ => false,
    };

    internal static bool AudioOk(AudioTrack a, DeviceCaps c) => a.Codec switch
    {
        "aac" or "mp3" or "alac" => true,
        "flac" => c.Flac,
        "ac3" => c.Ac3,
        "eac3" => c.Eac3,
        "dts" => c.Dts,
        "truehd" => c.TrueHd,
        "opus" or "vorbis" => c.Opus,
        _ => false,
    };

    /// <summary>
    /// The content type to direct play this file with, or null when it needs a remux: MP4 / MOV for
    /// everyone, Matroska / WebM for players that say so, and the audio track must be playable and,
    /// unless the player switches tracks itself, the only one. Being flagged as the default isn't enough:
    /// files flag several tracks or the wrong one, and browsers go by the track order or the system language.
    /// </summary>
    public static string? DirectOk(ProbeInfo p, AudioTrack? audio, DeviceCaps c)
    {
        var type = p.Container.Contains("mp4", StringComparison.Ordinal) || p.Container.Contains("mov", StringComparison.Ordinal) ? "video/mp4"
            : c.Mkv && p.Container.Contains("webm", StringComparison.Ordinal) && !p.Container.Contains("matroska", StringComparison.Ordinal) ? "video/webm"
            : c.Mkv && (p.Container.Contains("matroska", StringComparison.Ordinal) || p.Container.Contains("webm", StringComparison.Ordinal)) ? "video/x-matroska"
            : null;
        if (type == null)
        {
            return null;
        }
        return audio == null || (AudioOk(audio, c) && (c.Tracks || p.Audio.Count == 1)) ? type : null;
    }

    /// <summary>The audio track to play: the asked one, else the first in a preferred language, else the default.</summary>
    internal static AudioTrack? PickAudio(ProbeInfo p, int? asked, IReadOnlyList<string> languages)
    {
        if (asked is { } i && p.Audio.FirstOrDefault(a => a.Index == i) is { } a1)
        {
            return a1;
        }
        foreach (var lang in languages)
        {
            if (p.Audio.FirstOrDefault(a => LangMatches(a.Language, lang)) is { } a2)
            {
                return a2;
            }
        }
        return p.Audio.FirstOrDefault(a => a.Default) ?? p.Audio.FirstOrDefault();
    }

    internal static TrackMark Mark(AudioTrack t) => new(t.Index, t.Language, t.Title);

    internal static TrackMark Mark(SubtitleTrack t) => new(t.Index, t.Language, t.Title, t.Forced);

    internal static int? RememberedAudio(IReadOnlyList<AudioTrack> tracks, TrackChoice? choice) =>
        choice?.AudioTrack?.Find(tracks.Select(Mark).ToList())?.Index;

    /// <summary>The track picked last time; after one found online, another episode's own found one in that language.</summary>
    internal static int? RememberedSubtitle(IReadOnlyList<SubtitleTrack> tracks, TrackChoice? choice) =>
        choice?.SubtitleTrack is not { } mark ? null
        : mark.Find(tracks.Select(Mark).ToList())?.Index
          ?? (mark.Index >= 1000 ? tracks.LastOrDefault(t => t.Index >= 1000 && t.Language == mark.Language)?.Index : null);

    internal static bool LangMatches(string? track, string want) =>
        track != null && (track.StartsWith(want, StringComparison.OrdinalIgnoreCase) ||
                          (want == "en" && track == "eng") || (want == "sv" && track is "swe" or "sve"));

    /// <summary>Items the library doesn't know (trailers and other extras).</summary>
    public Func<string, MediaItem?>? Fallback { get; set; }

    public async Task<PlayResponse?> StartAsync(PlayRequest req, string device, CancellationToken ct)
    {
        var item = _host.Library.Find(req.Id) ?? Fallback?.Invoke(req.Id);
        if (item?.PlayUrl is not { } url)
        {
            return null;
        }
        var choice = item.Kind is MediaKind.Movie or MediaKind.Episode && !Extras.Is(item.Id) ? _host.Library.Lists.TrackChoice(LibraryApi.ChoiceKey(item)) : null;
        var delay = Math.Clamp(req.AudioDelay ?? choice?.AudioDelay ?? 0, -10, 10);
        var res = await StartAsync(req, item, url, choice, delay, device, ct);
        if (res == null)
        {
            return null;
        }
        if (item.Kind is MediaKind.Movie or MediaKind.Episode && !Extras.Is(item.Id) && _sessions.TryGetValue(res.Session, out var playing))
        {
            // Subtitles found online earlier, and what automatic sync worked out.
            var notes = _subs.Of(item.Id);
            playing.Subtitles = [.. playing.Subtitles
                .Concat(notes.Found.Where(f => File.Exists(_subs.FileOf(item.Id, f.Index))).Select(f => new SubtitleTrack(f.Index, "ass", f.Language, f.Title, false, false, false)))
                .Select(t => t with { Synced = notes.Syncs.GetValueOrDefault(t.Index) is { } y && Math.Abs(y.Duration - res.Duration) < 1 ? y.Offset : null })];
            res = res with { Subtitles = playing.Subtitles };
        }
        var (tracks, signs) = AnimeTracks.Subtitles(choice, _host.Settings, _host.Library.IsAnime(item), res.AudioTracks.FirstOrDefault(a => a.Index == res.Audio)?.Language);
        return res with
        {
            Chapters = ProbeOf(item.Id)?.Chapters ?? [],
            Choice = tracks,
            SignsOnly = signs,
            SubtitlePick = signs ? null : RememberedSubtitle(res.Subtitles, tracks),
            AudioDelay = res.Mode is "remux" or "transcode" ? delay : 0,
            Quality = QualityFor(req, item).Id,
            CanConvert = _host.Library.CanConvert(item),
            TvUrl = _sessions.TryGetValue(res.Session, out var made) ? "/tv/" + made.Key + res.Url[("/stream/" + made.Id).Length..] : "",
        };
    }

    private Quality QualityFor(PlayRequest req, MediaItem item) =>
        QualityPolicy.Find(req.Quality ?? (_host.Library.IsRemote(item) ? _host.Settings.QualityAway : _host.Settings.Quality));

    private async Task<PlayResponse?> StartAsync(PlayRequest req, MediaItem item, string url, TrackChoice? choice, double delay, string device, CancellationToken ct)
    {
        // One stream per device: a new play (or a seek past what's ready) replaces the old one.
        foreach (var old in _sessions.Values.Where(s => s.Device == device).ToList())
        {
            Stop(old.Id);
        }
        var caps = req.Caps ?? new DeviceCaps();
        var probe = await ProbeAsync(item, ct);
        if (!Extras.Is(item.Id))
        {
            _ = _host.Library.PrepareAsync(item, CancellationToken.None);  // intro / credits markers
        }
        var markers = _host.Library.MarkersOf(item);
        var id = Guid.NewGuid().ToString("N")[..16];
        var dir = Path.Combine(_opts.StreamsDir, id);
        Directory.CreateDirectory(dir);
        var duration = probe?.Duration is > 0 ? probe.Duration : item.Duration ?? 0;
        var start = Math.Clamp(req.Start, 0, Math.Max(0, duration - 5));
        var source = _host.Library.Sources.FirstOrDefault(s => s.Id == item.SourceId);
        var quality = QualityFor(req, item);

        // Music and probe failures: let the server convert, or play the file as is.
        if (probe == null)
        {
            var conv = source?.StreamUrl(item, QualityPolicy.Find("20000"));
            return conv == null
                ? null
                : Register(new Session { Id = id, Device = device, ItemId = item.Id, Mode = "server", Dir = dir, Input = conv, RemoteBase = BaseOf(conv) },
                    $"/stream/{id}/p?u={B64(conv)}", 0, duration, null, [], [], markers, "The file couldn't be read, so the media server converts it.");
        }

        var audio = PickAudio(probe, req.Audio ?? RememberedAudio(probe.Audio, choice), AnimeTracks.Audio(choice, _host.Settings, _host.Library.IsAnime(item)));
        // Music: the file as it is when the browser plays it, else AAC in an audio-only HLS stream.
        if (item.IsMusic)
        {
            var c = probe.Container;
            var known = c.Contains("mp3", StringComparison.Ordinal) || c.Contains("mp4", StringComparison.Ordinal) || c.Contains("flac", StringComparison.Ordinal) || c == "aac";
            var lavfiM = Lavfi(url);
            if (lavfiM == null && audio != null && known && AudioOk(audio, caps))
            {
                return Register(new Session { Id = id, Device = device, ItemId = item.Id, Mode = "direct", Dir = dir, Input = url },
                    $"/stream/{id}/direct", 0, duration, audio.Index, probe.Audio, [], [], $"Direct play: {audio.Codec.ToUpperInvariant()} as it is.");
            }
            var ms = new Session { Id = id, Device = device, ItemId = item.Id, Mode = "remux", Dir = dir, Input = url };
            if (!StartFfmpeg(ms, MusicArgs(url, lavfiM, start, duration, audio, dir)))
            {
                return null;
            }
            _sessions[id] = ms;
            if (!await WaitForPlaylistAsync(ms, ct))
            {
                Stop(id);
                return null;
            }
            AppLog.Info($"web: music {item.Id} from {start:0}s for {device}");
            return new PlayResponse(id, ms.Mode, $"/stream/{id}/index.m3u8", start, duration, audio?.Index, probe.Audio, [], [],
                $"Converted to AAC by Lightcone{(audio != null ? $" ({audio.Codec.ToUpperInvariant()} isn't playable here)" : "")}.");
        }

        // Night mode, Clear voices and Media volume (desktop AudioFilters): applied while remuxing, so never direct play.
        var st = _host.Settings;
        var af = audio == null || item.Kind is not (MediaKind.Movie or MediaKind.Episode) || Extras.Is(item.Id)
            ? ""
            : FfmpegAf(Lightcone.Playback.AudioFilters.Build(st.NightMode, st.ClearVoices, audio.Channels, st.MediaGainDb));
        if (audio != null && !Extras.Is(item.Id))
        {
            af = WithDelay(af, delay);
        }
        var videoOk = probe.VideoCodec == "" || VideoOk(probe, caps);
        var lavfi = Lavfi(url);

        // A lower quality was asked for (away from home): the media server converts when it can.
        if (lavfi == null && !quality.Original && source != null && await source.StreamUrlAsync(item, quality, audio?.Index, ct) is { } q)
        {
            return Register(new Session { Id = id, Device = device, ItemId = item.Id, Mode = "server", Dir = dir, Input = q, RemoteBase = BaseOf(q) },
                $"/stream/{id}/p?u={B64(q)}", 0, duration, audio?.Index, probe.Audio, [], markers, $"Converted by {source.Name} to {quality.Label}.");
        }

        if (lavfi == null && af == "" && videoOk && !req.Hls && DirectOk(probe, audio, caps) is { } contentType)
        {
            var s = new Session { Id = id, Device = device, ItemId = item.Id, Mode = "direct", Dir = dir, Input = url, Subtitles = probe.Subtitles, ContentType = contentType };
            return Register(s, $"/stream/{id}/direct", 0, duration, audio?.Index, probe.Audio, probe.Subtitles, markers, "Direct play: the file as it is.");
        }

        if (lavfi == null && !videoOk && source != null && await source.StreamUrlAsync(item, QualityPolicy.Find("20000"), audio?.Index, ct) is { } conv2)
        {
            return Register(new Session { Id = id, Device = device, ItemId = item.Id, Mode = "server", Dir = dir, Input = conv2, RemoteBase = BaseOf(conv2) },
                $"/stream/{id}/p?u={B64(conv2)}", 0, duration, audio?.Index, probe.Audio, [], markers,
                $"This device can't decode {probe.VideoCodec.ToUpperInvariant()}, so {source.Name} converts it to H.264.");
        }

        // Remux (or, for codecs nothing else converts, an ffmpeg conversion) to HLS.
        var session = new Session { Id = id, Device = device, ItemId = item.Id, Mode = videoOk ? "remux" : "transcode", Dir = dir, Input = url, Subtitles = probe.Subtitles };
        var args = FfmpegArgs(url, lavfi, start, probe, audio, caps, videoOk, dir, af);
        var reason = videoOk
            ? $"Repackaged for this device, video untouched ({probe.VideoCodec.ToUpperInvariant()}{(probe.Hdr ? " HDR" : "")})" + (audio != null && !AudioOk(audio, caps) ? $", {audio.Codec.ToUpperInvariant()} audio converted." : ".")
            : $"Converted to H.264 by Lightcone ({probe.VideoCodec.ToUpperInvariant()} isn't playable here).";
        if (af != "")
        {
            reason += " " + string.Join(" and ", new[] { st.NightMode ? "Night mode" : null, st.ClearVoices ? "Clear voices" : null, st.MediaGainDb != 0 ? "Media volume" : null, delay != 0 ? "Audio delay" : null }.OfType<string>()) + " on the sound.";
        }
        session.Reason = reason;
        session.AudioIndex = audio?.Index;
        session.VideoDirect = videoOk && lavfi == null;
        var ca = args.IndexOf("-c:a");
        session.AudioDirect = ca >= 0 ? args[ca + 1] == "copy" : audio == null;
        if (!StartFfmpeg(session, args))
        {
            return null;
        }
        _sessions[id] = session;
        if (!await WaitForPlaylistAsync(session, ct))
        {
            Stop(id);
            return null;
        }
        var from = lavfi == null && videoOk && start > 0 ? await ActualStartAsync(session, start, ct) : start;
        AppLog.Info(string.Create(CultureInfo.InvariantCulture, $"web: {session.Mode} {item.Id} from {start:0.0}s (picture from {from:0.00}s) for {device}"));
        return new PlayResponse(id, session.Mode, $"/stream/{id}/index.m3u8", from, duration, audio?.Index, probe.Audio, probe.Subtitles, markers, reason);
    }

    private PlayResponse Register(Session s, string url, double offset, double duration, int? audio, IReadOnlyList<AudioTrack> tracks, IReadOnlyList<SubtitleTrack> subs, IReadOnlyList<Marker> markers, string reason)
    {
        s.Reason = reason;
        s.AudioIndex = audio;
        s.VideoDirect = s.AudioDirect = s.Mode == "direct";
        _sessions[s.Id] = s;
        AppLog.Info($"web: {s.Mode} {s.ItemId} for {s.Device}");
        return new PlayResponse(s.Id, s.Mode, url, offset, duration, audio, tracks, subs, markers, reason);
    }

    internal static List<string> FfmpegArgs(string url, string? lavfi, double start, ProbeInfo probe, AudioTrack? audio, DeviceCaps caps, bool videoOk, string dir, string af = "")
    {
        var a = new List<string> { "-hide_banner", "-loglevel", "warning", "-nostdin", "-y" };
        if (lavfi != null)
        {
            a.AddRange(["-f", "lavfi", "-i", lavfi]);
            if (probe.Audio.Count == 0)
            {
                a.AddRange(["-f", "lavfi", "-i", "sine=frequency=330:sample_rate=48000"]);
            }
            a.AddRange(["-ss", Num(start)]);
        }
        else
        {
            if (start > 0)
            {
                a.AddRange(["-ss", Num(start)]);
            }
            a.AddRange(["-i", url]);
        }
        if (lavfi != null)
        {
            a.AddRange(["-map", "0:v:0", "-map", probe.Audio.Count == 0 ? "1:a:0" : "0:a:0", "-t", Num(Math.Max(1, probe.Duration - start))]);
        }
        else
        {
            a.AddRange(["-map", "0:v:0"]);
            if (audio != null)
            {
                a.AddRange(["-map", $"0:{audio.Index}"]);
            }
        }
        if (videoOk && lavfi == null)
        {
            a.AddRange(["-c:v", "copy"]);
            if (probe.VideoCodec == "hevc")
            {
                a.AddRange(["-tag:v", "hvc1"]);  // Safari only plays HEVC in fMP4 tagged hvc1
            }
        }
        else
        {
            a.AddRange(["-c:v", "libx264", "-preset", "veryfast", "-crf", "21", "-maxrate", "12M", "-bufsize", "24M", "-pix_fmt", "yuv420p",
                "-vf", "scale=-2:'min(1080,ih)'", "-g", "96", "-keyint_min", "96", "-sc_threshold", "0", "-profile:v", "high"]);
        }
        if (audio == null && lavfi == null)
        {
            a.Add("-an");
        }
        else if (af != "")
        {
            a.AddRange(["-af", af, "-c:a", "aac", "-b:a", "192k", "-ac", "2"]);
        }
        else if (audio != null && lavfi == null && AudioOk(audio, caps) && audio.Codec != "flac")
        {
            a.AddRange(["-c:a", "copy"]);
        }
        else if (audio != null && audio.Channels > 2 && caps.Eac3)
        {
            a.AddRange(["-c:a", "eac3", "-b:a", "640k", "-ac", "6"]);
        }
        else
        {
            a.AddRange(["-c:a", "aac", "-b:a", "192k", "-ac", "2"]);
        }
        a.AddRange(["-sn", "-dn", "-max_muxing_queue_size", "4096",
            "-f", "hls", "-hls_time", "4", "-hls_list_size", "0", "-hls_playlist_type", "event",
            "-hls_segment_type", "fmp4", "-hls_fmp4_init_filename", "init.mp4",
            "-hls_flags", "independent_segments+temp_file", "-start_number", "0",
            "-hls_segment_filename", Path.Combine(dir, "seg%05d.m4s"), Path.Combine(dir, "index.m3u8")]);
        if (videoOk && lavfi == null && start > 0)
        {
            // Notes where the copied picture really begins (see ActualStartAsync).
            a.AddRange(["-map", "0:v:0", "-c:v", "copy", "-frames:v", "1", "-flush_packets", "1", "-f", "framecrc", Path.Combine(dir, "first.txt")]);
        }
        return a;
    }

    /// <summary>
    /// The moment of the film a remux's clock starts at. A copied picture can only begin at a keyframe, so
    /// asking for 1:03 may start at 0:56; taking 1:03 as the start would put every subtitle (and the
    /// position) that far off.
    /// </summary>
    private static async Task<double> ActualStartAsync(Session s, double asked, CancellationToken ct)
    {
        var note = Path.Combine(s.Dir, "first.txt");
        try
        {
            for (var i = 0; i < 20 && !File.Exists(note); i++)
            {
                await Task.Delay(50, ct);
            }
            if (File.Exists(note) && FirstPacket(await File.ReadAllLinesAsync(note, ct)) is { } inFilm)
            {
                var psi = new ProcessStartInfo("ffprobe") { UseShellExecute = false, RedirectStandardOutput = true };
                foreach (var x in new[] { "-v", "error", "-select_streams", "v:0", "-read_intervals", "%+#1", "-show_entries", "packet=pts_time", "-of", "csv=p=0",
                    $"concat:{Path.Combine(s.Dir, "init.mp4")}|{Path.Combine(s.Dir, "seg00000.m4s")}" })
                {
                    psi.ArgumentList.Add(x);
                }
                using var p = Process.Start(psi)!;
                var text = await p.StandardOutput.ReadToEndAsync(ct);
                await p.WaitForExitAsync(ct);
                var inStream = double.TryParse(text.Split('\n')[0].Trim().TrimEnd(','), NumberStyles.Float, CultureInfo.InvariantCulture, out var t) ? t : 0;
                return Math.Max(0, asked + inFilm - inStream);
            }
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception)
        {
            AppLog.Warn($"web: start of {s.ItemId}: {e.Message}");
        }
        AppLog.Warn($"web: couldn't tell where the picture of {s.ItemId} starts, subtitles may be off until the next seek");
        return asked;
    }

    /// <summary>The time of the first packet in an ffmpeg framecrc file, in seconds.</summary>
    internal static double? FirstPacket(IEnumerable<string> lines)
    {
        double unit = 0;
        foreach (var line in lines)
        {
            if (line.StartsWith("#tb 0:", StringComparison.Ordinal) && line[6..].Split('/') is [var n, var d] &&
                double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out var num) && double.TryParse(d, NumberStyles.Float, CultureInfo.InvariantCulture, out var den) && den > 0)
            {
                unit = num / den;
            }
            else if (!line.StartsWith('#') && line.Split(',') is { Length: >= 6 } p && long.TryParse(p[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pts) && unit > 0)
            {
                return pts * unit;
            }
        }
        return null;
    }

    internal static List<string> MusicArgs(string url, string? lavfi, double start, double duration, AudioTrack? audio, string dir)
    {
        var a = new List<string> { "-hide_banner", "-loglevel", "warning", "-nostdin", "-y" };
        if (lavfi != null)
        {
            a.AddRange(["-f", "lavfi", "-i", lavfi, "-ss", Num(start), "-t", Num(Math.Max(1, duration - start))]);
        }
        else
        {
            if (start > 0)
            {
                a.AddRange(["-ss", Num(start)]);
            }
            a.AddRange(["-i", url, "-map", audio != null ? $"0:{audio.Index}" : "0:a:0"]);
        }
        a.AddRange(["-vn", "-sn", "-dn", "-c:a", "aac", "-b:a", "256k", "-ac", "2",
            "-f", "hls", "-hls_time", "6", "-hls_list_size", "0", "-hls_playlist_type", "event",
            "-hls_segment_type", "fmp4", "-hls_fmp4_init_filename", "init.mp4",
            "-hls_flags", "independent_segments+temp_file", "-start_number", "0",
            "-hls_segment_filename", Path.Combine(dir, "seg%05d.m4s"), Path.Combine(dir, "index.m3u8")]);
        return a;
    }

    /// <summary>Adds an audio delay to an ffmpeg filter graph: positive plays the sound later, negative earlier.</summary>
    internal static string WithDelay(string af, double seconds)
    {
        if (Math.Abs(seconds) < 0.005)
        {
            return af;
        }
        var d = seconds > 0
            ? $"adelay={(int)Math.Round(seconds * 1000)}:all=1"
            : $"atrim=start={Num(-seconds)},asetpts=PTS-{Num(-seconds)}/TB";
        return af == "" ? d : $"{af},{d}";
    }

    /// <summary>mpv's "lavfi=[graph]" as a plain ffmpeg -af graph.</summary>
    internal static string FfmpegAf(string mpv) =>
        mpv.StartsWith("lavfi=[", StringComparison.Ordinal) && mpv.EndsWith(']') ? mpv[7..^1] : mpv;

    private static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>mpv's "av://lavfi:graph" (the demo library) as an ffmpeg lavfi graph, or null.</summary>
    internal static string? Lavfi(string url) => url.StartsWith("av://lavfi:", StringComparison.Ordinal) ? url["av://lavfi:".Length..] : null;

    private bool StartFfmpeg(Session s, List<string> args)
    {
        var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardInput = false };
        foreach (var x in args)
        {
            psi.ArgumentList.Add(x);
        }
        try
        {
            var p = Process.Start(psi)!;
            var log = new StringBuilder();
            p.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null && log.Length < 4000)
                {
                    log.AppendLine(e.Data);
                }
            };
            p.BeginErrorReadLine();
            p.EnableRaisingEvents = true;
            p.Exited += (_, _) =>
            {
                if (p.ExitCode != 0 && p.ExitCode != 255 && log.Length > 0)
                {
                    AppLog.Warn($"web: ffmpeg {s.Id} exited {p.ExitCode}: {AppLog.Scrub(log.ToString())}");
                }
            };
            s.Ffmpeg = p;
            return true;
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            AppLog.Error($"web: ffmpeg could not start ({e.Message}). Is ffmpeg installed?");
            return false;
        }
    }

    private static async Task<bool> WaitForPlaylistAsync(Session s, CancellationToken ct)
    {
        var playlist = Path.Combine(s.Dir, "index.m3u8");
        var until = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < until)
        {
            if (File.Exists(playlist) && (await File.ReadAllTextAsync(playlist, ct)).Contains(".m4s", StringComparison.Ordinal))
            {
                return true;
            }
            if (s.Ffmpeg is { HasExited: true })
            {
                return false;
            }
            await Task.Delay(150, ct);
        }
        return false;
    }

    public void Stop(string id)
    {
        if (_sessions.TryRemove(id, out var s))
        {
            try
            {
                if (s.Ffmpeg is { HasExited: false } p)
                {
                    p.Kill(true);
                }
            }
            catch (InvalidOperationException)
            {
            }
            _ = Task.Run(async () =>
            {
                await Task.Delay(1500);
                try
                {
                    Directory.Delete(s.Dir, true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            });
        }
    }

    private void Reap()
    {
        foreach (var s in _sessions.Values.Where(s => DateTime.UtcNow - s.LastUsed > TimeSpan.FromMinutes(2)).ToList())
        {
            AppLog.Info($"web: stream {s.Id} idle, stopping");
            Stop(s.Id);
        }
    }

    // ---------------- proxies ----------------

    /// <summary>Plays the original file through the server, with Range support (Safari needs it).</summary>
    public async Task ProxyDirectAsync(Session s, HttpContext ctx)
    {
        using var req = new HttpRequestMessage(HttpMethods.IsHead(ctx.Request.Method) ? HttpMethod.Head : HttpMethod.Get, s.Input);
        if (ctx.Request.Headers.Range.ToString() is { Length: > 0 } range)
        {
            req.Headers.TryAddWithoutValidation("Range", range);
        }
        using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted);
        ctx.Response.StatusCode = (int)res.StatusCode;
        ctx.Response.ContentType = s.ContentType;
        ctx.Response.Headers.AcceptRanges = "bytes";
        if (res.Content.Headers.ContentLength is { } len)
        {
            ctx.Response.ContentLength = len;
        }
        if (res.Content.Headers.ContentRange is { } cr)
        {
            ctx.Response.Headers.ContentRange = cr.ToString();
        }
        await using var body = await res.Content.ReadAsStreamAsync(ctx.RequestAborted);
        try
        {
            await body.CopyToAsync(ctx.Response.Body, 1 << 16, ctx.RequestAborted);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException)
        {
        }
    }

    /// <summary>Plex / Jellyfin HLS through the server: playlists are rewritten so every URI comes back here.</summary>
    public async Task ProxyHlsAsync(Session s, string encoded, HttpContext ctx, string? prefix = null)
    {
        prefix ??= "/stream/" + s.Id;
        string url;
        try
        {
            url = Encoding.UTF8.GetString(Convert.FromBase64String(encoded.Replace('-', '+').Replace('_', '/').PadRight(encoded.Length + (4 - encoded.Length % 4) % 4, '=')));
        }
        catch (FormatException)
        {
            ctx.Response.StatusCode = 400;
            return;
        }
        // Only URLs on the session's own media server: this is not an open proxy.
        if (s.RemoteBase == null || BaseOf(url) != s.RemoteBase)
        {
            ctx.Response.StatusCode = 403;
            return;
        }
        using var res = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted);
        ctx.Response.StatusCode = (int)res.StatusCode;
        var type = res.Content.Headers.ContentType?.MediaType ?? "";
        if (type.Contains("mpegurl", StringComparison.OrdinalIgnoreCase) || url.Contains(".m3u8", StringComparison.Ordinal))
        {
            var text = await res.Content.ReadAsStringAsync(ctx.RequestAborted);
            var baseUri = new Uri(url);
            var sb = new StringBuilder();
            foreach (var line in text.Split('\n'))
            {
                var l = line.TrimEnd('\r');
                if (l.Length > 0 && !l.StartsWith('#'))
                {
                    sb.Append($"{prefix}/p?u={B64(new Uri(baseUri, l).ToString())}\n");
                }
                else if (l.Contains("URI=\"", StringComparison.Ordinal))
                {
                    var i = l.IndexOf("URI=\"", StringComparison.Ordinal) + 5;
                    var j = l.IndexOf('"', i);
                    var abs = new Uri(baseUri, l[i..j]).ToString();
                    sb.Append(l[..i]).Append($"{prefix}/p?u={B64(abs)}").Append(l[j..]).Append('\n');
                }
                else
                {
                    sb.Append(l).Append('\n');
                }
            }
            ctx.Response.ContentType = "application/vnd.apple.mpegurl";
            await ctx.Response.WriteAsync(sb.ToString(), ctx.RequestAborted);
            return;
        }
        ctx.Response.ContentType = type.Length > 0 ? type : "video/mp2t";
        await using var body = await res.Content.ReadAsStreamAsync(ctx.RequestAborted);
        try
        {
            await body.CopyToAsync(ctx.Response.Body, 1 << 16, ctx.RequestAborted);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException)
        {
        }
    }

    /// <summary>
    /// An embedded subtitle track as a file the app's renderer reads: ASS for text (SRT is converted,
    /// styled ASS kept), SUP for Blu-ray image subtitles. Extracted once per session.
    /// </summary>
    /// <summary>A subtitle found online (a UTF-8 .srt / .ass / .vtt file): converted to .ass and added to the session as a track.</summary>
    public async Task<SubtitleTrack?> AddExternalAsync(Session s, string path, string language, string title, CancellationToken ct)
    {
        var file = Path.Combine(s.Dir, $"found-{Guid.NewGuid():N}");
        var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true };
        foreach (var x in new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-i", path, "-c:s", "ass", "-f", "ass", file + ".tmp" })
        {
            psi.ArgumentList.Add(x);
        }
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0 || !File.Exists(file + ".tmp"))
        {
            AppLog.Warn($"web: downloaded subtitle for {s.ItemId} couldn't be read: {AppLog.Scrub(await err)}");
            return null;
        }
        // Kept with the title, so it's still there after a seek restarts the stream, and next time.
        var saved = _subs.Add(s.ItemId, file + ".tmp", language, title);
        var track = new SubtitleTrack(saved.Index, "ass", language, title, false, false, false);
        s.Subtitles = [.. s.Subtitles, track];
        return track;
    }

    public async Task<(string Path, string Type)?> SubtitleAsync(Session s, int index, CancellationToken ct)
    {
        var track = s.Subtitles.FirstOrDefault(t => t.Index == index);
        if (track == null)
        {
            return null;
        }
        if (index >= 1000)
        {
            var found = _subs.FileOf(s.ItemId, index);
            return File.Exists(found) ? (found, "text/plain; charset=utf-8") : null;
        }
        var ext = track.Image ? "sup" : "ass";
        var file = Path.Combine(s.Dir, $"sub{index}.{ext}");
        if (!File.Exists(file))
        {
            var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true };
            foreach (var x in new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-i", s.Input, "-map", $"0:{index}", "-c:s", track.Image ? "copy" : "ass", "-f", track.Image ? "sup" : "ass", file + ".tmp" })
            {
                psi.ArgumentList.Add(x);
            }
            using var p = Process.Start(psi)!;
            var err = p.StandardError.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            if (p.ExitCode != 0 || !File.Exists(file + ".tmp"))
            {
                AppLog.Warn($"web: subtitle {index} of {s.ItemId} failed: {AppLog.Scrub(await err)}");
                return null;
            }
            File.Move(file + ".tmp", file, overwrite: true);
        }
        return (file, track.Image ? "application/octet-stream" : "text/plain; charset=utf-8");
    }

    /// <summary>A text subtitle's lines, moved to where automatic sync put them.</summary>
    public async Task<string?> SubtitleTextAsync(Session s, int index, CancellationToken ct)
    {
        if (await SubtitleAsync(s, index, ct) is not { } f)
        {
            return null;
        }
        var text = await File.ReadAllTextAsync(f.Path, ct);
        return ProbeOf(s.ItemId) is { } probe && _subs.SyncOf(s.ItemId, index, probe.Duration) is { } y ? SubtitleStyling.Retime(text, y.Ratio, y.Offset) : text;
    }

    /// <summary>Lines a text subtitle up with the film's sound and remembers it. Null: no answer the film backs up.</summary>
    public async Task<SubtitleTrack?> SyncSubtitleAsync(Session s, int index, CancellationToken ct)
    {
        if (s.Subtitles.FirstOrDefault(t => t.Index == index) is not { Image: false } || _host.Library.Find(s.ItemId) is not { PlayUrl: { } url } item ||
            Lavfi(url) != null || await ProbeAsync(item, ct) is not { } probe)
        {
            return null;
        }
        var audio = probe.Audio.FirstOrDefault(a => a.Index == s.AudioIndex) ?? PickAudio(probe, null, []);
        if (audio == null || await SubtitleAsync(s, index, ct) is not { } f)
        {
            return null;
        }
        // One at a time: the same machine may be converting video for someone.
        await _syncing.WaitAsync(ct);
        try
        {
            if (await SubtitleSync.RunAsync(url, audio, probe.Duration, await File.ReadAllTextAsync(f.Path, ct), ct) is not { } r)
            {
                return null;
            }
            return SetSync(s, index, new SubtitleStore.Sync(r.Offset, r.Ratio, probe.Duration));
        }
        finally
        {
            _syncing.Release();
        }
    }

    /// <summary>Stores a sync (null: the file's own times again) and returns the track with it.</summary>
    public SubtitleTrack? SetSync(Session s, int index, SubtitleStore.Sync? sync)
    {
        _subs.SetSync(s.ItemId, index, sync);
        s.Subtitles = [.. s.Subtitles.Select(t => t.Index == index ? t with { Synced = sync?.Offset } : t)];
        return s.Subtitles.FirstOrDefault(t => t.Index == index);
    }

    internal static string? BaseOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.GetLeftPart(UriPartial.Authority) : null;

    internal static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose()
    {
        _reaper.Dispose();
        foreach (var id in _sessions.Keys.ToList())
        {
            Stop(id);
        }
    }
}
