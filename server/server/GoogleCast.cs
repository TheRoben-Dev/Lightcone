using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lightcone.Core;
using Lightcone.Host;
using Lightcone.Host.Library;
using Lightcone.Host.Lights;

namespace Lightcone.Web;

/// <summary>A Chromecast, Google TV, or a TV or display with Google Cast built in.</summary>
public sealed record CastDevice(string Id, string Name, string Model, string Address, int Port)
{
    /// <summary>Added by address, for networks where devices can't be found by themselves.</summary>
    public bool Manual { get; init; }
}

/// <summary>What to play: the item and how, as the page asked.</summary>
public sealed record CastRequest(string Id, string Target, double Position = 0, int? Audio = null, int? Subtitle = null, bool? SubtitlesOff = null,
    double SubDelay = 0, double? AudioDelay = null, string? Quality = null, string? Shuffle = null, string? List = null);

public sealed record CastCommandBody(string Target, string Command, double? Value = null);

/// <summary>
/// Google Cast, driven by the server: it finds the devices, starts Google's own player on them (the Default
/// Media Receiver) and hands it a stream from here. The page is only a remote, so casting works from any
/// browser (Google's web casting needs Chrome and https, and doesn't exist on iPhone) and keeps going when
/// the phone locks or leaves.
/// </summary>
public sealed class GoogleCast : IDisposable
{
    private const string Service = "_googlecast._tcp.local";

    /// <summary>Whether a show that seems finished is, or only waits for its next episode (Discover).</summary>
    public Func<MediaLibrary, Cinema.ReportResult, Task<Cinema.ReportResult>>? Settle { get; init; }

    /// <summary>Told what plays where, for Watching now: account, device, title, position, duration, state.</summary>
    public Action<string, string, MediaItem, double, double, string>? Heard { get; init; }

    private readonly WebOptions _opts;
    private readonly HostHelper _helper;
    private readonly HttpClient _http;
    private readonly string _file;
    private readonly ConcurrentDictionary<string, CastDevice> _devices = new();
    private readonly ConcurrentDictionary<string, CastPlay> _plays = new();
    private readonly SemaphoreSlim _scan = new(1, 1);
    private DateTime _scanned = DateTime.MinValue;
    private List<(IPAddress Address, int Prefix)> _own = [];
    private int _ownPort;
    private string? _seen;

    public GoogleCast(WebOptions opts, HostHelper helper, HttpClient http)
    {
        _opts = opts;
        _helper = helper;
        _http = http;
        _file = Path.Combine(opts.DataDir, "cast-devices.json");
        try
        {
            if (File.Exists(_file))
            {
                foreach (var d in JsonSerializer.Deserialize<List<CastDevice>>(File.ReadAllText(_file)) ?? [])
                {
                    _devices[d.Id] = d;
                }
            }
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            AppLog.Warn($"cast: {_file} couldn't be read: {e.Message}");
        }
    }

    // ---------------- devices ----------------

