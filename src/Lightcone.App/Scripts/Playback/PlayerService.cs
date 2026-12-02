using Godot;
using Lightcone.App.Ui;
using Lightcone.Host;
using Lightcone.Host.Library;
using Lightcone.Playback;

namespace Lightcone.App.Playback;

/// <summary>
/// Owns the one libmpv player the app uses for video and music, and its render target: a Godot
/// texture mpv draws into on the render thread (GL), or a CPU buffer we upload (software path).
/// Any view (the full-screen player, the desktop mini player) shows <see cref="Texture"/>.
/// Progress is saved every few seconds and when playback stops, through the library, so both UI
/// modes and every source share it.
/// </summary>
public partial class PlayerService : Node
{
    private MpvPlayer? _mpv;
    private MpvRenderContext? _render;
    private ImageTexture? _texture;
    private Image? _image;
    private byte[] _buffer = [];
    private Vector2I _size = new(1280, 720);
    private int _fbo;
    private bool _software;
    private double _saveClock;
    private bool _ending;

    public static PlayerService Instance { get; private set; } = null!;

    /// <summary>What's loaded (playing or paused), or null.</summary>
    public MediaItem? Current { get; private set; }

    /// <summary>The picture mpv draws into. Null until something with video plays.</summary>
    public Texture2D? Texture => _texture;

    public bool HasVideo { get; private set; }

    public bool Active => Current != null && _mpv != null;

    public bool Paused => _mpv?.Paused ?? true;

    public double Position { get; private set; }

    /// <summary>
    /// Where the bar and clock should show: the target of a seek that is still in flight (for up to
    /// a second and a half), else <see cref="Position"/>. Keeps rapid presses adding up visibly.
    /// </summary>
    public double DisplayPosition =>
        _seekTarget is { } t && Time.GetTicksMsec() - _seekAt < 1500 && Math.Abs(Position - t) > 1 ? t : Position;

    private double? _seekTarget;
    private ulong _seekAt;
    private ulong _lastStepAt;
    private int _stepRun;
    private int _stepDir;

    public double? Duration { get; private set; }

    /// <summary>The intro/credits marker under the playhead, if any.</summary>
    public Marker? ActiveMarker { get; private set; }

    private (string, double)? _autoSkipped;

    public IReadOnlyList<MediaTrack> Tracks { get; private set; } = [];

    /// <summary>hwdec mpv actually uses ("vaapi", "videotoolbox", "no"...), for the info panel and the log.</summary>
    public string HwdecCurrent { get; private set; } = "";

    public string RenderPath => _software ? "software" : $"OpenGL ({GlProc.Api})";

    /// <summary>The GPU vendor the hwdec order was picked for (Linux).</summary>
    public GpuVendor Vendor { get; private set; } = GpuVendor.Unknown;

    /// <summary>The hwdec modes mpv tries, in order, after dropping ones the loaded libmpv lacks ("nvdec,vaapi-copy,auto-copy-safe").</summary>
    public string HwdecOrder { get; private set; } = "";

    /// <summary>How the current hwdec's frames reach the screen ("zero-copy", "CPU copy"...), for the stats overlay.</summary>
    public string FramePath => _software && HwdecCurrent is not ("" or "no") ? "CPU copy (software drawing)" : HwdecPolicy.FramePath(HwdecCurrent);

    /// <summary>Raised when an item can't be opened or played (mpv's end-file error): the item and mpv's reason.</summary>
    public event Action<MediaItem, string>? LoadFailed;

    /// <summary>Raised on the main thread the first time a frame of the current item is on screen (or, for audio, when it starts).</summary>
    public event Action<MediaItem>? FirstFrame;

    private bool _decoderLogged;

    /// <summary>Raised on load, track changes, end and stop (UI refresh).</summary>
    public event Action? Changed;

    /// <summary>Raised when the current item ends by itself.</summary>
    public event Action<MediaItem>? Finished;

    // ---- sleep timer ----

    /// <summary>Sleep timer: seconds of playback left before it pauses (null = off).</summary>
    public double? SleepLeft { get; private set; }

    /// <summary>Sleep timer set to stop at the end of what's playing (no next episode).</summary>
    public bool SleepAtEnd { get; private set; }

    /// <summary>What the sleep timer was set to (minutes, -1 end of item, 0 off).</summary>
    public int SleepChoice { get; private set; }

    /// <summary>Volume fades over this long before the sleep timer pauses.</summary>
    public const double SleepFadeSeconds = 30;

    /// <summary>Raised when the sleep timer paused or stopped playback.</summary>
    public event Action? SleepFired;

    /// <summary>Sets the sleep timer: minutes from now, 0 = off, -1 = at the end of this episode / movie.</summary>
    public void SetSleep(int minutes)
    {
        RestoreVolume();
        SleepAtEnd = minutes < 0;
        SleepLeft = minutes > 0 ? minutes * 60 : null;
        SleepChoice = minutes;
        AppLog.Info($"sleep timer: {(minutes > 0 ? $"{minutes} min" : minutes < 0 ? "end of item" : "off")}");
        Changed?.Invoke();
    }

    /// <summary>"Sleep in 24 min", "Sleep after this episode", or null when off.</summary>
    public string? SleepText => SleepAtEnd ? $"Sleep after this {(Current?.Kind == MediaKind.Episode ? "episode" : "one")}"
        : SleepLeft is { } left ? $"Sleep in {Math.Max(1, (int)Math.Ceiling(left / 60))} min" : null;

    private bool _faded;

    private void RestoreVolume()
    {
        if (_faded)
        {
            _faded = false;
            Guard(() => _mpv?.SetString("volume", "100"));
        }
    }

    /// <summary>Called by the player when it finishes an item: true when the sleep timer ends playback here.</summary>
    public bool SleepEndsHere()
    {
        if (!SleepAtEnd)
        {
            return false;
        }
        SleepAtEnd = false;
        SleepChoice = 0;
        AppLog.Info("sleep timer: stopped at the end");
        SleepFired?.Invoke();
        return true;
    }

