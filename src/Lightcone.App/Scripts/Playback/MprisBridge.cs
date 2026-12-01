using System.Collections.Concurrent;
using Godot;
using Lightcone.App.Screens;
using Lightcone.App.Ui;
using Lightcone.Core;
using Lightcone.Host;
using Lightcone.Host.Desktop;
using Lightcone.Host.Mpris;
using Tmds.DBus.Protocol;

namespace Lightcone.App.Playback;

/// <summary>
/// Connects the player to the Linux desktop through MPRIS (<see cref="MprisServer"/>): the Plasma
/// media applet and lock screen, media keys, KDE Connect, playerctl. Publishes what plays (title,
/// show or artist, length, poster from the art cache) whenever it changes, says when the position
/// jumps, and runs the desktop's requests on the main thread like a press on the pad would. Works
/// the same in Desktop and Controller mode and in a gamescope session. Linux only; without a session
/// bus it logs one line and does nothing. LIGHTCONE_NO_MPRIS=1 turns it off.
/// </summary>
public partial class MprisBridge : Node
{
    public const string DesktopId = "dev.theroben.lightcone";

    /// <summary>The media types the desktop file lists (OpenUri accepts these files).</summary>
    private static readonly string[] MimeTypes =
    [
        "video/mp4", "video/x-m4v", "video/x-matroska", "video/webm", "video/quicktime", "video/x-msvideo", "video/vnd.avi", "video/mpeg",
        "video/mp2t", "video/ogg", "video/x-ogm+ogg", "video/x-flv", "video/3gpp", "video/x-ms-wmv", "audio/mpeg", "audio/flac", "audio/x-flac",
        "audio/ogg", "audio/x-vorbis+ogg", "audio/opus", "audio/x-opus+ogg", "audio/x-wav", "audio/wav", "audio/mp4", "audio/aac", "audio/x-m4a",
        "audio/x-matroska", "audio/x-aiff", "audio/x-ms-wma",
    ];

    private volatile MprisServer? _server;
    private readonly ConcurrentQueue<MprisCommand> _commands = new();
    private long _positionUs;
    private double _clock;
    private volatile bool _dirty = true;

    // The current track's metadata is rebuilt only when what it is made of changes.
    private (string Id, long? Length, string? Art)? _trackKey;
    private MprisTrack? _track;
    private string? _artRequested;

    // Jump detection: the last position seen for the current item.
    private string? _posItem;
    private double? _lastPos;

    private static PlayerService Svc => PlayerService.Instance;

    private static AppHost Host => Main.Instance.Host!;

    public static bool Wanted => OperatingSystem.IsLinux() && System.Environment.GetEnvironmentVariable("LIGHTCONE_NO_MPRIS") != "1";

    public override void _Ready()
    {
        if (MprisServer.SessionAddress() is not { } address)
        {
            AppLog.Info("mpris: no D-Bus session bus, so no media keys or desktop media controls");
            return;
        }
        Svc.Changed += MarkDirty;
        _ = Connect(address);
    }

    public override void _ExitTree()
    {
        Svc.Changed -= MarkDirty;
        _server?.Dispose();
        _server = null;
    }

    private void MarkDirty() => _dirty = true;

    private async Task Connect(string address)
    {
        try
        {
            var identity = new MprisServer.Identity(DesktopId, ["file", "http", "https", ItemUri.Scheme], MimeTypes);
            var server = await MprisServer.StartAsync(address, identity, MprisState.Idle, c =>
            {
                _commands.Enqueue(c);
                _dirty = true;
            }, () => Interlocked.Read(ref _positionUs));
            _server = server;
            _dirty = true;
            AppLog.Info($"mpris: {server.Name} on the session bus");
        }
        catch (Exception e)
        {
            // Any failure here only means no desktop media controls; the app carries on.
            AppLog.Warn($"mpris: couldn't connect to the session bus ({e.GetType().Name}: {e.Message}); media keys and desktop controls are off");
        }
    }

    public override void _Process(double delta)
    {
        if (_server is not { } server)
        {
            return;
        }
        while (_commands.TryDequeue(out var c))
        {
            try
            {
                Run(c);
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException)
            {
                AppLog.Warn($"mpris: {c.Name} failed: {e.Message}");
            }
        }
        var cur = Svc.Current;
        Interlocked.Exchange(ref _positionUs, cur == null ? 0 : (long)(Math.Max(0, Svc.Position) * 1_000_000));
        _clock += delta;
        try
        {
            if (_dirty || _clock >= 0.1)
            {
                _clock = 0;
                _dirty = false;
                server.Publish(State());
            }
            DetectJump(server, delta);
        }
        catch (Exception e) when (e is DBusExceptionBase or ObjectDisposedException or InvalidOperationException)
        {
            // The bus went away (the session is ending): stop quietly, once.
            AppLog.Warn($"mpris: lost the session bus ({e.Message}); desktop media controls are off until Lightcone restarts");
            _server = null;
            server.Dispose();
        }
    }