    public async Task<IReadOnlyList<CastDevice>> DevicesAsync(CancellationToken ct)
    {
        await _scan.WaitAsync(ct);
        try
        {
            if (DateTime.UtcNow - _scanned > TimeSpan.FromSeconds(20))
            {
                var found = await ScanAsync(ct);
                // One missed answer doesn't take a device that is playing off the list.
                foreach (var old in _devices.Values.Where(d => !d.Manual && !_plays.ContainsKey(d.Id) && found.All(f => f.Id != d.Id)))
                {
                    _devices.TryRemove(old.Id, out _);
                }
                foreach (var d in found)
                {
                    // Also found by itself: the entry made by hand has done its job.
                    foreach (var m in _devices.Values.Where(x => x.Manual && x.Address == d.Address && x.Port == d.Port))
                    {
                        _devices.TryRemove(m.Id, out _);
                    }
                    _devices[d.Id] = d;
                }
                _scanned = DateTime.UtcNow;
            }
        }
        finally
        {
            _scan.Release();
        }
        return _devices.Values.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private async Task<List<CastDevice>> ScanAsync(CancellationToken ct)
    {
        if (_helper.Available)
        {
            try
            {
                var r = await _helper.CallAsync("cast.discover", timeout: TimeSpan.FromSeconds(10), ct: ct);
                _own = (r["addresses"] as JsonArray ?? []).OfType<JsonObject>()
                    .Where(a => IPAddress.TryParse((string?)a["address"], out _))
                    .Select(a => (IPAddress.Parse((string)a["address"]!), (int?)a["prefix"] ?? 24)).ToList();
                _ownPort = (int?)r["port"] ?? 0;
                return Read((r["packets"] as JsonArray ?? []).OfType<JsonObject>()
                    .SelectMany(p => Mdns.Parse(Convert.FromBase64String((string?)p["data"] ?? ""), Service, IPAddress.Parse((string?)p["from"] ?? "0.0.0.0"))));
            }
            catch (Exception e) when (e is HostHelperException or FormatException or InvalidOperationException)
            {
                // A helper from before 0.1.0-test.16 doesn't know the question.
                AppLog.Info($"cast: the host helper couldn't look for devices: {e.Message}");
            }
        }
        return Read(await Mdns.BrowseAsync(Service, TimeSpan.FromSeconds(3), ct));
    }

    /// <summary>The screens among the answers: TXT has the name (fn), model (md), id and abilities (ca, bit 0 = video).</summary>
    internal static List<CastDevice> Read(IEnumerable<MdnsService> answers) => answers
        .Where(s => s.Port > 0 && (!s.Text.TryGetValue("ca", out var ca) || !int.TryParse(ca, out var bits) || (bits & 1) == 1))
        .Select(s => new CastDevice(s.Text.GetValueOrDefault("id") is { Length: > 0 } id ? id : s.Instance,
            s.Text.GetValueOrDefault("fn") is { Length: > 0 } fn ? fn : s.Instance, s.Text.GetValueOrDefault("md") ?? "Google Cast", s.Address, s.Port))
        .GroupBy(d => d.Id).Select(g => g.OrderByDescending(d => d.Model.Length).First()).ToList();

    /// <summary>Adds a device by its address; the error when nothing there speaks Google Cast.</summary>
    public async Task<(CastDevice? Device, string? Error)> AddAsync(string address, CancellationToken ct)
    {
        var parts = address.Trim().Split(':');
        if (!IPAddress.TryParse(parts[0], out var ip) || !IsHome(ip) || parts.Length > 2 || (parts.Length == 2 && !int.TryParse(parts[1], out _)))
        {
            return (null, "Enter the device's address at home, such as 192.168.1.50.");
        }
        var port = parts.Length == 2 ? int.Parse(parts[1]) : 8009;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            using var c = await CastChannel.OpenAsync(ip.ToString(), port, cts.Token);
            c.Start();
            await c.AskAsync(CastChannel.Receiver, "receiver-0", new JsonObject { ["type"] = "GET_STATUS" }, TimeSpan.FromSeconds(4), cts.Token);
        }
        catch (Exception e) when (Network(e))
        {
            return (null, $"Nothing at {ip} answers as a Google Cast device.");
        }
        string name = ip.ToString(), model = "Google Cast", id = "manual-" + ip;
        try
        {
            var info = JsonNode.Parse(await _http.GetStringAsync($"http://{ip}:8008/setup/eureka_info?params=name,device_info", cts.Token));
            name = (string?)info?["name"] ?? name;
            model = (string?)info?["device_info"]?["model_name"] ?? model;
        }
        catch (Exception e) when (Network(e) || e is HttpRequestException or JsonException or InvalidOperationException)
        {
            // The name is a nicety.
        }
        var d = new CastDevice(id, name, model, ip.ToString(), port) { Manual = true };
        _devices[id] = d;
        Save();
        return (d, null);
    }

    public bool Forget(string id)
    {
        if (!_devices.TryGetValue(id, out var d) || !d.Manual || !_devices.TryRemove(id, out _))
        {
            return false;
        }
        Save();
        return true;
    }

    private void Save()
    {
        try
        {
            File.WriteAllText(_file, JsonSerializer.Serialize(_devices.Values.Where(d => d.Manual).ToList()));
        }
        catch (IOException e)
        {
            AppLog.Warn($"cast: couldn't save the devices: {e.Message}");
        }
    }

    internal static bool Network(Exception e) =>
        e is IOException or System.Net.Sockets.SocketException or TimeoutException or OperationCanceledException or System.Security.Authentication.AuthenticationException or ObjectDisposedException or InvalidOperationException;

    // ---------------- this server's address at home ----------------

    /// <summary>Remembers the home address people open the site with: the fallback for telling a TV where to fetch.</summary>
    public void Saw(HttpRequest r)
    {
        if (r.Scheme == "http" && IPAddress.TryParse(r.Host.Host, out var ip) && IsHome(ip) && !IPAddress.IsLoopback(ip))
        {
            _seen = $"http://{r.Host.Value}";
        }
    }

    internal static bool IsHome(IPAddress ip)
    {
        var b = ip.MapToIPv4().GetAddressBytes();
        return ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
            && (b[0] == 10 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254 || b[0] == 127);
    }

    internal static bool SameNetwork(IPAddress a, IPAddress b, int prefix)
    {
        uint N(IPAddress x) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(x.MapToIPv4().GetAddressBytes());
        return prefix <= 0 || (N(a) ^ N(b)) >> (32 - Math.Min(prefix, 32)) == 0;
    }

