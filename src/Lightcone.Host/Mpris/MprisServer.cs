using System.Text;
using Tmds.DBus.Protocol;

namespace Lightcone.Host.Mpris;

/// <summary>The player's state as MPRIS shows it (everything but Position, which is read when asked).</summary>
/// <param name="Status">"Playing", "Paused" or "Stopped".</param>
/// <param name="Volume">1.0 = 100 %.</param>
public sealed record MprisState(
    string Status,
    MprisTrack? Track,
    double Volume,
    double Rate,
    bool CanGoNext,
    bool CanGoPrevious,
    bool CanPlay,
    bool CanPause,
    bool CanSeek,
    bool Shuffle)
{
    public static readonly MprisState Idle = new("Stopped", null, 1, 1, false, false, false, false, false, false);
}

/// <summary>A request from the desktop (media keys, the Plasma applet, KDE Connect, playerctl), for the app's main thread.</summary>
/// <param name="Name">One of the constants below.</param>
public sealed record MprisCommand(string Name, long Us = 0, double Value = 0, string? Text = null)
{
    public const string Play = "Play", Pause = "Pause", PlayPause = "PlayPause", Stop = "Stop", Next = "Next", Previous = "Previous",
        Seek = "Seek", SetPosition = "SetPosition", OpenUri = "OpenUri", Raise = "Raise", Quit = "Quit",
        SetVolume = "SetVolume", SetRate = "SetRate", SetShuffle = "SetShuffle";
}

/// <summary>
/// Lightcone as an MPRIS player on the D-Bus session bus (org.mpris.MediaPlayer2.lightcone, object
/// /org/mpris/MediaPlayer2), so the Plasma media applet, the lock screen, media keys, KDE Connect
/// and playerctl see and control it. Linux only, no service: the name exists while the app runs.
/// The app publishes its state with <see cref="Publish"/> (PropertiesChanged goes out for what
/// changed) and <see cref="EmitSeeked"/> after a jump; Position is never signalled, only read
/// (MPRIS rule). Requests arrive on a D-Bus thread and are handed to the app as <see cref="MprisCommand"/>.
/// </summary>
public sealed class MprisServer : IDisposable
{
    public const string BusName = "org.mpris.MediaPlayer2.lightcone";
    public const string ObjectPath = "/org/mpris/MediaPlayer2";
    public const string RootInterface = "org.mpris.MediaPlayer2";
    public const string PlayerInterface = "org.mpris.MediaPlayer2.Player";
    private const string PropertiesInterface = "org.freedesktop.DBus.Properties";
    public const double MinimumRate = 0.25, MaximumRate = 4;

    private readonly DBusConnection _connection;
    private readonly Action<MprisCommand> _onCommand;
    private readonly Func<long> _position;
    private readonly object _gate = new();
    private volatile MprisState _state;
    private Dictionary<string, object?> _published;

    /// <summary>The settings the root interface reports.</summary>
    public sealed record Identity(string DesktopEntry, IReadOnlyList<string> UriSchemes, IReadOnlyList<string> MimeTypes);

    private readonly Identity _identity;

    /// <summary>The bus name this copy holds (the plain one, or .instance&lt;pid&gt; when that was taken).</summary>
    public string Name { get; private set; } = BusName;

    private MprisServer(DBusConnection connection, Identity identity, MprisState initial, Action<MprisCommand> onCommand, Func<long> position)
    {
        _connection = connection;
        _identity = identity;
        _state = initial;
        _onCommand = onCommand;
        _position = position;
        _published = PlayerProperties(initial, withPosition: false);
    }

    /// <summary>
    /// The session bus address: $DBUS_SESSION_BUS_ADDRESS, else $XDG_RUNTIME_DIR/bus when that socket
    /// exists (systemd sessions, gamescope included). Null when there is no session bus.
    /// </summary>
    public static string? SessionAddress(Func<string, string?>? env = null, Func<string, bool>? exists = null)
    {
        env ??= Environment.GetEnvironmentVariable;
        exists ??= File.Exists;
        if (env("DBUS_SESSION_BUS_ADDRESS") is { Length: > 0 } a)
        {
            return a;
        }
        return env("XDG_RUNTIME_DIR") is { Length: > 0 } run && run.TrimEnd('/') + "/bus" is var bus && exists(bus) ? "unix:path=" + bus : null;
    }