    /// <summary>
    /// Says Seeked when the position jumps (a seek from anywhere, a chapter, a skipped intro) and
    /// once when a new item starts, so a progress bar picks up a resume point without polling.
    /// Ordinary playback moves by about the frame time times the speed; a buffering stall doesn't move.
    /// </summary>
    private void DetectJump(MprisServer server, double delta)
    {
        var cur = Svc.Current;
        if (cur?.Id != _posItem)
        {
            _posItem = cur?.Id;
            _lastPos = null;
        }
        if (cur == null)
        {
            return;
        }
        var pos = Svc.Position;
        if (_lastPos is not { } last)
        {
            server.EmitSeeked((long)(Math.Max(0, pos) * 1_000_000));
        }
        else
        {
            var moved = pos - last;
            var expected = Svc.Paused ? 0 : delta * Svc.Speed;
            if (moved < -0.5 || moved > expected + 1.5)
            {
                server.EmitSeeked((long)(Math.Max(0, pos) * 1_000_000));
            }
        }
        _lastPos = pos;
    }

    private MprisState State()
    {
        if (Svc.Current is not { } cur)
        {
            _trackKey = null;
            _track = null;
            return MprisState.Idle with { Volume = Svc.Volume / 100 };
        }
        var length = (Svc.Duration is > 0 ? Svc.Duration : cur.Duration) is { } d and > 0 ? (long)(d * 1_000_000) : (long?)null;
        var art = ArtCache.PathOf(cur, Host.Paths.ArtCacheDir, Host.Library.Find);
        if (art == null && ArtCache.UrlToFetch(cur, Host.Library.Find) is { } url && _artRequested != url)
        {
            // Not downloaded yet (a poster never shown in the app): fetch it, then publish again.
            _artRequested = url;
            _ = RemoteImage.EnsureCachedAsync(url).ContinueWith(_ => _dirty = true, TaskScheduler.Default);
        }
        var key = (cur.Id, length, art);
        if (_trackKey != key)
        {
            _trackKey = key;
            _track = MprisMetadata.For(cur, length / 1_000_000.0, art, Host.Library.Find);
        }
        return new MprisState(
            Svc.Paused ? "Paused" : "Playing",
            _track,
            Svc.Volume / 100,
            Svc.Speed,
            CanGoNext: Svc.UpNextFor(cur) != null,
            CanGoPrevious: Svc.PreviousFor(cur) != null,
            CanPlay: true,
            CanPause: true,
            CanSeek: length != null,
            Shuffle: Svc.ShuffleShow != null);
    }

    /// <summary>Runs one desktop request (main thread).</summary>
    private void Run(MprisCommand c)
    {
        var cur = Svc.Current;
        AppLog.Info($"mpris: {c.Name}{(c.Name is MprisCommand.Seek or MprisCommand.SetPosition ? $" {c.Us / 1_000_000.0:0.#}s" : "")}");
        if (cur != null && c.Name is not (MprisCommand.Raise or MprisCommand.Quit or MprisCommand.OpenUri))
        {
            Svc.NoteInput();  // someone is there: no "Still watching?"
        }
        switch (c.Name)
        {
            case MprisCommand.Play when cur != null && Svc.Paused:
            case MprisCommand.Pause when cur != null && !Svc.Paused:
            case MprisCommand.PlayPause when cur != null:
                Svc.TogglePause();
                break;
            case MprisCommand.Stop when cur != null:
                Svc.Stop();
                if (Main.Instance.TopOrNull is PlayerScreen)
                {
                    Main.Instance.Pop();
                }
                break;
            case MprisCommand.Next when cur != null:
                Svc.PlayNext(auto: false);
                break;
            case MprisCommand.Previous when cur != null:
                Svc.PlayPrevious();
                break;
            case MprisCommand.Seek when cur != null && _track != null:
                Svc.SeekBy(c.Us / 1_000_000.0);
                break;
            case MprisCommand.SetPosition when cur != null && _track != null:
                // Only for the item playing now, and only inside it (MPRIS says ignore anything else).
                if (c.Text == _track.TrackId && c.Us >= 0 && (_track.LengthUs is not { } len || c.Us <= len))
                {
                    Svc.SeekTo(c.Us / 1_000_000.0);
                }
                break;
            case MprisCommand.OpenUri when c.Text is { } uri:
                if (OpenArgs.Normalize(uri, Host.Paths.Home, File.Exists) is { } item)
                {
                    OpenFiles.Instance.Handle(new InstanceMessage([item]));
                }
                else
                {
                    AppLog.Warn($"mpris: can't open {AppLog.Scrub(uri)}");
                }
                break;
            case MprisCommand.Raise:
                Main.Instance.Raise();
                break;
            case MprisCommand.Quit:
                Svc.Stop();
                GetTree().Quit();
                break;
            case MprisCommand.SetVolume:
                Svc.SetVolume(c.Value * 100);
                break;
            case MprisCommand.SetRate when cur != null:
                Svc.SetSpeed(c.Value);
                break;
            case MprisCommand.SetShuffle when cur != null:
                Svc.SetShuffle(c.Value > 0);
                break;
        }
        _dirty = true;
    }
}