    /// <summary>Where the device can reach this server, or null when that can't be told.</summary>
    internal string? BaseFor(CastDevice d, string? local)
    {
        if (Environment.GetEnvironmentVariable("LIGHTCONE_CAST_URL") is { Length: > 0 } set)
        {
            return set.TrimEnd('/');
        }
        if (_own.Count > 0 && IPAddress.TryParse(d.Address, out var at))
        {
            var mine = _own.Where(o => SameNetwork(o.Address, at, o.Prefix)).Select(o => o.Address).FirstOrDefault();
            if (mine != null || _seen == null)
            {
                return $"http://{mine ?? _own[0].Address}:{_ownPort}";
            }
        }
        return _seen ?? (local != null && !File.Exists("/.dockerenv") ? $"http://{local}:{_opts.Port}" : null);
    }

    // ---------------- playing ----------------

    public IEnumerable<CastPlay> PlaysOf(string accountId) => _plays.Values.Where(p => p.House.Account.Id == accountId);

    public CastPlay? PlayOf(string accountId, string device) => _plays.TryGetValue(device, out var p) && p.House.Account.Id == accountId ? p : null;

    /// <summary>Starts (or replaces) what a device plays. Returns what went wrong, or null.</summary>
    public async Task<string?> PlayAsync(Household h, CastRequest req, CancellationToken ct)
    {
        // After a restart the list is empty until someone looks.
        if (!_devices.TryGetValue(req.Target, out var device) && (await DevicesAsync(ct)).FirstOrDefault(d => d.Id == req.Target) is var again && (device = again) == null)
        {
            return "That screen isn't on the network any more.";
        }
        if (h.Host.Library.Find(req.Id) is not { Playable: true, Kind: MediaKind.Movie or MediaKind.Episode } item)
        {
            return "This title can't be cast.";
        }
        if (_plays.TryGetValue(device.Id, out var running) && running.House == h && !running.Ended)
        {
            var problem = await running.PlayAsync(item, req, ct);
            if (problem != null)
            {
                await running.StopAsync();
            }
            return problem;
        }
        if (running != null)
        {
            await running.StopAsync();
        }
        var play = new CastPlay(this, h, device);
        _plays[device.Id] = play;
        var error = await play.PlayAsync(item, req, ct);
        if (error != null)
        {
            await play.StopAsync();
        }
        return error;
    }

    internal void Gone(CastPlay p) => _plays.TryRemove(new KeyValuePair<string, CastPlay>(p.Device.Id, p));

    /// <summary>What the model decodes. A wrong guess is caught when it plays: the server then converts to H.264.</summary>
    internal static DeviceCaps CapsOf(string model)
    {
        bool Is(string s) => model.Contains(s, StringComparison.OrdinalIgnoreCase);
        // The first three Chromecasts and the Nest Hubs: H.264 up to 1080p, nothing newer.
        var old = model.Equals("Chromecast", StringComparison.OrdinalIgnoreCase) || Is("Nest Hub") || Is("Home Hub");
        var uhd = !old && model != "Google Cast";
        return new DeviceCaps(Hevc: uhd, Av1: Is("Streamer"), Hdr: uhd, Flac: true) { MaxH264Height = old ? 1088 : 0 };
    }

    public void Dispose()
    {
        foreach (var p in _plays.Values)
        {
            p.StopAsync().Wait(TimeSpan.FromSeconds(2));
        }
    }
}

/// <summary>One device playing something from here, with the server as its remote and its scorekeeper.</summary>
public sealed class CastPlay
{
    private const string App = "CC1AD845";  // Google's Default Media Receiver

    private readonly GoogleCast _cast;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HashSet<string> _played = [];
    private CastChannel? _channel;
    private Timer? _timer;
    private string? _transport;
    private string? _appSession;
    private int? _mediaSession;
    private int _loading;
    private CastRequest _req = new("", "");
    private PlayResponse? _stream;
    private DeviceCaps _caps;
    private double _clock;
    private DateTime _clockAt = DateTime.UtcNow;
    private DateTime _reported = DateTime.MinValue;
    private int _unattended;
    private int _reconnecting;
    private bool _stopped;

    public CastPlay(GoogleCast cast, Household h, CastDevice device)
    {
        _cast = cast;
        House = h;
        Device = device;
        _caps = GoogleCast.CapsOf(device.Model);
    }