    /// <summary>
    /// Connects to <paramref name="address"/>, registers the player and takes the bus name. Throws
    /// when the bus can't be reached (the caller logs it once and carries on without MPRIS).
    /// </summary>
    public static async Task<MprisServer> StartAsync(string address, Identity identity, MprisState initial, Action<MprisCommand> onCommand, Func<long> position)
    {
        var connection = new DBusConnection(address);
        try
        {
            await connection.ConnectAsync();
            var server = new MprisServer(connection, identity, initial, onCommand, position);
            connection.AddMethodHandler(new Handler(server));
            if (!await connection.TryRequestNameAsync(BusName, RequestNameOptions.None))
            {
                // Lightcone runs once per user, but a copy that is restarting may still hold the name.
                server.Name = $"{BusName}.instance{Environment.ProcessId}";
                await connection.RequestNameAsync(server.Name, RequestNameOptions.None);
            }
            return server;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>The state last published.</summary>
    public MprisState State => _state;

    /// <summary>Publishes the player's state; PropertiesChanged goes out with whatever differs from last time.</summary>
    public void Publish(MprisState state)
    {
        Dictionary<string, object?> changed;
        lock (_gate)
        {
            _state = state;
            var now = PlayerProperties(state, withPosition: false);
            changed = now.Where(kv => !Same(kv.Value, _published.GetValueOrDefault(kv.Key))).ToDictionary(kv => kv.Key, kv => kv.Value);
            _published = now;
        }
        if (changed.Count == 0)
        {
            return;
        }
        var w = _connection.GetMessageWriter();
        try
        {
            w.WriteSignalHeader(null, ObjectPath, PropertiesInterface, "PropertiesChanged", "sa{sv}as");
            w.WriteString(PlayerInterface);
            WriteDict(ref w, changed);
            w.WriteArray(Array.Empty<string>());
            _connection.TrySendMessage(w.CreateMessage());
        }
        finally
        {
            w.Dispose();
        }
    }

    /// <summary>Tells listeners the position jumped (a seek, a chapter, a resume) to <paramref name="positionUs"/>.</summary>
    public void EmitSeeked(long positionUs)
    {
        using var w = _connection.GetMessageWriter();
        w.WriteSignalHeader(null, ObjectPath, PlayerInterface, "Seeked", "x");
        w.WriteInt64(positionUs);
        _connection.TrySendMessage(w.CreateMessage());
    }

    private static bool Same(object? a, object? b) =>
        a is string[] x && b is string[] y ? x.SequenceEqual(y) : Equals(a, b);

    private Dictionary<string, object?> RootProperties() => new()
    {
        ["CanQuit"] = true,
        ["CanRaise"] = true,
        ["HasTrackList"] = false,
        ["Identity"] = "Lightcone",
        ["DesktopEntry"] = _identity.DesktopEntry,
        ["SupportedUriSchemes"] = _identity.UriSchemes.ToArray(),
        ["SupportedMimeTypes"] = _identity.MimeTypes.ToArray(),
    };

    private Dictionary<string, object?> PlayerProperties(MprisState s, bool withPosition)
    {
        var d = new Dictionary<string, object?>
        {
            ["PlaybackStatus"] = s.Status,
            ["Rate"] = s.Rate,
            ["Shuffle"] = s.Shuffle,
            ["Metadata"] = s.Track,
            ["Volume"] = s.Volume,
            ["MinimumRate"] = MinimumRate,
            ["MaximumRate"] = MaximumRate,
            ["CanGoNext"] = s.CanGoNext,
            ["CanGoPrevious"] = s.CanGoPrevious,
            ["CanPlay"] = s.CanPlay,
            ["CanPause"] = s.CanPause,
            ["CanSeek"] = s.CanSeek,
            ["CanControl"] = true,
        };
        if (withPosition)
        {
            d["Position"] = s.Track == null ? 0L : _position();
        }
        return d;
    }

    /// <summary>The Metadata dictionary (a{sv}) for a track; empty when nothing plays.</summary>
    public static Dict<string, VariantValue> MetadataOf(MprisTrack? t)
    {
        var d = new Dict<string, VariantValue>();
        if (t == null)
        {
            return d;
        }
        d["mpris:trackid"] = VariantValue.ObjectPath(new ObjectPath(t.TrackId));
        if (t.LengthUs is { } len)
        {
            d["mpris:length"] = VariantValue.Int64(len);
        }
        d["xesam:title"] = VariantValue.String(t.Title);
        if (t.Artist != null)
        {
            d["xesam:artist"] = VariantValue.Array(new[] { t.Artist });
        }
        if (t.Album != null)
        {
            d["xesam:album"] = VariantValue.String(t.Album);
        }
        d["xesam:url"] = VariantValue.String(t.Url);
        if (t.ArtUrl != null)
        {
            d["mpris:artUrl"] = VariantValue.String(t.ArtUrl);
        }
        return d;
    }

    private static VariantValue ToVariant(object? v) => v switch
    {
        string s => VariantValue.String(s),
        bool b => VariantValue.Bool(b),
        double x => VariantValue.Double(x),
        long l => VariantValue.Int64(l),
        string[] a => VariantValue.Array(a),
        MprisTrack or null => MetadataOf(v as MprisTrack).AsVariantValue(),
        _ => throw new ArgumentException($"no D-Bus type for {v.GetType().Name}"),
    };

    private static void WriteDict(ref MessageWriter w, Dictionary<string, object?> values)
    {
        var start = w.WriteDictionaryStart();
        foreach (var (k, v) in values)
        {
            w.WriteDictionaryEntryStart();
            w.WriteString(k);
            w.WriteVariant(ToVariant(v));
        }
        w.WriteDictionaryEnd(start);
    }

    private Dictionary<string, object?>? PropertiesOf(string iface) => iface switch
    {
        RootInterface => RootProperties(),
        PlayerInterface => PlayerProperties(_state, withPosition: true),
        _ => null,
    };

    private const string ErrorInvalidArgs = "org.freedesktop.DBus.Error.InvalidArgs";

    private void Handle(MethodContext ctx)
    {
        var req = ctx.Request;
        if (ctx.IsDBusIntrospectRequest)
        {
            ctx.ReplyIntrospectXml([IntrospectRoot, IntrospectPlayer], (IList<string>)Array.Empty<string>());
            return;
        }
        var iface = req.InterfaceAsString;
        var member = req.MemberAsString;
        if (iface == PropertiesInterface)
        {
            HandleProperties(ctx, member ?? "");
            return;
        }
        MprisCommand? cmd = (iface, member) switch
        {
            (RootInterface or null, "Raise") => new(MprisCommand.Raise),
            (RootInterface or null, "Quit") => new(MprisCommand.Quit),
            (PlayerInterface or null, "Play") => new(MprisCommand.Play),
            (PlayerInterface or null, "Pause") => new(MprisCommand.Pause),
            (PlayerInterface or null, "PlayPause") => new(MprisCommand.PlayPause),
            (PlayerInterface or null, "Stop") => new(MprisCommand.Stop),
            (PlayerInterface or null, "Next") => new(MprisCommand.Next),
            (PlayerInterface or null, "Previous") => new(MprisCommand.Previous),
            (PlayerInterface or null, "Seek") when req.SignatureAsString == "x" => new(MprisCommand.Seek, Us: req.GetBodyReader().ReadInt64()),
            (PlayerInterface or null, "SetPosition") when req.SignatureAsString == "ox" => ReadSetPosition(req),
            (PlayerInterface or null, "OpenUri") when req.SignatureAsString == "s" => new(MprisCommand.OpenUri, Text: req.GetBodyReader().ReadString()),
            _ => null,
        };
        if (cmd == null)
        {
            if (member is "Seek" or "SetPosition" or "OpenUri")
            {
                ctx.ReplyError(ErrorInvalidArgs, $"{member}: wrong arguments ({req.SignatureAsString})");
            }
            else
            {
                ctx.ReplyUnknownMethodError();
            }
            return;
        }
        _onCommand(cmd);
        ReplyEmpty(ctx);
    }

    private static MprisCommand ReadSetPosition(Message req)
    {
        var r = req.GetBodyReader();
        var track = r.ReadObjectPathAsString();
        return new MprisCommand(MprisCommand.SetPosition, Us: r.ReadInt64(), Text: track);
    }

    private static void ReplyEmpty(MethodContext ctx)
    {
        if (ctx.NoReplyExpected)
        {
            return;
        }
        using var w = ctx.CreateReplyWriter("");
        ctx.Reply(w.CreateMessage());
    }

    private void HandleProperties(MethodContext ctx, string member)
    {
        var req = ctx.Request;
        var r = req.GetBodyReader();
        switch (member)
        {
            case "Get" when req.SignatureAsString == "ss":
            {
                var iface = r.ReadString();
                var name = r.ReadString();
                if (PropertiesOf(iface) is not { } props || !props.TryGetValue(name, out var value))
                {
                    ctx.ReplyError(ErrorInvalidArgs, $"no property {iface}.{name}");
                    return;
                }
                using var w = ctx.CreateReplyWriter("v");
                w.WriteVariant(ToVariant(value));
                ctx.Reply(w.CreateMessage());
                return;
            }
            case "GetAll" when req.SignatureAsString == "s":
            {
                var props = PropertiesOf(r.ReadString()) ?? [];
                var w = ctx.CreateReplyWriter("a{sv}");
                try
                {
                    WriteDict(ref w, props);
                    ctx.Reply(w.CreateMessage());
                }
                finally
                {
                    w.Dispose();
                }
                return;
            }
            case "Set" when req.SignatureAsString == "ssv":
            {
                var iface = r.ReadString();
                var name = r.ReadString();
                var value = r.ReadVariantValue();
                MprisCommand? cmd = (iface, name, value.Type) switch
                {
                    (PlayerInterface, "Volume", VariantValueType.Double) => new(MprisCommand.SetVolume, Value: Math.Max(0, value.GetDouble())),
                    (PlayerInterface, "Rate", VariantValueType.Double) when value.GetDouble() is var rate && rate >= MinimumRate && rate <= MaximumRate
                        => new(MprisCommand.SetRate, Value: rate),
                    (PlayerInterface, "Rate", VariantValueType.Double) => null,  // out of range: ignored, as MPRIS says
                    (PlayerInterface, "Shuffle", VariantValueType.Bool) => new(MprisCommand.SetShuffle, Value: value.GetBool() ? 1 : 0),
                    _ => throw new InvalidOperationException(),
                };
                if (cmd != null)
                {
                    _onCommand(cmd);
                }
                ReplyEmpty(ctx);
                return;
            }
            default:
                ctx.ReplyUnknownMethodError();
                return;
        }
    }

    private sealed class Handler(MprisServer server) : IPathMethodHandler
    {
        public string Path => ObjectPath;

        public bool HandlesChildPaths => false;

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            try
            {
                server.Handle(context);
            }
            catch (InvalidOperationException) when (!context.ReplySent)
            {
                context.ReplyError("org.freedesktop.DBus.Error.PropertyReadOnly", "that property can't be set");
            }
            catch (Exception e) when (e is DBusReadException or ArgumentException or IndexOutOfRangeException && !context.ReplySent)
            {
                context.ReplyError(ErrorInvalidArgs, e.Message);
            }
            return ValueTask.CompletedTask;
        }
    }

    private static readonly ReadOnlyMemory<byte> IntrospectRoot = Encoding.UTF8.GetBytes("""
        <interface name="org.mpris.MediaPlayer2">
          <method name="Raise"/>
          <method name="Quit"/>
          <property name="CanQuit" type="b" access="read"/>
          <property name="CanRaise" type="b" access="read"/>
          <property name="HasTrackList" type="b" access="read"/>
          <property name="Identity" type="s" access="read"/>
          <property name="DesktopEntry" type="s" access="read"/>
          <property name="SupportedUriSchemes" type="as" access="read"/>
          <property name="SupportedMimeTypes" type="as" access="read"/>
        </interface>
        """);

    private static readonly ReadOnlyMemory<byte> IntrospectPlayer = Encoding.UTF8.GetBytes("""
        <interface name="org.mpris.MediaPlayer2.Player">
          <method name="Next"/>
          <method name="Previous"/>
          <method name="Pause"/>
          <method name="PlayPause"/>
          <method name="Stop"/>
          <method name="Play"/>
          <method name="Seek"><arg direction="in" name="Offset" type="x"/></method>
          <method name="SetPosition"><arg direction="in" name="TrackId" type="o"/><arg direction="in" name="Position" type="x"/></method>
          <method name="OpenUri"><arg direction="in" name="Uri" type="s"/></method>
          <signal name="Seeked"><arg name="Position" type="x"/></signal>
          <property name="PlaybackStatus" type="s" access="read"/>
          <property name="Rate" type="d" access="readwrite"/>
          <property name="Shuffle" type="b" access="readwrite"/>
          <property name="Metadata" type="a{sv}" access="read"/>
          <property name="Volume" type="d" access="readwrite"/>
          <property name="Position" type="x" access="read"/>
          <property name="MinimumRate" type="d" access="read"/>
          <property name="MaximumRate" type="d" access="read"/>
          <property name="CanGoNext" type="b" access="read"/>
          <property name="CanGoPrevious" type="b" access="read"/>
          <property name="CanPlay" type="b" access="read"/>
          <property name="CanPause" type="b" access="read"/>
          <property name="CanSeek" type="b" access="read"/>
          <property name="CanControl" type="b" access="read"/>
        </interface>
        """);

    public void Dispose() => _connection.Dispose();
}