    private void TickSleep(double delta)
    {
        if (SleepLeft is not { } left || _mpv == null || _mpv.Paused)
        {
            return;
        }
        left -= delta;
        if (left <= 0)
        {
            SleepLeft = null;
            SleepChoice = 0;
            _mpv.Paused = true;
            SaveProgress(PlaybackState.Paused);
            RestoreVolume();
            AppLog.Info("sleep timer: paused");
            SleepFired?.Invoke();
            Changed?.Invoke();
            return;
        }
        SleepLeft = left;
        if (left < SleepFadeSeconds)
        {
            _faded = true;
            var v = (int)(100 * Math.Clamp(left / SleepFadeSeconds, 0.05, 1));
            Guard(() => _mpv.SetString("volume", v.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
    }

    // ---- speed and delays (remembered per show / movie) ----

    public double Speed { get; private set; } = 1;
    public double SubDelay { get; private set; }
    public double AudioDelay { get; private set; }

    private static string Num(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    public void SetSpeed(double v)
    {
        Speed = Math.Clamp(v, 0.25, 4);
        Guard(() => _mpv?.SetString("speed", Num(Speed)));
        if (TrackKey(Current) is { } key)
        {
            Host.Library.Lists.RememberPlayback(key, speed: Speed);
        }
        Changed?.Invoke();
    }

    public void SetSubDelay(double v)
    {
        SubDelay = Math.Round(v, 2);
        Guard(() => _mpv?.SetString("sub-delay", Num(SubDelay)));
        if (TrackKey(Current) is { } key)
        {
            Host.Library.Lists.RememberPlayback(key, subDelay: SubDelay);
        }
        Changed?.Invoke();
    }

    public void SetAudioDelay(double v)
    {
        AudioDelay = Math.Round(v, 2);
        Guard(() => _mpv?.SetString("audio-delay", Num(AudioDelay)));
        if (TrackKey(Current) is { } key)
        {
            Host.Library.Lists.RememberPlayback(key, audioDelay: AudioDelay);
        }
        Changed?.Invoke();
    }

    // ---- chapters ----

    /// <summary>Chapters of what's playing (from the file), in order.</summary>
    public IReadOnlyList<Chapter> Chapters { get; private set; } = [];

    public Chapter? CurrentChapter => Chapter.At(Chapters, Position);

    /// <summary>Next (+1) or previous (-1) chapter; "previous" restarts the current one unless it just began.</summary>
    public bool StepChapter(int dir)
    {
        if (Chapters.Count == 0)
        {
            return false;
        }
        var cur = CurrentChapter;
        Chapter? target;
        if (dir > 0)
        {
            target = Chapters.FirstOrDefault(c => c.Start > Position + 0.5);
        }
        else
        {
            target = cur != null && Position - cur.Start > 3 ? cur : Chapters.LastOrDefault(c => c.Start < (cur?.Start ?? Position) - 0.5) ?? Chapters[0];
        }
        if (target == null)
        {
            return false;
        }
        SeekTo(target.Start);
        return true;
    }

    // ---- quality ----

    /// <summary>Quality picked in the player's options for this run of the app (else Settings).</summary>
    public string? QualityOverride { get; private set; }

    /// <summary>The quality <paramref name="item"/> plays at: the player's pick, else home / away from Settings.</summary>
    public Quality QualityFor(MediaItem item) =>
        !Host.Library.CanConvert(item) ? QualityPolicy.Original
        : QualityPolicy.Find(QualityOverride ?? (Host.Library.IsRemote(item) ? Host.Settings.QualityAway : Host.Settings.Quality));

    /// <summary>What mpv opens: a downloaded copy, a server-converted stream, or the file.</summary>
    private string? UrlFor(MediaItem item)
    {
        if (Host.Downloads.LocalFile(item) is { } local)
        {
            AppLog.Info($"playing the download of {item.Id}");
            return local;
        }
        var q = QualityFor(item);
        var url = Host.Library.StreamUrl(item, q);
        if (!q.Original)
        {
            AppLog.Info($"quality {q.Id} for {item.Id}");
        }
        return url;
    }

    /// <summary>Picks another quality from the player's options: reopens what's playing at the same spot.</summary>
    public void SetQuality(string id)
    {
        QualityOverride = id;
        if (Current is { } cur && _mpv != null)
        {
            var at = Position;
            Play(cur, startAt: at);
        }
    }

    // ---- sound: night mode and clear voices ----

    private int? AudioChannels => Tracks.FirstOrDefault(t => t.Kind == TrackKind.Audio && t.Selected)?.Channels;

    private string _af = "";

    /// <summary>Sets mpv's audio filters from Settings (Night mode, Clear voices) for the playing track.</summary>
    public void ApplyAudioFilters()
    {
        var s = Host.Settings;
        var video = HasVideo || Current?.Kind is MediaKind.Movie or MediaKind.Episode;
        var af = AudioFilters.Build(video && s.NightMode, video && s.ClearVoices, AudioChannels, s.MediaGainDb);
        if (af == _af || _mpv == null)
        {
            return;
        }
        _af = af;
        AppLog.Info($"audio filters: {(af.Length == 0 ? "none" : af)}");
        Guard(() => _mpv.SetString("af", af));
    }

    /// <summary>Saves Media volume (dB) and applies it to what's playing.</summary>
    public void SetMediaGain(int db)
    {
        Host.SaveSettings(Host.Settings with { MediaGainDb = AudioFilters.SnapGain(db) });
        ApplyAudioFilters();
        Changed?.Invoke();
    }

    /// <summary>mpv's audio-channels for a Speakers setting.</summary>
    public static string ChannelsFor(string speakers) => speakers switch
    {
        "stereo" => "stereo",
        "5.1" => "5.1,stereo",
        "7.1" => "7.1,5.1,stereo",
        _ => "auto-safe",
    };

    /// <summary>Saves Speakers and tells mpv (it reopens the audio output).</summary>
    public void SetSpeakers(string speakers)
    {
        Host.SaveSettings(Host.Settings with { Speakers = speakers });
        Guard(() => _mpv?.SetString("audio-channels", ChannelsFor(speakers)));
        _audioOutLogged = "";
        Changed?.Invoke();
    }

    private string _audioOutLogged = "";

    /// <summary>Logs the track's channels against what goes to the speakers, once per change.</summary>
    private void LogAudioOut()
    {
        if (_mpv == null)
        {
            return;
        }
        var line = $"audio: track {_mpv.GetString("audio-params/hr-channels") ?? "?"} -> out {_mpv.GetString("audio-out-params/hr-channels") ?? "?"}"
            + $" via {_mpv.GetString("current-ao") ?? "?"} ({_mpv.GetString("audio-device") ?? "?"}), media volume {Host.Settings.MediaGainDb} dB";
        if (line != _audioOutLogged && _mpv.GetString("audio-out-params/hr-channels") is { Length: > 0 })
        {
            _audioOutLogged = line;
            AppLog.Info(line);
        }
    }

    /// <summary>Volume up or down by <paramref name="step"/> percent (phone remote), up to 150.</summary>
    public void NudgeVolume(int step)
    {
        Guard(() => _mpv?.Command("add", "volume", step.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (_mpv?.GetString("volume") is { } v)
        {
            Changed?.Invoke();
            VolumeText = $"Volume {v.Split('.')[0]}%";
        }
    }

    public void ToggleMute() => Guard(() => _mpv?.Command("cycle", "mute"));

    /// <summary>mpv's volume in percent (100 = as mixed; the media volume setting is a separate gain), 0 while muted.</summary>
    public double Volume
    {
        get
        {
            if (_mpv == null)
            {
                return 100;
            }
            if (Property("mute") == "yes")
            {
                return 0;
            }
            return double.TryParse(Property("volume"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 100;
        }
    }

    /// <summary>Sets the volume in percent, 0 to 150 (MPRIS, the desktop's volume slider for Lightcone).</summary>
    public void SetVolume(double percent)
    {
        var v = Math.Clamp(percent, 0, 150);
        Guard(() =>
        {
            _mpv?.SetString("mute", "no");
            _mpv?.SetString("volume", Num(v));
        });
        VolumeText = $"Volume {v:0}%";
        Changed?.Invoke();
    }

    /// <summary>
    /// What plays before the current item: the previous film of a programme or queue, the previous
    /// episode, or the previous track of the album. Null in a shuffle or at the start.
    /// </summary>
    public MediaItem? PreviousFor(MediaItem? cur)
    {
        if (cur == null || ShuffleShow != null)
        {
            return null;
        }
        if (Programme is { } prog && prog.FindIndex(f => f.Id == cur.Id) is var at && at >= 0)
        {
            return at > 0 ? prog[at - 1] : null;
        }
        if (cur.Kind == MediaKind.Episode)
        {
            return Host.Library.PreviousEpisode(cur);
        }
        if (cur.Kind == MediaKind.Track && cur.ParentId is { } album)
        {
            return Host.Library.Children(album).Where(t => t.Playable).TakeWhile(t => t.Id != cur.Id).LastOrDefault();
        }
        return null;
    }

    /// <summary>Plays <see cref="PreviousFor"/> from its start; null when there is none.</summary>
    public MediaItem? PlayPrevious()
    {
        if (PreviousFor(Current) is not { } prev)
        {
            return null;
        }
        AutoRun = 0;
        AppLog.Info($"previous: {prev.Id}");
        Play(prev, fromStart: true);
        return prev;
    }

    /// <summary>
    /// Turns shuffle on or off for the show playing without interrupting the episode: on, the next
    /// episode is a random one (as from the show's Shuffle); off, episodes go on in order.
    /// </summary>
    public void SetShuffle(bool on)
    {
        if (!on)
        {
            ShuffleShow = null;
        }
        else if (Current is { Kind: MediaKind.Episode, ParentId: { } show } cur && ShuffleShow != show)
        {
            ShuffleShow = show;
            _shufflePlayed.Clear();
            _shufflePlayed.Add(cur.Id);
        }
        Changed?.Invoke();
    }

    public bool Muted => _mpv?.GetString("mute") == "yes";

    /// <summary>The last volume change, for a toast.</summary>
    public string? VolumeText { get; private set; }

    /// <summary>Applies Settings' subtitle size and look to what's playing now.</summary>
    public void ApplySubtitleLook()
    {
        if (_mpv == null)
        {
            return;
        }
        var s = Host.Settings;
        var o = SubtitleLook.Options(s.SubtitleScale, s.SubtitleColor, s.SubtitleStyle, s.SubtitlePosition, s.SubtitleBold);
        var oldMpv = false;
        foreach (var (k, v) in o)
        {
            try
            {
                _mpv.SetString(k, v);
            }
            catch (MpvException e)
            {
                oldMpv |= k == "sub-border-style";
                // mpv before 0.38 calls the outline "border".
                var older = k.Replace("sub-outline-", "sub-border-", StringComparison.Ordinal);
                if (older != k)
                {
                    Guard(() => _mpv.SetString(older, v));
                }
                else
                {
                    AppLog.Info($"subtitle look: {k}={v}: {e.Message}");
                }
            }
        }
        if (oldMpv && s.SubtitleStyle == "box")
        {
            // Before sub-border-style, a box is a shadow drawn behind the text in the background colour.
            Guard(() => _mpv.SetString("sub-shadow-offset", "4"));
            Guard(() => _mpv.SetString("sub-shadow-color", o["sub-back-color"]));
        }
    }

    /// <summary>
    /// Loads an external subtitle file or URL and shows it: selects the new track and makes sure
    /// subtitles are visible. Returns null when it's on screen, else why not.
    /// </summary>
    public string? AddSubtitle(string url, string? title = null, string? lang = null)
    {
        if (_mpv == null || Current == null)
        {
            return "Nothing is playing.";
        }
        var where = url.Contains("://", StringComparison.Ordinal) ? new Uri(url).Host : "a file";
        var before = _mpv.Tracks.Where(t => t.Kind == TrackKind.Subtitle).Select(t => t.Id).ToHashSet();
        try
        {
            _mpv.Command("sub-add", url, "select", title ?? "Downloaded", lang ?? "");
        }
        catch (MpvException e)
        {
            AppLog.Warn($"subtitle add failed: {title} from {where}: {e.Message}");
            return "The player couldn't open that subtitle: " + e.Message;
        }
        Tracks = _mpv.Tracks;
        var added = Tracks.Where(t => t.Kind == TrackKind.Subtitle && !before.Contains(t.Id)).OrderByDescending(t => t.Id).FirstOrDefault()
            ?? Tracks.Where(t => t.Kind == TrackKind.Subtitle && t.External).OrderByDescending(t => t.Id).FirstOrDefault();
        if (added == null)
        {
            AppLog.Warn($"subtitle add: no new track after loading {title} from {where}");
            return "The player loaded the file but found no subtitles in it.";
        }
        // "select" should have picked it; if something else won, pick it by id. Re-setting sid to
        // the track it already is restarts the track and drops what's on screen, so only on a miss.
        var sid = _mpv.GetString("sid");
        if (sid != added.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            AppLog.Info($"subtitle add: sid was {sid}, selecting {added.Id}");
            Guard(() => _mpv.SelectSubtitle(added.Id));
        }
        if (_mpv.GetString("sub-visibility") == "no")
        {
            Guard(() => _mpv.SetString("sub-visibility", "yes"));
        }
        if (TrackKey(Current) is { } key)
        {
            // Next time (this movie, or the show's next episode) prefer this language and keep subtitles on.
            Host.Library.Lists.RememberTracks(key, subtitle: added.Language ?? lang, subtitlesOff: false);
        }
        AppLog.Info($"subtitle added: {title} ({lang}) from {where} as track {added.Id}, sid now {_mpv.GetString("sid")}");
        Changed?.Invoke();
        return null;
    }

    public void SetNightMode(bool on)
    {
        Host.SaveSettings(Host.Settings with { NightMode = on });
        ApplyAudioFilters();
        Changed?.Invoke();
    }

    public void SetClearVoices(bool on)
    {
        Host.SaveSettings(Host.Settings with { ClearVoices = on });
        ApplyAudioFilters();
        Changed?.Invoke();
    }

    /// <summary>Seek bar thumbnails for what's playing, when its server has them.</summary>
    public SeekPreview? Preview => Current is { } c ? Host.Library.PreviewOf(c) : null;

    // ---- what plays next: in order, or shuffled ----

    /// <summary>The show being shuffled (random episodes in a row), or null.</summary>
    public string? ShuffleShow { get; private set; }

    private readonly HashSet<string> _shufflePlayed = new();

    /// <summary>Plays random episodes of a show, one after another.</summary>
    public void Shuffle(MediaItem show)
    {
        ShuffleShow = show.Id;
        _shufflePlayed.Clear();
        AutoRun = 0;
        if (UpNextFor(null) is { } first)
        {
            Play(first, fromStart: Host.Library.PositionOf(first) == null);
        }
    }

    /// <summary>
    /// What plays after <paramref name="done"/>: a random episode not played yet in this shuffle
    /// (unwatched ones first), else the next episode or track.
    /// </summary>
    public MediaItem? UpNextFor(MediaItem? done)
    {
        if (ShuffleShow is { } show && (done == null || done.ParentId == show))
        {
            var eps = Host.Library.Children(show).Where(e => e.Playable && e.Id != done?.Id && !_shufflePlayed.Contains(e.Id)).ToList();
            if (eps.Count == 0)
            {
                return null;
            }
            var fresh = eps.Where(e => !Host.Library.IsWatched(e)).ToList();
            var pool = fresh.Count > 0 && Random.Shared.Next(3) > 0 ? fresh : eps;
            return pool[Random.Shared.Next(pool.Count)];
        }
        if (done != null && Programme is { } prog && prog.FindIndex(f => f.Id == done.Id) is >= 0 and var at)
        {
            return at + 1 < prog.Count ? prog[at + 1] : null;
        }
        return done == null ? null : Host.Library.NextAfter(done);
    }

    /// <summary>A festival night's films, played back to back (null = none).</summary>
    public List<MediaItem>? Programme { get; private set; }

    public string? ProgrammeName { get; private set; }

    /// <summary>Starts a programme: its films play one after another (the first may get the pre-show).</summary>
    public void SetProgramme(string name, IReadOnlyList<MediaItem> films)
    {
        Programme = films.ToList();
        ProgrammeName = name;
        AppLog.Info($"programme '{name}': {string.Join(", ", films.Select(f => f.Id))}");
    }

    /// <summary>
    /// When something stops: the item, where it got to, its length, and whether it ran to the end
    /// (Lights down puts the room back, Ticket stubs and the Review card follow). Fires once per stop.
    /// </summary>
    public event Action<MediaItem, double, double?, bool>? Ended;

    private string? _endedFor;
    private (string Id, DateTime At)? _reconnected;

    /// <summary>
    /// The stream stopped well before the film's end: the server or network dropped it (the
    /// computer slept, the screen went off, Wi-Fi blinked, a Plex session timed out). That is not
    /// the end of the movie, so it's never marked watched or reviewed. The first time, the same
    /// spot is opened again; if it drops again within a minute, playback stops with the place
    /// saved and says so.
    /// </summary>
    private bool EndedEarly(MediaItem item)
    {
        var full = item.Duration ?? Duration;
        if (full is not { } d || d < 120 || item.PlayUrl?.StartsWith("av://", StringComparison.Ordinal) == true)
        {
            return false;  // unknown length, a clip, or a generated sample: trust the end
        }
        var at = _mpv?.Position ?? Position;
        if (at >= d - Math.Max(90, d * 0.05))
        {
            return false;  // the end, or the credits
        }
        _ending = true;  // until the reload below starts (Play clears it)
        // What gets saved on the way out (the reload or the stop) is the place in the whole film,
        // not the end of the broken stream, whose own length may be all that arrived.
        Position = at;
        Duration = d;
        var again = _reconnected is { } r && r.Id == item.Id && DateTime.UtcNow - r.At < TimeSpan.FromMinutes(1);
        AppLog.Warn($"stream of {item.Id} ended early at {at:0}s of {d:0}s{(again ? ", again: stopping" : ", opening it again")}");
        if (again || item.SourceId == ExtraSource)
        {
            _reconnected = null;
            Callable.From(() =>
            {
                if (Current?.Id != item.Id)
                {
                    return;
                }
                Position = at;
                Stop();  // saves the place; not finished
                if (item.SourceId != ExtraSource)
                {
                    Main.Instance.Error($"Lost the stream from the server at {MediaItem.FormatDuration(at, true)}. Your place is saved: Resume carries on from there.");
                }
            }).CallDeferred();
            return true;
        }
        _reconnected = (item.Id, DateTime.UtcNow);
        var paused = _mpv?.Paused ?? false;
        Callable.From(() =>
        {
            if (Current?.Id == item.Id)
            {
                Play(item, startAt: at);
                if (paused)
                {
                    Pause(true);
                }
                Main.Instance.Toast("The stream dropped: picking up where it stopped");
            }
        }).CallDeferred();
        return true;
    }

    private void NoteEnded(MediaItem item, double position, double? duration, bool finished)
    {
        if (_endedFor == item.Id)
        {
            return;
        }
        _endedFor = item.Id;
        Ended?.Invoke(item, position, duration, finished);
    }

    /// <summary>Episodes in a row that started by themselves (no button pressed since): for "Still watching?".</summary>
    public int AutoRun { get; private set; }

    /// <summary>Any press in the player: the viewer is still there.</summary>
    public void NoteInput() => AutoRun = 0;

    /// <summary>True when the next autoplay should ask "Still watching?" first.</summary>
    public bool ShouldAskStillWatching => Host.Settings.StillWatchingAfter is > 0 and var n && AutoRun >= n;

    /// <summary>Plays what comes after the current item; <paramref name="auto"/> when nobody pressed anything.</summary>
    public MediaItem? PlayNext(bool auto)
    {
        if (Current is not { } cur || UpNextFor(cur) is not { } next)
        {
            return null;
        }
        if (Position > 0 && Duration is { } d && Position >= d - Math.Max(120, d * 0.08))
        {
            Host.Library.SetWatched(cur, true);  // leaving during the credits counts as watched
        }
        AutoRun = auto ? AutoRun + 1 : 0;
        AppLog.Info($"next{(auto ? " (auto)" : "")}: {next.Id}");
        Play(next, fromStart: true);
        return next;
    }

    private static AppHost Host => Main.Instance.Host!;

    public override void _EnterTree() => Instance = this;

    public override void _Ready()
    {
        _software = OS.GetCmdlineUserArgs().Contains("--video-sw") || OS.GetEnvironment("LIGHTCONE_VIDEO_SW") == "1"
                    || DisplayServer.GetName() == "headless";  // no GL context to draw into (CI self-test)
    }

    /// <summary>True when libmpv can be loaded; otherwise a reason for the user.</summary>
    public static bool EngineAvailable(out string? why) => MpvLibrary.TryLoad(out why);

    private Dictionary<string, string> Options()
    {
        var s = Host.Settings;
        var os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";
        var egl = UsesEgl;
        var o = new Dictionary<string, string>
        {
            // The vendor-neutral list every libmpv build accepts; the vendor's own order (NVDEC...)
            // is set right after start-up, once mpv has said which hwdec names it knows.
            ["hwdec"] = _software ? (s.Hwdec == HwdecPolicy.Off ? "no" : "auto-copy-safe") : HwdecPolicy.Resolve(s.Hwdec, os, egl),
            ["config"] = "no",
            ["alang"] = string.Join(',', s.AudioLanguages),
            ["slang"] = string.Join(',', s.SubtitleLanguages),
            ["sub-auto"] = "fuzzy",
            ["sub-ass-override"] = "scale",
            ["audio-display"] = "no",
            ["gapless-audio"] = "weak",
            ["prefetch-playlist"] = "yes",
            ["volume-max"] = "150",
            ["audio-channels"] = ChannelsFor(s.Speakers),
            ["msg-level"] = "all=warn",
        };
        // Only the size here: the rest of the subtitle look is set after start-up, one option at a
        // time, because older libmpv builds lack some (sub-border-style) and an unknown option here
        // would stop the player from starting at all.
        o["sub-scale"] = (s.SubtitleScale / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        if (s.SubtitleLanguages.Count == 0)
        {
            o["sid"] = "no";
            o["subs-with-matching-audio"] = "forced";
        }
        if (OS.GetCmdlineUserArgs().Contains("--smoke") || OS.GetCmdlineUserArgs().Contains("--self-test") || OS.GetEnvironment("LIGHTCONE_SELF_TEST") == "1" || OS.GetEnvironment("LIGHTCONE_AO") is { Length: > 0 })
        {
            o["ao"] = OS.GetEnvironment("LIGHTCONE_AO") is { Length: > 0 } ao ? ao : "null";
        }
        return o;
    }

    private bool EnsurePlayer()
    {
        if (_mpv != null)
        {
            return true;
        }
        try
        {
            GlProc.Detect();
            _mpv = new MpvPlayer(Options());
            foreach (var p in new[] { "pause", "track-list", "duration", "hwdec-current", "aid", "sid", "chapter-list", "audio-out-params" })
            {
                _mpv.Observe(p);
            }
            AppLog.Info($"mpv {_mpv.GetString("mpv-version")} from {MpvLibrary.LoadedFrom}{(MpvLibrary.FromOverride ? " (LIGHTCONE_LIBMPV)" : "")}, client API {MpvLibrary.ApiVersion}, render {RenderPath}");
            ApplyCacheDirs();
            ApplyHwdecOrder();
            ApplySubtitleLook();
        }
        catch (Exception e) when (e is MpvException or DllNotFoundException or EntryPointNotFoundException)
        {
            AppLog.Error("mpv: " + e.Message);
            Main.Instance.Error("Can't play: the playback engine (libmpv) didn't load. " + e.Message);
            _mpv = null;
            return false;
        }
        if (_software)
        {
            _render = MpvRenderContext.CreateSoftware(_mpv);
        }
        else
        {
            RenderingServer.CallOnRenderThread(Callable.From(CreateGlContext));
        }
        return true;
    }

    private static bool UsesEgl =>
        OperatingSystem.IsLinux() && (RenderingServer.GetCurrentRenderingDriverName() == "opengl3_es" || DisplayServer.GetName() == "Wayland");

    /// <summary>
    /// The hwdec order for this GPU (NVDEC first on NVIDIA's driver, VA-API first on AMD / Intel),
    /// minus the names this libmpv build doesn't know: mpv rejects a whole list over one unknown name.
    /// </summary>
    private void ApplyHwdecOrder()
    {
        var s = Host.Settings;
        var os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";
        Vendor = os == "linux"
            ? HwdecPolicy.DetectVendor(RenderingServer.GetVideoAdapterVendor(), RenderingServer.GetVideoAdapterName(), File.Exists("/proc/driver/nvidia/version"))
            : GpuVendor.Unknown;
        var order = _software
            ? (s.Hwdec == HwdecPolicy.Off ? ["no"] : HwdecPolicy.Order(HwdecPolicy.Copy, os, false, Vendor))
            : HwdecPolicy.Order(s.Hwdec, os, UsesEgl, Vendor);
        // Lightcone's bundle has FFmpeg inside: skip what it wasn't built with (a system libmpv: let mpv try).
        var builtIn = MpvLibrary.BuiltInHwaccels();
        var ok = HwdecPolicy.Supported(order, name =>
        {
            var family = name.EndsWith("-copy", StringComparison.Ordinal) ? name[..^5] : name;
            if (builtIn != null && !name.StartsWith("auto", StringComparison.Ordinal) && name != "no" && !builtIn.Contains(family))
            {
                return false;
            }
            try
            {
                _mpv!.SetString("hwdec", name);
                return true;
            }
            catch (MpvException)
            {
                return false;
            }
        });
        HwdecOrder = string.Join(',', ok);
        Guard(() => _mpv!.SetString("hwdec", HwdecOrder));
        var dropped = order.Except(ok).ToList();
        AppLog.Info($"hwdec order for {Vendor} GPU: {HwdecOrder}{(dropped.Count > 0 ? $" (this libmpv lacks {string.Join(", ", dropped)})" : "")}");
    }

    /// <summary>Anything libmpv might cache (shaders, ICC profiles, the demuxer's disk cache) goes under Lightcone's XDG cache folder.</summary>
    private void ApplyCacheDirs()
    {
        var dir = Path.Combine(Host.Paths.Cache, "mpv");
        foreach (var (opt, sub) in new[] { ("gpu-shader-cache-dir", "shaders"), ("icc-cache-dir", "icc"), ("demuxer-cache-dir", "demux") })
        {
            try
            {
                _mpv!.SetString(opt, Path.Combine(dir, sub));
            }
            catch (MpvException)
            {
                // older libmpv without this option: it has nothing to cache there either
            }
        }
    }

    private unsafe void CreateGlContext()
    {
        try
        {
            GlProc.Init();
            Gl.Load();
            if (!Gl.Loaded)
            {
                throw new InvalidOperationException("GL functions not found");
            }
            _render = MpvRenderContext.CreateOpenGl(_mpv!, &GlProc.MpvGetProc);
        }
        catch (Exception e)
        {
            // Some drivers / contexts can't do it: fall back to the software path for this run.
            AppLog.Warn($"GL render path unavailable ({e.Message}); using software rendering");
            _software = true;
            _render = MpvRenderContext.CreateSoftware(_mpv!);
        }
    }

    /// <summary>Plays <paramref name="item"/>; resumes where it was left unless <paramref name="fromStart"/> (or <paramref name="startAt"/> seconds).</summary>
    public void Play(MediaItem item, bool fromStart = false, double? startAt = null)
    {
        if (item.PlayUrl == null || !EnsurePlayer())
        {
            return;
        }
        SaveProgress(PlaybackState.Stopped);
        FlushHistory();
        if (ShuffleShow != null && item.ParentId != ShuffleShow)
        {
            ShuffleShow = null;
        }
        if (ShuffleShow != null)
        {
            _shufflePlayed.Add(item.Id);
        }
        if (Current is { } before && before.Id != item.Id)
        {
            NoteEnded(before, Position, Duration, false);
        }
        if (Programme != null && item.SourceId != ExtraSource && Programme.All(f => f.Id != item.Id))
        {
            Programme = null;
            ProgrammeName = null;
        }
        _endedFor = null;
        RestoreVolume();
        var start = startAt ?? (fromStart ? 0 : Host.Library.PositionOf(item) ?? 0);
        if (startAt == null && start > 0 && Host.Settings.SmartResume && item.Kind is MediaKind.Movie or MediaKind.Episode)
        {
            // Back up a little (more after a long break) so the last line plays again.
            var last = Host.Library.LastViewed(item);
            var rewind = ResumePolicy.Rewind(last is { } t ? DateTime.UtcNow - t.ToUniversalTime() : null);
            start = Math.Max(0, start - rewind);
        }
        Chapters = [];
        Current = item;
        _frameShown = false;
        _decoderLogged = false;
        Position = start;
        _seekTarget = null;
        Duration = item.Duration;
        HasVideo = item.Kind is not (MediaKind.Track or MediaKind.Album);
        ActiveMarker = null;
        _ending = false;
        _saveClock = 0;
        AppLog.Info($"play {item.Id} '{item.Title}' from {start:0}s");
        try
        {
            ApplyTrackChoice(item);
            ApplySubtitleLook();
            _mpv!.Load(UrlFor(item) ?? item.PlayUrl!, start);
            _mpv.Paused = false;
        }
        catch (MpvException e)
        {
            Main.Instance.Error($"Couldn't open {item.Title}: {e.Message}");
            Current = null;
        }
        if (Current != null)
        {
            // Intro / credits markers from the server, ready by the time the intro plays.
            _ = Host.Library.PrepareAsync(item);
        }
        Changed?.Invoke();
    }

    public void TogglePause()
    {
        if (_mpv != null && Current != null)
        {
            _mpv.Paused = !_mpv.Paused;
            SaveProgress(_mpv.Paused ? PlaybackState.Paused : PlaybackState.Playing);
        }
    }

    /// <summary>Pauses or resumes without a progress report (the pre-show's card).</summary>
    public void Pause(bool on)
    {
        if (_mpv != null && Current != null)
        {
            _mpv.Paused = on;
        }
    }

    public void SeekBy(double seconds)
    {
        if (_mpv != null && Current != null)
        {
            var from = DisplayPosition;
            Guard(() => _mpv.Seek(seconds, relative: true));
            MarkSeek(from + seconds);
        }
    }

    public void SeekTo(double seconds)
    {
        if (_mpv != null && Current != null)
        {
            Guard(() => _mpv.Seek(Math.Max(0, seconds)));
            MarkSeek(seconds);
        }
    }

    /// <summary>
    /// One skip press (<paramref name="dir"/> -1 back, +1 forward) by the step from Settings. Presses
    /// that follow each other quickly in the same direction (a held trigger or key) speed up: after
    /// three, each jumps twice as far, after six four times, after ten eight times.
    /// </summary>
    public void Step(int dir)
    {
        var now = Time.GetTicksMsec();
        var since = now - _lastStepAt;
        if (dir == _stepDir && since < 180)
        {
            return;  // d-pad and key auto-repeat come faster than seeks are useful; the multiplier speeds up instead
        }
        _stepRun = dir == _stepDir && since < 800 ? _stepRun + 1 : 0;
        _stepDir = dir;
        _lastStepAt = now;
        var s = Host.Settings;
        var step = dir < 0 ? s.SeekBack : s.SeekForward;
        var mult = _stepRun >= 10 ? 8 : _stepRun >= 6 ? 4 : _stepRun >= 3 ? 2 : 1;
        SeekBy(dir * step * mult);
    }

    private void MarkSeek(double target)
    {
        _seekTarget = Math.Clamp(target, 0, Duration ?? double.MaxValue);
        _seekAt = Time.GetTicksMsec();
    }

    /// <summary>During an episode's end credits with another episode after it: what the skip button plays instead.</summary>
    public MediaItem? NextInsteadOfCredits =>
        ActiveMarker is { Kind: Marker.Credits } && Current is { Kind: MediaKind.Episode } cur && !SleepAtEnd ? UpNextFor(cur) : null;

    public string? SkipLabel => ActiveMarker is { } m ? NextInsteadOfCredits != null ? "Next episode" : m.Label : null;

    public void SkipMarker()
    {
        if (NextInsteadOfCredits is { } next && Current is { } cur)
        {
            AppLog.Info($"credits: on to {next.Id}");
            Host.Library.SetWatched(cur, true);
            AutoRun = 0;
            Play(next, fromStart: true);
            return;
        }
        if (ActiveMarker is { } m)
        {
            SeekTo(m.End);
        }
    }

    /// <summary>Reads an mpv property as text (null when nothing is loaded or it doesn't exist).</summary>
    public string? Property(string name)
    {
        try
        {
            return _mpv?.GetString(name);
        }
        catch (MpvException)
        {
            return null;
        }
    }

    public void SelectAudio(int id)
    {
        Guard(() => _mpv?.SelectAudio(id));
        if (TrackKey(Current) is { } key && Tracks.FirstOrDefault(t => t.Id == id && t.Kind == TrackKind.Audio)?.Language is { } lang)
        {
            Host.Library.Lists.RememberTracks(key, audio: lang);
        }
    }

    public void SelectSubtitle(int? id)
    {
        Guard(() => _mpv?.SelectSubtitle(id));
        if (TrackKey(Current) is { } key)
        {
            var lang = id is { } i ? Tracks.FirstOrDefault(t => t.Id == i && t.Kind == TrackKind.Subtitle)?.Language : null;
            Host.Library.Lists.RememberTracks(key, subtitle: lang, subtitlesOff: id == null);
        }
    }

    /// <summary>Tracks are remembered per show (every episode) or per movie.</summary>
    private static string? TrackKey(MediaItem? item) => item switch
    {
        { Kind: MediaKind.Episode, ParentId: { } show } => show,
        { Kind: MediaKind.Movie or MediaKind.Episode } => item.Id,
        _ => null,
    };

    /// <summary>Before a file loads: the show's remembered audio / subtitle languages first, then the settings'.</summary>
    private void ApplyTrackChoice(MediaItem item)
    {
        var s = Host.Settings;
        var pref = TrackKey(item) is { } key ? Host.Library.Lists.TrackChoice(key) : null;
        var alang = (pref?.Audio is { } a ? s.AudioLanguages.Prepend(a) : s.AudioLanguages).Distinct();
        var slang = (pref?.Subtitle is { } sl ? s.SubtitleLanguages.Prepend(sl) : s.SubtitleLanguages).Distinct();
        var off = pref?.SubtitlesOff ?? s.SubtitleLanguages.Count == 0;
        if (pref != null && pref.Subtitle != null && !pref.SubtitlesOff)
        {
            off = false;
        }
        _mpv!.SetString("alang", string.Join(',', alang));
        _mpv.SetString("slang", string.Join(',', slang));
        _mpv.SetString("aid", "auto");
        _mpv.SetString("sid", off ? "no" : "auto");
        // mpv keeps these across files: set each one, remembered or default.
        Speed = pref?.Speed ?? 1;
        SubDelay = pref?.SubDelay ?? 0;
        AudioDelay = pref?.AudioDelay ?? 0;
        _mpv.SetString("speed", Num(Speed));
        _mpv.SetString("sub-delay", Num(SubDelay));
        _mpv.SetString("audio-delay", Num(AudioDelay));
        if (pref != null)
        {
            AppLog.Info($"tracks for {item.Id}: audio {pref.Audio ?? "default"}, subtitles {(off ? "off" : pref.Subtitle ?? "default")}, speed {Speed}, delays {SubDelay}/{AudioDelay}");
        }
    }

    /// <summary>Stops playback (saving where it was) and frees nothing: the next Play reuses the player.</summary>
    public void Stop()
    {
        if (Current == null)
        {
            return;
        }
        SaveProgress(PlaybackState.Stopped);
        FlushHistory();
        AppLog.Info($"stop {Current.Id} at {Position:0}s");
        NoteEnded(Current, Position, Duration, false);
        Current = null;
        Programme = null;
        ProgrammeName = null;
        ShuffleShow = null;
        SleepLeft = null;
        SleepAtEnd = false;
        SleepChoice = 0;
        RestoreVolume();
        HasVideo = false;
        Guard(() => _mpv?.Command("stop"));
        Changed?.Invoke();
    }

    private static void Guard(Action a)
    {
        try
        {
            a();
        }
        catch (MpvException e)
        {
            AppLog.Warn("mpv: " + e.Message);
        }
    }

    private double _watchedSeconds;

    /// <summary>Source id of trailers and extras: played as is, with no progress or history kept.</summary>
    public const string ExtraSource = "extra";

    /// <summary>A download played (maybe offline): its state goes to the server again once it's reachable.</summary>
    private void NoteDownload(MediaItem item)
    {
        if (Host.Downloads.Of(item.Id) != null)
        {
            Host.Downloads.NoteProgress(item.Id);
        }
    }

    /// <summary>Opened files and extras stay out of the history.</summary>
    private static bool Untracked(MediaItem item) => item.SourceId is "file" or ExtraSource;

    /// <summary>Adds the time watched since the last call to the history (the stats page).</summary>
    private void FlushHistory(bool finished = false, bool flush = true)
    {
        if (Current is not { } item || Untracked(item) || (_watchedSeconds < 1 && !finished))
        {
            _watchedSeconds = 0;
            return;
        }
        var show = item.ParentId != null ? Host.Library.Find(item.ParentId) : null;
        Host.Library.History.Add(item, show, _watchedSeconds, finished, flush: flush);
        _watchedSeconds = 0;
    }

    private void SaveProgress(PlaybackState state = PlaybackState.Playing)
    {
        if (Current is { } item && Position > 0 && item.SourceId != ExtraSource)
        {
            // A stream that is dropping reports only the part that arrived as its length; judge
            // the place against the whole film, or a save just before the drop reads as watched.
            var full = item.Duration is { } d && d >= 120 && Duration is { } got && got < d * 0.9
                && item.PlayUrl?.StartsWith("av://", StringComparison.Ordinal) != true ? d : Duration;
            Host.Library.Report(item, Position, full, state);
            NoteDownload(item);
        }
    }

    public override void _Process(double delta)
    {
        if (_mpv == null)
        {
            return;
        }
        foreach (var e in _mpv.Poll())
        {
            switch (e.Id)
            {
                case MpvEventId.FileLoaded:
                    HwdecCurrent = _mpv.GetString("hwdec-current") ?? "";
                    Tracks = _mpv.Tracks;
                    HasVideo = Tracks.Any(t => t.Kind == TrackKind.Video) && Current?.Kind is not (MediaKind.Track or MediaKind.Album);
                    Chapters = Chapter.ParseList(_mpv.GetString("chapter-list"));
                    if (!HasVideo)
                    {
                        _frameShown = true;
                    }
                    ApplyAudioFilters();
                    AppLog.Info($"loaded: {Tracks.Count} tracks, {Chapters.Count} chapters, hwdec {HwdecCurrent}, {_mpv.GetString("video-codec")}");
                    Changed?.Invoke();
                    break;
                case MpvEventId.PropertyChange when e.Property is "track-list" or "aid" or "sid":
                    var channels = AudioChannels;
                    Tracks = _mpv.Tracks;
                    if (AudioChannels != channels)
                    {
                        ApplyAudioFilters();
                    }
                    Changed?.Invoke();
                    break;
                case MpvEventId.PropertyChange when e.Property == "chapter-list" && Current != null:
                    Chapters = Chapter.ParseList(_mpv.GetString("chapter-list"));
                    Changed?.Invoke();
                    break;
                case MpvEventId.PropertyChange when e.Property == "audio-out-params":
                    LogAudioOut();
                    break;
                case MpvEventId.PropertyChange when e.Property == "hwdec-current":
                    HwdecCurrent = _mpv.GetString("hwdec-current") ?? "";
                    break;
                case MpvEventId.PropertyChange when e.Property == "duration":
                    // Generated streams (the sample library) report only what's been read so far.
                    Duration = Current?.PlayUrl?.StartsWith("av://", StringComparison.Ordinal) == true
                        ? Current.Duration
                        : _mpv.Duration ?? Current?.Duration;
                    break;
                case MpvEventId.PropertyChange when e.Property == "pause":
                    Changed?.Invoke();
                    break;
                case MpvEventId.EndFile when e.EndReason == 4 && Current is { } failed && !_ending:
                    // An error, not the end: the file is missing, unreadable or nothing in it plays.
                    var why = e.Error != 0 ? MpvPlayer.ErrorText(e.Error) : "unknown error";
                    AppLog.Warn($"can't play {failed.Id}: {why}");
                    LoadFailed?.Invoke(failed, why);
                    break;
                case MpvEventId.EndFile when e.EndReason == 0 && Current is { } done && !_ending:
                    if (EndedEarly(done))
                    {
                        break;
                    }
                    _ending = true;
                    FlushHistory(finished: true);
                    if (done.SourceId != ExtraSource)
                    {
                        Host.Library.Report(done, Duration ?? Position, Duration, PlaybackState.Stopped);
                        NoteDownload(done);
                    }
                    NoteEnded(done, Duration ?? Position, Duration, true);
                    Finished?.Invoke(done);
                    break;
            }
        }
        if (Current != null)
        {
            Position = _mpv.Position ?? Position;
            if (_mpv.GetString("eof-reached") == "yes" && !_ending && Current is { } item && !EndedEarly(item))
            {
                // keep-open=yes: the end shows as eof-reached, not end-file.
                _ending = true;
                FlushHistory(finished: true);
                if (item.SourceId != ExtraSource)
                {
                    Host.Library.Report(item, Duration ?? Position, Duration, PlaybackState.Stopped);
                    NoteDownload(item);
                }
                NoteEnded(item, Duration ?? Position, Duration, true);
                Finished?.Invoke(item);
            }
            ActiveMarker = Host.Library.MarkersOf(Current).FirstOrDefault(m => Position >= m.Start && Position < m.End - 1);
            if (ActiveMarker is { Kind: Marker.Intro } intro && Host.Settings.AutoSkipIntro && _autoSkipped != (Current.Id, intro.Start))
            {
                _autoSkipped = (Current.Id, intro.Start);  // once: seeking back into it plays it
                AppLog.Info($"auto-skip intro of {Current.Id}");
                SkipMarker();
                Main.Instance.Toast("Skipped the intro");
            }
            if (!_mpv.Paused)
            {
                _watchedSeconds += delta * Speed;
            }
            TickSleep(delta);
            _saveClock += delta;
            if (_saveClock >= ResumePolicy.SaveIntervalSeconds && !_mpv.Paused)
            {
                _saveClock = 0;
                SaveProgress();
                FlushHistory(flush: false);
            }
        }
        DrawFrame();
        if (Current is { } shown && _frameShown && !_decoderLogged)
        {
            // Once per playback, when the decoder has settled: which one, and how frames reach the screen.
            _decoderLogged = true;
            if (HasVideo)
            {
                HwdecCurrent = _mpv.GetString("hwdec-current") ?? HwdecCurrent;
                AppLog.Info($"decoder: {(HwdecCurrent is "" or "no" ? "software" : HwdecCurrent)} ({FramePath}) for {_mpv.GetString("video-codec") ?? "?"}, render {RenderPath}, tried {HwdecOrder}");
            }
            FirstFrame?.Invoke(shown);
        }
    }

    private void EnsureTexture(Vector2I size)
    {
        if (_texture != null && _size == size)
        {
            return;
        }
        _size = size;
        _image = Image.CreateEmpty(size.X, size.Y, false, Image.Format.Rgba8);
        _image.Fill(Colors.Black);
        if (_texture == null)
        {
            _texture = ImageTexture.CreateFromImage(_image);
        }
        else
        {
            _texture.SetImage(_image);
        }
        _buffer = new byte[size.X * size.Y * 4];
        if (!_software && _fbo != 0)
        {
            var old = _fbo;
            _fbo = 0;
            RenderingServer.CallOnRenderThread(Callable.From(() => Gl.DeleteFramebuffer(old)));
        }
    }

    /// <summary>Video size to render at: the video's own, capped to the window (no point drawing 4K into 800p).</summary>
    private Vector2I TargetSize()
    {
        var w = (int)(_mpv?.GetDouble("video-params/dw") ?? 1280);
        var h = (int)(_mpv?.GetDouble("video-params/dh") ?? 720);
        if (w <= 0 || h <= 0)
        {
            (w, h) = (1280, 720);
        }
        var win = DisplayServer.WindowGetSize();
        var scale = Math.Min(1.0, Math.Min((double)Math.Max(640, win.X) / w, (double)Math.Max(360, win.Y) / h));
        return new Vector2I(Math.Max(2, (int)(w * scale)) & ~1, Math.Max(2, (int)(h * scale)) & ~1);
    }

    /// <summary>
    /// Set by the player while nobody is interacting (controls hidden, no input): frames are then
    /// presented at the video's own cadence, which a VRR screen follows. Otherwise the UI runs at
    /// the display's full rate.
    /// </summary>
    public bool Paced { get; set; }

    private volatile bool _frameShown;

    /// <summary>The current item's first picture has been drawn (or it has no picture): loading is over.</summary>
    public bool FrameShown => _frameShown;

    /// <summary>True while a new video frame is waiting to be drawn.</summary>
    public bool FramePending => _render?.FramePending == true;

    private void DrawFrame()
    {
        if (_render == null || !HasVideo)
        {
            return;
        }
        // Never on the software path: that renders on the main loop, where waiting stalls input.
        _render.PaceToVideo = Paced && !_software;
        EnsureTexture(TargetSize());
        if (_software)
        {
            if (_render.TakeFrame())
            {
                _render.RenderSoftware(_buffer, _size.X, _size.Y);
                _frameShown = true;
                _image!.SetData(_size.X, _size.Y, false, Image.Format.Rgba8, _buffer);
                _texture!.Update(_image);
            }
            return;
        }
        var tex = _texture!;
        var size = _size;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            if (_render == null || !_render.TakeFrame())
            {
                return;
            }
            if (_fbo == 0)
            {
                _fbo = Gl.FramebufferFor(RenderingServer.TextureGetNativeHandle(tex.GetRid()));
                if (_fbo == 0)
                {
                    AppLog.Warn("couldn't attach a framebuffer to the video texture");
                    return;
                }
            }
            var prev = Gl.BoundFramebuffer();
            _render.RenderGl(_fbo, size.X, size.Y);
            Gl.Bind(prev);
            _frameShown = true;
            _render.ReportSwap();
        }));
    }

    public override void _ExitTree()
    {
        SaveProgress(PlaybackState.Stopped);
        FlushHistory();
        Host.Library.History.Flush();
        // The render context must go before the player, on the render thread.
        var rc = _render;
        _render = null;
        if (rc != null)
        {
            if (rc.Software)
            {
                rc.Dispose();
            }
            else
            {
                RenderingServer.CallOnRenderThread(Callable.From(rc.Dispose));
                RenderingServer.ForceSync();
            }
        }
        _mpv?.Dispose();
        _mpv = null;
        _texture = null;
    }
}