    public Household House { get; }
    public CastDevice Device { get; }
    public MediaItem? Item { get; private set; }
    /// <summary>loading, playing, paused or ended.</summary>
    public string State { get; private set; } = "loading";
    public string? Error { get; private set; }
    public double Volume { get; private set; } = 1;
    public bool Muted { get; private set; }
    public int? Subtitle { get; private set; }
    public PlayResponse? Stream => _stream;
    public MediaItem? Next { get; private set; }
    /// <summary>Episodes ran on by themselves for a while: waiting for someone to say go on.</summary>
    public bool StillWatching { get; private set; }
    public bool Ended => _stopped;
    /// <summary>The ticket or the question for a rating the ending made, handed to the page once.</summary>
    public Cinema.ReportResult? Ending { get; set; }
    public MediaItem? EndingItem { get; private set; }

    private string DeviceKey => "cast:" + Device.Id;
    public double Duration => _stream?.Duration ?? Item?.Duration ?? 0;

    /// <summary>Seconds into the film: the device says now and then, the clock fills in between.</summary>
    public double Position
    {
        get
        {
            var t = (_stream?.Mode is "direct" or "server" ? 0 : _stream?.Offset ?? 0) + _clock + (State == "playing" ? (DateTime.UtcNow - _clockAt).TotalSeconds : 0);
            return Duration > 0 ? Math.Clamp(t, 0, Duration) : Math.Max(0, t);
        }
    }

    // ---------------- starting ----------------

    public async Task<string?> PlayAsync(MediaItem item, CastRequest req, CancellationToken ct)
    {
        if (!await _gate.WaitAsync(TimeSpan.FromSeconds(30), ct))
        {
            return $"{Device.Name} is busy.";
        }
        try
        {
            if (Item != null && Item.Id != item.Id)
            {
                Report("stopped");
            }
            _unattended = 0;
            StillWatching = false;
            return await StartAsync(item, req, req.Position, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string?> StartAsync(MediaItem item, CastRequest req, double at, CancellationToken ct)
    {
        Error = null;
        State = "loading";
        Item = item;
        _req = req;
        _played.Add(item.Id);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(20));
            await ConnectAsync(cts.Token);
        }
        catch (Exception e) when (GoogleCast.Network(e))
        {
            AppLog.Info($"cast: {Device.Name} at {Device.Address}: {e.Message}");
            return $"{Device.Name} didn't answer.";
        }
        if (_cast.BaseFor(Device, _channel!.LocalAddress) is not { } home)
        {
            return "Lightcone doesn't know its own address at home yet. Open this site once with the server's home address, such as http://192.168.1.10:8650, then try again.";
        }
        _mediaSession = null;
        var stream = await House.Streams.StartAsync(new PlayRequest(item.Id, at, req.Audio, _caps, req.Quality, req.AudioDelay), DeviceKey, ct);
        if (stream == null)
        {
            return "This title couldn't be read.";
        }
        _stream = stream;
        Next = NextOf(item);
        Subtitle = PickSubtitle(stream, req);
        _clock = stream.Mode is "direct" or "server" ? at : Math.Max(0, at - stream.Offset);  // a remux starts at the keyframe before
        _clockAt = DateTime.UtcNow;
        try
        {
            var load = Load(House, item, stream, home, req.SubDelay, Subtitle, _clock);
            load["sessionId"] = _appSession;
            _loading++;
            JsonObject r;
            try
            {
                r = await _channel.AskAsync(CastChannel.Media, _transport!, load, TimeSpan.FromSeconds(30), ct);
            }
            finally
            {
                _loading--;
            }
            if ((string?)r["type"] is not "MEDIA_STATUS")
            {
                AppLog.Warn($"cast: {Device.Name} refused {item.Id}: {(string?)r["type"]}");
                return await SaferAsync(ct);
            }
        }
        catch (Exception e) when (GoogleCast.Network(e))
        {
            return $"{Device.Name} didn't start it.";
        }
        AppLog.Info($"cast: {item.Id} to {Device.Name} ({Device.Model}), {stream.Mode}");
        _timer ??= new Timer(_ => _ = TickAsync(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
        return null;
    }

    /// <summary>The device couldn't play it: once more with plain H.264, then give up.</summary>
    private async Task<string?> SaferAsync(CancellationToken ct)
    {
        if (_stream == null || Item == null || !(_caps.Hevc || _caps.Av1) || House.Streams.ProbeOf(Item.Id)?.VideoCodec is not ("hevc" or "av1"))
        {
            return Error = $"{Device.Name} can't play this title.";
        }
        AppLog.Info($"cast: {Device.Name} doesn't take {House.Streams.ProbeOf(Item.Id)?.VideoCodec}, converting");
        var at = Position;
        _caps = new DeviceCaps { MaxH264Height = 1088 };
        return await StartAsync(Item, _req, at, ct);
    }

    private async Task ConnectAsync(CancellationToken ct)
    {
        if (_channel != null && _transport != null)
        {
            return;
        }
        _channel?.Dispose();
        var c = await CastChannel.OpenAsync(Device.Address, Device.Port, ct);
        c.Received = OnMessage;
        c.Lost = () => _ = ReconnectAsync();
        _channel = c;
        c.Start();
        var status = await c.AskAsync(CastChannel.Receiver, "receiver-0", new JsonObject { ["type"] = "LAUNCH", ["appId"] = App }, TimeSpan.FromSeconds(15), ct);
        // LAUNCH can be answered before the app is up; ask until it is.
        for (var i = 0; AppIn(status) == null; i++)
        {
            if ((string?)status["type"] == "LAUNCH_ERROR" || i == 12)
            {
                throw new IOException($"the player didn't start: {(string?)status["reason"]}");
            }
            await Task.Delay(700, ct);
            status = await c.AskAsync(CastChannel.Receiver, "receiver-0", new JsonObject { ["type"] = "GET_STATUS" }, TimeSpan.FromSeconds(5), ct);
        }
        var app = AppIn(status)!;
        _transport = (string)app["transportId"]!;
        _appSession = (string)app["sessionId"]!;
        await c.SendAsync(CastChannel.Connection, _transport, new JsonObject { ["type"] = "CONNECT" });
    }

    private static JsonObject? AppIn(JsonObject status) =>
        (status["status"]?["applications"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(a => (string?)a["appId"] == App && a["transportId"] != null);

    /// <summary>The LOAD request: the stream's address here, what it is, and its text subtitles as WebVTT.</summary>
    internal static JsonObject Load(Household h, MediaItem item, PlayResponse r, string home, double subDelay, int? subtitle, double at)
    {
        var s = h.Host.Settings;
        var hls = r.Mode != "direct";
        var root = home + r.TvUrl[..(r.TvUrl.IndexOf('/', 4) + 1)];
        var offset = r.Mode is "direct" or "server" ? 0 : r.Offset;
        var tracks = new JsonArray();
        foreach (var t in r.Subtitles.Where(t => !t.Image))
        {
            tracks.Add(new JsonObject
            {
                ["trackId"] = t.Index + 1,  // 0 isn't a valid id
                ["type"] = "TEXT",
                ["subtype"] = "SUBTITLES",
                ["trackContentId"] = FormattableString.Invariant($"{root}sub-{t.Index}.vtt?shift={subDelay - offset:0.###}"),
                ["trackContentType"] = "text/vtt",
                ["name"] = t.Title ?? t.Language?.ToUpperInvariant() ?? "Subtitles",
                ["language"] = t.Language ?? "und",
            });
        }
        var meta = item.Kind == MediaKind.Episode
            ? new JsonObject { ["metadataType"] = 2, ["seriesTitle"] = item.ParentTitle, ["title"] = item.Title, ["season"] = item.Season, ["episode"] = item.Index }
            : new JsonObject { ["metadataType"] = 1, ["title"] = item.Title, ["subtitle"] = item.Year?.ToString() };
        meta["images"] = new JsonArray(new JsonObject { ["url"] = root + "poster" });
        var media = new JsonObject
        {
            ["contentId"] = home + r.TvUrl,
            ["contentUrl"] = home + r.TvUrl,
            ["streamType"] = "BUFFERED",
            ["contentType"] = hls ? "application/x-mpegURL" : "video/mp4",
            ["metadata"] = meta,
            ["tracks"] = tracks,
            ["textTrackStyle"] = new JsonObject
            {
                ["foregroundColor"] = s.SubtitleColor switch { "yellow" => "#FFE14DFF", "cyan" => "#7FE8FFFF", "green" => "#8CF08CFF", _ => "#FFFFFFFF" },
                ["backgroundColor"] = s.SubtitleStyle == "box" ? "#000000B0" : "#00000000",
                ["edgeType"] = s.SubtitleStyle switch { "box" => "NONE", "shadow" => "DROP_SHADOW", _ => "OUTLINE" },
                ["edgeColor"] = "#000000FF",
                ["fontScale"] = Math.Clamp(s.SubtitleScale, 50, 200) / 100.0,
                ["fontStyle"] = s.SubtitleBold ? "BOLD" : "NORMAL",
                ["fontGenericFamily"] = "SANS_SERIF",
            },
        };
        if (r.Mode is "remux" or "transcode")
        {
            media["hlsSegmentFormat"] = "fmp4";
            media["hlsVideoSegmentFormat"] = "fmp4";
        }
        if (r.Duration > offset)
        {
            media["duration"] = r.Duration - offset;
        }
        return new JsonObject
        {
            ["type"] = "LOAD",
            ["media"] = media,
            ["autoplay"] = true,
            ["currentTime"] = at,
            ["activeTrackIds"] = subtitle is { } i ? new JsonArray(i + 1) : new JsonArray(),
        };
    }

    /// <summary>The asked subtitle, else the remembered or preferred language, else a forced track. Picture subtitles can't be cast.</summary>
    private int? PickSubtitle(PlayResponse r, CastRequest req)
    {
        var text = r.Subtitles.Where(t => !t.Image).ToList();
        if (req.SubtitlesOff == true || (req.SubtitlesOff == null && r.Choice?.SubtitlesOff == true))
        {
            return null;
        }
        if (req.Subtitle is { } want && text.Any(t => t.Index == want))
        {
            return want;
        }
        if (r.SubtitlePick is { } picked && text.Any(t => t.Index == picked))
        {
            return picked;
        }
        var lang = r.Choice?.Subtitle ?? House.Host.Settings.SubtitleLanguages.FirstOrDefault();
        var match = lang == null ? null : text.Where(t => Streams.LangMatches(t.Language, lang)).OrderBy(t => t.Forced).FirstOrDefault();
        return (match ?? (lang == null ? text.FirstOrDefault(t => t.Forced) : null))?.Index;
    }

    // ---------------- what the device says ----------------

    private void OnMessage(string from, string ns, JsonObject m)
    {
        try
        {
            switch ((string?)m["type"])
            {
                case "RECEIVER_STATUS":
                    if (m["status"]?["volume"] is JsonObject v)
                    {
                        Volume = (double?)v["level"] ?? Volume;
                        Muted = (bool?)v["muted"] ?? Muted;
                    }
                    // Someone else took the screen, or turned it off.
                    if (_transport != null && AppIn(m) is var app && (string?)app?["sessionId"] != _appSession)
                    {
                        _ = EndAsync();
                    }
                    break;
                case "CLOSE" when from == _transport:
                    _ = EndAsync();
                    break;
                case "MEDIA_STATUS":
                    foreach (var s in (m["status"] as JsonArray ?? []).OfType<JsonObject>())
                    {
                        OnMedia(s);
                    }
                    break;
            }
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException)
        {
            AppLog.Info($"cast: an odd message from {Device.Name}: {e.Message}");
        }
    }

    private void OnMedia(JsonObject s)
    {
        var id = (int?)s["mediaSessionId"];
        var state = (string?)s["playerState"];
        var reason = (string?)s["idleReason"];
        if (state == "IDLE")
        {
            // While a new title loads, the old one reports that it was interrupted.
            if (_loading > 0 || id != _mediaSession || _stopped)
            {
                return;
            }
            _mediaSession = null;
            _ = reason switch
            {
                "FINISHED" => FinishedAsync(),
                "ERROR" => FailedAsync(),
                "CANCELLED" or "INTERRUPTED" => EndAsync(),
                _ => Task.CompletedTask,
            };
            return;
        }
        _mediaSession = id;
        if ((double?)s["currentTime"] is { } t)
        {
            _clock = t;
            _clockAt = DateTime.UtcNow;
        }
        var was = State;
        State = state switch { "PLAYING" => "playing", "PAUSED" => "paused", _ => "loading" };
        if (s["activeTrackIds"] is JsonArray on && _stream != null)
        {
            var active = on.Select(x => (int?)x).FirstOrDefault(x => _stream.Subtitles.Any(t => t.Index + 1 == x));
            Subtitle = active is { } a ? a - 1 : null;
        }
        if (State != was && State != "loading")
        {
            Report(State);
        }
    }

    private async Task TickAsync()
    {
        if (_stopped || Item == null)
        {
            return;
        }
        if (_stream != null)
        {
            House.Streams.Get(_stream.Session);  // paused for long: keep the stream
        }
        if (State == "playing" && House.Host.Settings.AutoSkipIntro && _stream?.Markers.FirstOrDefault(m => m.Kind == "intro") is { } intro
            && Position is var at && at >= intro.Start && at < intro.End - 2 && _loading == 0)
        {
            _clock += intro.End - at;  // so the next tick doesn't ask again
            await ControlAsync("seek", intro.End, CancellationToken.None);
        }
        if (State is "playing" or "paused" && !StillWatching && DateTime.UtcNow - _reported > TimeSpan.FromSeconds(10))
        {
            Report(State);
            try
            {
                if (_channel != null && _transport != null)
                {
                    await _channel.SendAsync(CastChannel.Media, _transport, new JsonObject { ["type"] = "GET_STATUS", ["requestId"] = 0 });
                }
            }
            catch (Exception e) when (GoogleCast.Network(e))
            {
                // The channel notices and reconnects.
            }
        }
    }

    /// <summary>Progress, watched marks, lights and tickets: the same as playing on the page.</summary>
    private void Report(string state, bool finished = false)
    {
        if (Item is not { } item || Duration <= 0)
        {
            return;
        }
        _reported = DateTime.UtcNow;
        var at = finished ? Duration : Position;
        House.Streams.Report(DeviceKey, item.Id, at, state);
        _cast.Heard?.Invoke(House.Account.Id, DeviceKey, item, at, Duration, finished ? "stopped" : state);
        var r = House.Cinema.Watch(DeviceKey, item, at, Duration, state);
        if (r.Show != null)
        {
            _ = AskAboutShowAsync(item, r);
        }
        else if (r.Ticket != null || r.Review)
        {
            Ending = r;
            EndingItem = item;
        }
    }

    private async Task AskAboutShowAsync(MediaItem item, Cinema.ReportResult r)
    {
        if (_cast.Settle != null)
        {
            r = await _cast.Settle(House.Host.Library, r);
        }
        if (r.Review)
        {
            EndingItem = item;
            Ending = r;
        }
    }

    // ---------------- endings ----------------

    private MediaItem? NextOf(MediaItem item)
    {
        var before = Cur.Value;
        Cur.Value = House;  // the library calls below ask for the current household
        try
        {
            return LibraryApi.Next(item.Id, _req.Shuffle, _req.List, _played);
        }
        finally
        {
            Cur.Value = before;
        }
    }

    private async Task FinishedAsync()
    {
        await _gate.WaitAsync();
        try
        {
            // A file that breaks off early isn't a finished film.
            Report("stopped", finished: Position > Duration * 0.9);
            State = "loading";
            var st = House.Host.Settings;
            if (Next is { } next && st.UpNextSeconds > 0 && !_stopped)
            {
                if (st.StillWatchingAfter > 0 && ++_unattended >= st.StillWatchingAfter && _req.List == null)
                {
                    State = "paused";
                    StillWatching = true;
                    if (_stream != null)
                    {
                        House.Streams.Stop(_stream.Session);
                    }
                    return;
                }
                if (await StartAsync(next, Following(), 0, CancellationToken.None) is not { } error)
                {
                    return;
                }
                Error = error;
            }
        }
        finally
        {
            _gate.Release();
        }
        await StopAsync();
    }

    /// <summary>The next episode keeps the wish for subtitles and sync, not the track numbers of this file.</summary>
    private CastRequest Following() => _req with { Position = 0, Audio = null, Subtitle = null, SubtitlesOff = Subtitle == null && _stream?.Subtitles.Any(t => !t.Image) == true ? true : null };

    private async Task FailedAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (await SaferAsync(CancellationToken.None) is { } error)
            {
                Error = error;
                State = "ended";
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ReconnectAsync()
    {
        if (_stopped || Interlocked.Exchange(ref _reconnecting, 1) == 1)
        {
            return;
        }
        var session = _appSession;
        try
        {
            for (var i = 0; i < 6 && !_stopped; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(1 + i * 2));
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                    var c = await CastChannel.OpenAsync(Device.Address, Device.Port, cts.Token);
                    c.Start();
                    var status = await c.AskAsync(CastChannel.Receiver, "receiver-0", new JsonObject { ["type"] = "GET_STATUS" }, TimeSpan.FromSeconds(5), cts.Token);
                    if ((string?)AppIn(status)?["sessionId"] != session || _stopped)
                    {
                        c.Dispose();
                        break;
                    }
                    c.Received = OnMessage;
                    c.Lost = () => _ = ReconnectAsync();
                    _channel = c;
                    await c.SendAsync(CastChannel.Connection, _transport!, new JsonObject { ["type"] = "CONNECT" });
                    await c.SendAsync(CastChannel.Media, _transport!, new JsonObject { ["type"] = "GET_STATUS", ["requestId"] = 0 });
                    return;
                }
                catch (Exception e) when (GoogleCast.Network(e))
                {
                    AppLog.Info($"cast: {Device.Name} is away: {e.Message}");
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _reconnecting, 0);
        }
        await EndAsync();
    }

    // ---------------- the remote ----------------

    public async Task<string?> ControlAsync(string command, double? value, CancellationToken ct)
    {
        _unattended = 0;
        if (command == "stop")
        {
            await StopAsync();
            return null;
        }
        if (!await _gate.WaitAsync(TimeSpan.FromSeconds(30), ct))
        {
            return $"{Device.Name} is busy.";
        }
        try
        {
            if (_stopped || Item == null || _stream == null || _channel == null)
            {
                return "Nothing is playing there any more.";
            }
            switch (command)
            {
                case "play" when StillWatching && Next != null:
                case "next" when Next != null:
                    if (!StillWatching)
                    {
                        Report("stopped");
                    }
                    StillWatching = false;
                    return await StartAsync(Next, Following(), 0, ct);
                case "play" or "pause":
                    await MediaAsync(new JsonObject { ["type"] = command.ToUpperInvariant() }, ct);
                    return null;
                case "seek" when value is { } to:
                    return await SeekAsync(Math.Clamp(to, 0, Math.Max(0, Duration - 2)), ct);
                case "volume" when value is { } v:
                    Volume = Math.Clamp(v, 0, 1);
                    await _channel.SendAsync(CastChannel.Receiver, "receiver-0", new JsonObject { ["type"] = "SET_VOLUME", ["requestId"] = 0, ["volume"] = new JsonObject { ["level"] = Volume } });
                    return null;
                case "mute" when value is { } m:
                    Muted = m > 0;
                    await _channel.SendAsync(CastChannel.Receiver, "receiver-0", new JsonObject { ["type"] = "SET_VOLUME", ["requestId"] = 0, ["volume"] = new JsonObject { ["muted"] = Muted } });
                    return null;
                case "subtitle":
                    // Below 0 or nothing: off.
                    var track = value is >= 0 ? (int)value : (int?)null;
                    if (track != null && !_stream.Subtitles.Any(t => t.Index == track && !t.Image))
                    {
                        return "Picture subtitles can't be shown on this screen.";
                    }
                    await MediaAsync(new JsonObject { ["type"] = "EDIT_TRACKS_INFO", ["activeTrackIds"] = track is { } i ? new JsonArray(i + 1) : new JsonArray() }, ct);
                    Subtitle = track;
                    _req = _req with { Subtitle = track, SubtitlesOff = track == null };
                    House.Host.Library.Lists.RememberTracks(LibraryApi.ChoiceKey(Item), subtitlesOff: track == null,
                        subtitleTrack: _stream.Subtitles.FirstOrDefault(t => t.Index == track) is { } on ? Streams.Mark(on) : null);
                    return null;
                case "audio" when value is { } a:
                    if (_stream.AudioTracks.FirstOrDefault(t => t.Index == (int)a) is { } heard)
                    {
                        House.Host.Library.Lists.RememberTracks(LibraryApi.ChoiceKey(Item), audioTrack: Streams.Mark(heard));
                    }
                    return await StartAsync(Item, _req with { Audio = (int)a, Subtitle = Subtitle, SubtitlesOff = Subtitle == null }, Position, ct);
                default:
                    return "That can't be done right now.";
            }
        }
        catch (Exception e) when (GoogleCast.Network(e))
        {
            return $"{Device.Name} didn't answer.";
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Inside what's ready the device seeks itself; past it (or before the start of a remux) the stream starts again there.</summary>
    private async Task<string?> SeekAsync(double to, CancellationToken ct)
    {
        var at = to;
        if (_stream!.Mode is not ("direct" or "server"))
        {
            at = to - _stream.Offset;
            if (House.Streams.Get(_stream.Session) is not { } s || at < 0 || at > Streams.Ready(s) - 4)
            {
                return await StartAsync(Item!, _req with { Subtitle = Subtitle, SubtitlesOff = Subtitle == null }, to, ct);
            }
        }
        await MediaAsync(new JsonObject { ["type"] = "SEEK", ["currentTime"] = at }, ct);
        _clock = at;
        _clockAt = DateTime.UtcNow;
        return null;
    }

    private async Task MediaAsync(JsonObject body, CancellationToken ct)
    {
        if (_mediaSession == null || _transport == null)
        {
            throw new IOException("no media session");
        }
        body["mediaSessionId"] = _mediaSession;
        var r = await _channel!.AskAsync(CastChannel.Media, _transport, body, TimeSpan.FromSeconds(8), ct);
        if ((string?)r["type"] is "INVALID_REQUEST" or "INVALID_PLAYER_STATE")
        {
            throw new IOException((string?)r["type"]);
        }
    }

    /// <summary>Stops the device and lets go of it.</summary>
    public async Task StopAsync()
    {
        try
        {
            if (!_stopped && _channel != null && _appSession != null)
            {
                await _channel.SendAsync(CastChannel.Receiver, "receiver-0", new JsonObject { ["type"] = "STOP", ["requestId"] = 0, ["sessionId"] = _appSession });
            }
        }
        catch (Exception e) when (GoogleCast.Network(e))
        {
            // Already gone.
        }
        await EndAsync();
    }

    private Task EndAsync()
    {
        lock (_played)
        {
            if (_stopped)
            {
                return Task.CompletedTask;
            }
            _stopped = true;
        }
        if (State is "playing" or "paused" && !StillWatching)
        {
            Report("stopped");
        }
        State = "ended";
        _timer?.Dispose();
        _channel?.Dispose();
        if (_stream != null)
        {
            House.Streams.Stop(_stream.Session);
        }
        AppLog.Info($"cast: done on {Device.Name}");
        // The page asks once more, for the ticket and the reason.
        _ = Task.Delay(TimeSpan.FromSeconds(20)).ContinueWith(_ => _cast.Gone(this));
        return Task.CompletedTask;
    }
}
