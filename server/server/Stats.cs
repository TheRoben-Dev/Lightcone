using System.Globalization;
using System.Text.Json;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

// ====================================================================== shapes (camelCase JSON)

public sealed record StatsUser(string? Id, string Name, string? Username);

/// <param name="Kind">"app" (native Lightcone), "web" (browser, Home Screen app, TV app) or "other" (any other Jellyfin client).</param>
public sealed record StatsDevice(string? Id, string Name, string Client, string Kind, string? Version, string? Address);

/// <param name="Type">movie, episode, track, video, musicvideo, … (Jellyfin's type, lower case).</param>
/// <param name="Display">A one-line label: "Show · S01E02 · Title", "Film (2019)", "Artist – Track".</param>
public sealed record StatsItem(string? Id, string Type, string Title, string? SeriesTitle, int? Season, int? Episode, int? Year, string? Artist, string? Album, string Display);

public sealed record StatsMedia(string? Container, string? VideoCodec, int? Width, int? Height, string? Resolution, bool Hdr, string? AudioCodec, int? AudioChannels, long? BitrateKbps);

/// <param name="By">"jellyfin" (the library engine converts) or "lightcone" (the companion's own ffmpeg).</param>
/// <param name="Hardware">qsv, vaapi, nvenc, … or null for the CPU.</param>
/// <param name="Reasons">Jellyfin's transcode reasons (VideoCodecNotSupported, …); empty when unknown.</param>
public sealed record StatsTranscode(bool VideoDirect, bool AudioDirect, string By, string? Hardware, IReadOnlyList<string> Reasons, string? ReasonText,
    string? VideoCodec, string? AudioCodec, string? Container, int? Width, int? Height, double? Framerate, double? Progress, long? BitrateKbps);

/// <param name="Source">Where the session was seen: "jellyfin", "lightcone" (a companion stream only) or "both".</param>
/// <param name="State">playing, paused or buffering.</param>
/// <param name="PlayMethod">directplay, directstream (remuxed, video untouched) or transcode.</param>
/// <param name="Progress">0–100, when the position and length are known.</param>
public sealed record StatsSession(string Id, string Source, string State, StatsUser User, StatsDevice Device, StatsItem Item,
    double? PositionSec, double? DurationSec, double? Progress, string PlayMethod, StatsTranscode? Transcode, StatsMedia Media,
    long? BitrateKbps, DateTime? Started, DateTime? LastActivity);

public sealed record StatsTotals(int Active, int Playing, int Paused, int DirectPlay, int DirectStream, int Transcode, int HwTranscode, long BandwidthKbps, int Users);

public sealed record StatsWarning(string Level, string Code, string Message);

public sealed record StatsDisk(string Path, long Total, long Free, bool Network);

/// <summary>
/// The read-only stats API: who is watching what (Jellyfin's sessions merged with the companion's own
/// browser and TV streams), stream totals, library counts, recent activity and server health, in
/// one place for dashboards such as Nightgrid. Opened by admins and by monitor tokens; see
/// server/docs/stats-api.md.
/// </summary>
public sealed class Stats
{
    private static readonly DateTime StartedAt = DateTime.UtcNow;
    private readonly ServerContext _c;
    private readonly WebUpdater _updater;
    private (DateTime At, object Value)? _libraries;
    private (DateTime At, ActivityResult Value)? _activity;

    public Stats(ServerContext c, WebUpdater updater)
    {
        _c = c;
        _updater = updater;
    }

    public static bool IsStatsPath(string path) => path == "/api/stats" || path.StartsWith("/api/stats/", StringComparison.Ordinal);

    public void Map(WebApplication app)
    {
        app.MapGet("/api/stats", async (CancellationToken ct) => Results.Ok(await FullAsync(ct)));
        app.MapGet("/api/stats/sessions", async (CancellationToken ct) =>
        {
            var (sessions, error) = await SessionsAsync(ct);
            return Results.Ok(new { generatedAt = DateTime.UtcNow, streams = Totals(sessions), sessions, error });
        });
        app.MapGet("/api/stats/activity", async (int? limit, CancellationToken ct) =>
        {
            var a = await ActivityAsync(ct);
            var n = Math.Clamp(limit ?? 20, 1, 100);
            return Results.Ok(new { generatedAt = DateTime.UtcNow, plays = a.Plays.Take(n), recentlyAdded = a.RecentlyAdded.Take(n), events = a.Events.Take(n), a.Error });
        });

        // Monitor tokens: the owner or an admin makes and revokes them (/api/admin/ is admin-only).
        var tokens = _c.MonitorTokens;
        app.MapGet("/api/admin/monitor-tokens", () => Results.Ok(tokens.All.Select(TokenDto)));
        app.MapPost("/api/admin/monitor-tokens", (HttpContext ctx, NameOnlyBody b) =>
        {
            var me = (Account)ctx.Items["account"]!;
            var secret = tokens.Create(b.Name ?? "", me.Name, out var t);
            AppLog.Info($"server: {me.Username} made monitor token {t.Id} ({t.Name})");
            return Results.Ok(new { token = secret, key = TokenDto(t) });
        });
        app.MapDelete("/api/admin/monitor-tokens/{id}", (HttpContext ctx, string id) =>
        {
            if (!tokens.Revoke(id))
            {
                return Results.NotFound();
            }
            AppLog.Info($"server: {((Account)ctx.Items["account"]!).Username} revoked monitor token {id}");
            return Results.Ok();
        });
    }

    private static object TokenDto(MonitorToken t) => new { t.Id, t.Name, t.Prefix, t.Created, t.CreatedBy, t.LastUsed, t.LastAddress };

    // ================================================================== the full snapshot

    public async Task<object> FullAsync(CancellationToken ct)
    {
        var sessionsTask = SessionsAsync(ct);
        var activityTask = ActivityAsync(ct);
        var librariesTask = LibrariesAsync(ct);
        var healthTask = HealthAsync(ct);
        await Task.WhenAll(sessionsTask, activityTask, librariesTask, healthTask);
        var (sessions, sessionError) = sessionsTask.Result;
        var activity = activityTask.Result;
        var health = healthTask.Result;
        var totals = Totals(sessions);

        var lastPlayed = activity.Plays.Where(p => p.User?.Id != null).GroupBy(p => p.User!.Id!).ToDictionary(g => g.Key, g => g.First());
        var users = _c.Accounts.All.Select(a => new
        {
            a.Id,
            name = a.Name,
            a.Username,
            role = a.Role.ToString().ToLowerInvariant(),
            watching = sessions.Count(s => s.User.Id == a.Id),
            lastPlayed = lastPlayed.GetValueOrDefault(a.Id) is { } p ? new { p.Date, p.Item } : null,
        }).ToList();

        var warnings = Warnings(health, sessions, sessionError, activity.Error);
        return new
        {
            generatedAt = DateTime.UtcNow,
            server = new
            {
                name = health.ServerName,
                version = _updater.Current,
                channel = _c.WebSettings.Channel,
                install = _c.Options.InstallKind,
                uptimeSec = (long)(DateTime.UtcNow - StartedAt).TotalSeconds,
                update = new { available = _updater.UpdateAvailable, latest = _updater.Latest?.Version, checkedAt = _updater.CheckedAt },
                jellyfin = new { state = _c.Jellyfin.State, version = health.JellyfinVersion, restartPending = health.RestartPending, error = health.JellyfinError },
                accounts = _c.Accounts.All.Count,
                devices = _c.Pairing.Devices.Count,
            },
            streams = totals,
            sessions,
            users,
            libraries = librariesTask.Result,
            recentlyAdded = activity.RecentlyAdded.Take(12),
            recentPlays = activity.Plays.Take(15),
            health = new
            {
                host = health.Host,
                transcoding = new { hwAccel = _c.Server.HwAccel, gpu = _c.Server.GpuName },
                disks = health.Disks,
                tasks = health.Tasks,
                inbox = health.Inbox,
                helper = health.Helper,
            },
            warnings,
        };
    }

    // ================================================================== sessions

    /// <summary>Everyone watching now: Jellyfin's sessions, enriched with and completed by the companion's streams.</summary>
    public async Task<(List<StatsSession> Sessions, string? Error)> SessionsAsync(CancellationToken ct)
    {
        var lookup = Lookup.From(_c);
        JsonElement jf = default;
        string? error = null;
        if (_c.Jellyfin.Ready)
        {
            try
            {
                jf = await _c.Jellyfin.SessionsAsync(ct);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
            {
                error = e.Message;
            }
        }
        else
        {
            error = _c.Jellyfin.Error ?? $"Jellyfin is {_c.Jellyfin.State}";
        }
        var streams = _c.Households.Loaded
            .SelectMany(h => h.Streams.Active.Select(s => new HouseholdStream(h, s)))
            .ToList();
        return (Merge(jf, streams, lookup, _c.Server.HwAccel), error);
    }

    /// <summary>A companion stream and whose it is.</summary>
    public sealed record HouseholdStream(Household Household, Streams.Session Session);

    /// <summary>Who's who: accounts by Jellyfin user, paired devices, and each account's companion Jellyfin device.</summary>
    public sealed record Lookup(IReadOnlyDictionary<string, Account> ByJellyfinUser, IReadOnlyDictionary<string, PairedDevice> Devices, IReadOnlyDictionary<string, string> CompanionDevices)
    {
        public static Lookup From(ServerContext c) => new(
            c.Accounts.All.Where(a => a.JellyfinUserId.Length > 0).GroupBy(a => a.JellyfinUserId).ToDictionary(g => g.Key, g => g.First()),
            c.Pairing.Devices.ToDictionary(d => d.Id),
            c.Households.Loaded.GroupBy(h => h.Host.Jellyfin.Client.DeviceId).ToDictionary(g => g.Key, g => g.First().Account.Id));
    }

    public static List<StatsSession> Merge(JsonElement jellyfinSessions, IReadOnlyList<HouseholdStream> streams, Lookup lookup, string serverHwAccel)
    {
        var list = new List<StatsSession>();
        var used = new HashSet<string>();
        if (jellyfinSessions.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in jellyfinSessions.EnumerateArray())
            {
                if (FromJellyfin(s, lookup) is not { } session)
                {
                    continue;
                }
                // The companion plays browser and TV streams through each account's own Jellyfin
                // session: find the stream behind it for the real device and how it's delivered.
                if (Str(s, "DeviceId") is { } devId && lookup.CompanionDevices.TryGetValue(devId, out var accountId))
                {
                    var match = streams
                        .Where(x => x.Household.Account.Id == accountId && !used.Contains(x.Session.Id) && session.Item.Id != null && JellyfinKey(x.Session.ItemId) == session.Item.Id)
                        .OrderByDescending(x => x.Session.Reported ?? x.Session.LastUsed)
                        .FirstOrDefault();
                    if (match != null)
                    {
                        used.Add(match.Session.Id);
                        session = Enrich(session, match, lookup, serverHwAccel, s);
                    }
                    else
                    {
                        session = session with { Device = session.Device with { Name = "Lightcone Web", Client = "Lightcone Web", Kind = "web" } };
                    }
                }
                list.Add(session);
            }
        }
        foreach (var x in streams.Where(x => !used.Contains(x.Session.Id)))
        {
            if (FromStream(x, lookup, serverHwAccel) is { } s)
            {
                list.Add(s);
            }
        }
        return list.OrderBy(s => s.State == "paused").ThenBy(s => s.User.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>"jellyfin:{server}:{item}" → the Jellyfin item id (null for other sources).</summary>
    public static string? JellyfinKey(string lightconeId) =>
        lightconeId.StartsWith("jellyfin:", StringComparison.Ordinal) && lightconeId.LastIndexOf(':') is var i and > 9 ? lightconeId[(i + 1)..] : null;

    public static StatsSession? FromJellyfin(JsonElement s, Lookup lookup)
    {
        if (!s.TryGetProperty("NowPlayingItem", out var item) || item.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        var play = s.TryGetProperty("PlayState", out var ps) && ps.ValueKind == JsonValueKind.Object ? ps : default;
        var tc = s.TryGetProperty("TranscodingInfo", out var t) && t.ValueKind == JsonValueKind.Object ? t : default;

        var jfUser = Str(s, "UserId");
        var account = jfUser != null ? lookup.ByJellyfinUser.GetValueOrDefault(jfUser) : null;
        var user = account != null ? new StatsUser(account.Id, account.Name, account.Username) : new StatsUser(null, Str(s, "UserName") ?? "Unknown", Str(s, "UserName"));

        var deviceId = Str(s, "DeviceId");
        var device = new StatsDevice(deviceId, Str(s, "DeviceName") ?? "Unknown device", Str(s, "Client") ?? "Unknown", "other", Str(s, "ApplicationVersion"), Str(s, "RemoteEndPoint"));
        if (deviceId != null && deviceId.StartsWith("lc-app-", StringComparison.Ordinal))
        {
            var paired = lookup.Devices.GetValueOrDefault(deviceId["lc-app-".Length..]);
            device = device with { Id = paired?.Id ?? deviceId, Name = paired?.Name ?? device.Name, Client = "Lightcone", Kind = "app" };
        }

        var duration = Ticks(item, "RunTimeTicks");
        var position = play.ValueKind == JsonValueKind.Object ? Ticks(play, "PositionTicks") : null;
        var paused = play.ValueKind == JsonValueKind.Object && Bool(play, "IsPaused");

        var streams = item.TryGetProperty("MediaStreams", out var ms) && ms.ValueKind == JsonValueKind.Array ? ms.EnumerateArray().ToList() : [];
        var video = streams.FirstOrDefault(x => Str(x, "Type") == "Video");
        var audioIndex = play.ValueKind == JsonValueKind.Object ? Int(play, "AudioStreamIndex") : null;
        var audio = streams.FirstOrDefault(x => Str(x, "Type") == "Audio" && (audioIndex == null ? Bool(x, "IsDefault") : Int(x, "Index") == audioIndex));
        if (audio.ValueKind != JsonValueKind.Object)
        {
            audio = streams.FirstOrDefault(x => Str(x, "Type") == "Audio");
        }
        var mediaBitrate = streams.Where(x => Str(x, "Type") is "Video" or "Audio").Sum(x => Long(x, "BitRate") ?? 0);
        if (mediaBitrate == 0)
        {
            mediaBitrate = Long(item, "Bitrate") ?? 0;
        }
        var w = video.ValueKind == JsonValueKind.Object ? Int(video, "Width") : null;
        var h = video.ValueKind == JsonValueKind.Object ? Int(video, "Height") : null;
        var media = new StatsMedia(
            Str(item, "Container"),
            video.ValueKind == JsonValueKind.Object ? Str(video, "Codec") : null,
            w, h, Resolution(w, h),
            video.ValueKind == JsonValueKind.Object && Str(video, "VideoRange") is { } vr && vr != "SDR" && vr != "Unknown",
            audio.ValueKind == JsonValueKind.Object ? Str(audio, "Codec") : null,
            audio.ValueKind == JsonValueKind.Object ? Int(audio, "Channels") : null,
            mediaBitrate > 0 ? mediaBitrate / 1000 : null);

        StatsTranscode? transcode = null;
        if (tc.ValueKind == JsonValueKind.Object)
        {
            var hw = Str(tc, "HardwareAccelerationType");
            transcode = new StatsTranscode(
                Bool(tc, "IsVideoDirect"), Bool(tc, "IsAudioDirect"), "jellyfin",
                hw is null or "" or "none" ? null : hw.ToLowerInvariant(),
                Reasons(tc), null,
                Str(tc, "VideoCodec"), Str(tc, "AudioCodec"), Str(tc, "Container"),
                Int(tc, "Width"), Int(tc, "Height"), Double(tc, "Framerate"), Double(tc, "CompletionPercentage"),
                Long(tc, "Bitrate") is { } b ? b / 1000 : null);
        }
        var method = (play.ValueKind == JsonValueKind.Object ? Str(play, "PlayMethod") : null) switch
        {
            "DirectPlay" => "directplay",
            "DirectStream" => "directstream",
            "Transcode" => transcode is { VideoDirect: true, AudioDirect: true } ? "directstream" : "transcode",
            _ => transcode == null ? "directplay" : transcode.VideoDirect && transcode.AudioDirect ? "directstream" : "transcode",
        };
        if (method == "directplay")
        {
            transcode = null;
        }
        return new StatsSession(
            Str(s, "Id") ?? Guid.NewGuid().ToString("N"),
            "jellyfin",
            paused ? "paused" : "playing",
            user,
            device,
            ItemOf(item),
            position, duration, Percent(position, duration),
            method, transcode, media,
            transcode?.BitrateKbps ?? media.BitrateKbps,
            null,
            Date(s, "LastPlaybackCheckIn") ?? Date(s, "LastActivityDate"));
    }

    /// <summary>A Jellyfin session that is really one of the companion's streams: its device, delivery and position.</summary>
    private static StatsSession Enrich(StatsSession s, HouseholdStream x, Lookup lookup, string serverHwAccel, JsonElement jf)
    {
        var st = x.Session;
        var (method, transcode) = Delivery(st, serverHwAccel, s.Transcode);
        var position = st.Reported is { } r && DateTime.UtcNow - r < TimeSpan.FromMinutes(1) ? st.Position : s.PositionSec;
        var state = st.Reported is { } r2 && DateTime.UtcNow - r2 < TimeSpan.FromMinutes(1) ? (st.Paused ? "paused" : "playing") : s.State;
        var probe = x.Household.Streams.ProbeOf(st.ItemId);
        return s with
        {
            Id = st.Id,
            Source = "both",
            State = state,
            Device = WebDevice(st, lookup, s.Device.Address),
            PositionSec = position,
            Progress = Percent(position, s.DurationSec),
            PlayMethod = method,
            Transcode = transcode,
            Media = probe != null ? MediaOf(probe, st.AudioIndex) : s.Media,
            BitrateKbps = transcode?.BitrateKbps ?? (probe is { Bitrate: > 0 } ? probe.Bitrate / 1000 : s.BitrateKbps),
            Started = st.Started,
        };
    }

    /// <summary>A companion stream Jellyfin doesn't know about (not reported yet, or a non-Jellyfin title).</summary>
    public static StatsSession? FromStream(HouseholdStream x, Lookup lookup, string serverHwAccel)
    {
        var st = x.Session;
        var item = x.Household.Host.Library.Find(st.ItemId);
        var probe = x.Household.Streams.ProbeOf(st.ItemId);
        var a = x.Household.Account;
        var (method, transcode) = Delivery(st, serverHwAccel, null);
        var duration = probe?.Duration is > 0 ? probe.Duration : item?.Duration;
        var fresh = DateTime.UtcNow - (st.Reported ?? st.LastUsed) < TimeSpan.FromSeconds(45);
        return new StatsSession(
            st.Id,
            "lightcone",
            st.Paused ? "paused" : st.Reported == null && !fresh ? "buffering" : "playing",
            new StatsUser(a.Id, a.Name, a.Username),
            WebDevice(st, lookup, null),
            item != null ? ItemOf(item) : new StatsItem(JellyfinKey(st.ItemId), "video", "Unknown title", null, null, null, null, null, null, "Unknown title"),
            st.Position, duration, Percent(st.Position, duration),
            method, transcode,
            probe != null ? MediaOf(probe, st.AudioIndex) : new StatsMedia(null, null, null, null, null, false, null, null, null),
            transcode?.BitrateKbps ?? (probe is { Bitrate: > 0 } ? probe.Bitrate / 1000 : null),
            st.Started,
            st.Reported ?? st.LastUsed);
    }

    private static StatsDevice WebDevice(Streams.Session st, Lookup lookup, string? address)
    {
        if (st.Device.StartsWith("cast:", StringComparison.Ordinal))
        {
            return new StatsDevice(st.Device, "Google Cast", "Google Cast", "other", null, address);
        }
        var d = lookup.Devices.GetValueOrDefault(st.Device);
        return new StatsDevice(st.Device, d?.Name ?? "Browser", d?.Kind == "app" ? "Lightcone" : "Lightcone Web", d?.Kind == "app" ? "app" : "web", null, address);
    }

    /// <summary>How the companion delivers a stream: direct play, a remux (video untouched) or a conversion.</summary>
    public static (string Method, StatsTranscode? Transcode) Delivery(Streams.Session st, string serverHwAccel, StatsTranscode? jellyfin)
    {
        switch (st.Mode)
        {
            case "direct":
                return ("directplay", null);
            case "server":
                // The library engine converts it (a lower quality away from home, or a codec the device lacks).
                return ("transcode", jellyfin ?? new StatsTranscode(false, false, "jellyfin", serverHwAccel is "none" or "" ? null : serverHwAccel, [], st.Reason,
                    null, null, null, null, null, null, null, null));
            default:
                var t = new StatsTranscode(st.VideoDirect, st.AudioDirect, "lightcone", null,
                    [.. st.VideoDirect ? Array.Empty<string>() : ["VideoCodecNotSupported"], .. st.AudioDirect ? Array.Empty<string>() : ["AudioCodecNotSupported"]],
                    st.Reason, st.VideoDirect ? null : "h264", st.AudioDirect ? null : "aac", "hls", null, null, null, null, null);
                return (st.VideoDirect ? "directstream" : "transcode", st.VideoDirect && st.AudioDirect ? null : t);
        }
    }

    public static StatsTotals Totals(IReadOnlyList<StatsSession> s) => new(
        s.Count,
        s.Count(x => x.State != "paused"),
        s.Count(x => x.State == "paused"),
        s.Count(x => x.PlayMethod == "directplay"),
        s.Count(x => x.PlayMethod == "directstream"),
        s.Count(x => x.PlayMethod == "transcode"),
        s.Count(x => x.PlayMethod == "transcode" && x.Transcode?.Hardware != null),
        s.Sum(x => x.BitrateKbps ?? 0),
        s.Select(x => x.User.Id ?? x.User.Name).Distinct().Count());

    // ================================================================== items and media

    public static StatsItem ItemOf(JsonElement i)
    {
        var type = (Str(i, "Type") ?? "Video").ToLowerInvariant() switch { "audio" => "track", var t => t };
        var title = Str(i, "Name") ?? "Unknown title";
        var series = Str(i, "SeriesName");
        var season = Int(i, "ParentIndexNumber");
        var episode = Int(i, "IndexNumber");
        var year = Int(i, "ProductionYear");
        var artist = Str(i, "AlbumArtist") ?? (i.TryGetProperty("Artists", out var ar) && ar.ValueKind == JsonValueKind.Array && ar.GetArrayLength() > 0 ? ar[0].GetString() : null);
        var album = Str(i, "Album");
        return new StatsItem(Str(i, "Id"), type, title, type == "episode" ? series : null, type == "episode" ? season : null, type == "episode" ? episode : null, year,
            type == "track" ? artist : null, type == "track" ? album : null, Display(type, title, series, season, episode, year, artist));
    }

    public static StatsItem ItemOf(MediaItem i)
    {
        var type = i.Kind switch { MediaKind.Movie => "movie", MediaKind.Episode => "episode", MediaKind.Track => "track", _ => "video" };
        var series = type == "episode" ? i.ParentTitle : null;
        var artist = type == "track" ? i.ParentTitle : null;
        var ep = type == "episode" ? i.Index : null;
        var season = type == "episode" ? i.Season : null;
        return new StatsItem(JellyfinKey(i.Id) ?? i.Id, type, i.Title, series, season, ep, i.Year, artist, null, Display(type, i.Title, series, season, ep, i.Year, artist));
    }

    public static string Display(string type, string title, string? series, int? season, int? episode, int? year, string? artist) => type switch
    {
        "episode" when series != null => $"{series} · {(season != null ? $"S{season:00}" : "")}{(episode != null ? $"E{episode:00}" : "")}{(season != null || episode != null ? " · " : "")}{title}",
        "track" when artist != null => $"{artist} – {title}",
        "movie" when year != null => $"{title} ({year})",
        _ => title,
    };

    private static StatsMedia MediaOf(ProbeInfo p, int? audioIndex)
    {
        var a = p.Audio.FirstOrDefault(x => x.Index == audioIndex) ?? p.Audio.FirstOrDefault(x => x.Default) ?? p.Audio.FirstOrDefault();
        var container = p.Container.Split(',')[0];
        return new StatsMedia(container == "mov" ? "mp4" : container, p.VideoCodec is "" ? null : p.VideoCodec, p.Width > 0 ? p.Width : null, p.Height > 0 ? p.Height : null,
            Resolution(p.Width, p.Height), p.Hdr || p.DolbyVision, a?.Codec, a?.Channels, p.Bitrate > 0 ? p.Bitrate / 1000 : null);
    }

    /// <summary>"4K", "1080p", "720p", "480p", "SD" (from the frame size, so scope films still count as 4K).</summary>
    public static string? Resolution(int? w, int? h)
    {
        if (w is not > 0 || h is not > 0)
        {
            return null;
        }
        return w >= 3200 || h >= 1800 ? "4K"
            : w >= 1700 || h >= 1000 ? "1080p"
            : w >= 1180 || h >= 700 ? "720p"
            : h >= 560 ? "576p"
            : h >= 470 ? "480p"
            : "SD";
    }

    // ================================================================== libraries

    private async Task<object?> LibrariesAsync(CancellationToken ct)
    {
        if (_libraries is { } cached && DateTime.UtcNow - cached.At < TimeSpan.FromMinutes(2))
        {
            return cached.Value;
        }
        if (!_c.Jellyfin.Ready)
        {
            return null;
        }
        try
        {
            var counts = await _c.Jellyfin.QueryAsync("/Items/Counts", ct);
            var folders = await _c.Jellyfin.LibrariesAsync(ct);
            var items = new List<object>();
            foreach (var f in folders.EnumerateArray())
            {
                var id = Str(f, "ItemId");
                var type = Str(f, "CollectionType") ?? "mixed";
                var (main, extra) = type switch
                {
                    "movies" => ("Movie", null),
                    "tvshows" => ("Series", "Episode"),
                    "music" => ("MusicAlbum", "Audio"),
                    "musicvideos" => ("MusicVideo", null),
                    "homevideos" => ("Video,Photo", null),
                    "boxsets" => ("BoxSet", null),
                    "books" => ("Book", null),
                    _ => ("Movie,Series,Video,MusicAlbum", (string?)null),
                };
                int? count = null, extraCount = null;
                if (id != null)
                {
                    count = await CountAsync(id, main, ct);
                    extraCount = extra != null ? await CountAsync(id, extra, ct) : null;
                }
                items.Add(new
                {
                    id,
                    name = Str(f, "Name"),
                    type,
                    count,
                    childCount = extraCount,
                    childType = extra?.ToLowerInvariant() switch { "episode" => "episodes", "audio" => "tracks", _ => null },
                    paths = f.TryGetProperty("Locations", out var l) && l.ValueKind == JsonValueKind.Array ? l.EnumerateArray().Select(x => x.GetString()).ToList() : [],
                });
            }
            var value = new
            {
                totals = new
                {
                    movies = Int(counts, "MovieCount") ?? 0,
                    shows = Int(counts, "SeriesCount") ?? 0,
                    episodes = Int(counts, "EpisodeCount") ?? 0,
                    albums = Int(counts, "AlbumCount") ?? 0,
                    tracks = Int(counts, "SongCount") ?? 0,
                    artists = Int(counts, "ArtistCount") ?? 0,
                    musicVideos = Int(counts, "MusicVideoCount") ?? 0,
                    collections = Int(counts, "BoxSetCount") ?? 0,
                    books = Int(counts, "BookCount") ?? 0,
                },
                items,
            };
            _libraries = (DateTime.UtcNow, value);
            return value;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            AppLog.Warn($"stats: library counts failed: {e.Message}");
            return _libraries?.Value;
        }
    }

    private async Task<int?> CountAsync(string parentId, string types, CancellationToken ct)
    {
        var r = await _c.Jellyfin.QueryAsync($"/Items?ParentId={Uri.EscapeDataString(parentId)}&Recursive=true&IncludeItemTypes={types}&Limit=0&EnableTotalRecordCount=true", ct);
        return Int(r, "TotalRecordCount");
    }

    // ================================================================== activity

    public sealed record StatsPlay(DateTime Date, StatsUser? User, StatsItem? Item, string? Device, string Text);

    public sealed record StatsAdded(DateTime? Date, StatsItem Item);

    public sealed record StatsEvent(DateTime Date, string Type, string Text, string? User, string Severity);

    public sealed record ActivityResult(IReadOnlyList<StatsPlay> Plays, IReadOnlyList<StatsAdded> RecentlyAdded, IReadOnlyList<StatsEvent> Events, string? Error);

    private async Task<ActivityResult> ActivityAsync(CancellationToken ct)
    {
        if (_activity is { } cached && DateTime.UtcNow - cached.At < TimeSpan.FromSeconds(20))
        {
            return cached.Value;
        }
        if (!_c.Jellyfin.Ready)
        {
            return new ActivityResult([], [], [], _c.Jellyfin.Error ?? $"Jellyfin is {_c.Jellyfin.State}");
        }
        try
        {
            var lookup = Lookup.From(_c);
            var log = await _c.Jellyfin.QueryAsync("/System/ActivityLog/Entries?startIndex=0&limit=150", ct);
            var entries = Arr(log, "Items").ToList();
            var playIds = entries.Where(IsPlay).Select(e => Str(e, "ItemId")).OfType<string>().Distinct().Take(60).ToList();
            var items = new Dictionary<string, JsonElement>();
            if (playIds.Count > 0)
            {
                var r = await _c.Jellyfin.QueryAsync($"/Items?Ids={string.Join(',', playIds)}&Fields=ProductionYear&EnableImages=false", ct);
                foreach (var i in Arr(r, "Items"))
                {
                    if (Str(i, "Id") is { } id)
                    {
                        items[id] = i;
                    }
                }
            }
            var added = await _c.Jellyfin.QueryAsync("/Items?Recursive=true&SortBy=DateCreated&SortOrder=Descending&IncludeItemTypes=Movie,Episode&Limit=20&Fields=DateCreated,ProductionYear&EnableImages=false", ct);
            var value = new ActivityResult(
                Plays(entries, items, lookup),
                Arr(added, "Items").Select(i => new StatsAdded(Date(i, "DateCreated"), ItemOf(i))).ToList(),
                entries.Take(50).Select(e => new StatsEvent(Date(e, "Date") ?? DateTime.MinValue, Str(e, "Type") ?? "", Str(e, "Name") ?? "",
                    UserName(Str(e, "UserId"), lookup), Str(e, "Severity") ?? "Information")).ToList(),
                null);
            _activity = (DateTime.UtcNow, value);
            return value;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return new ActivityResult(_activity?.Value.Plays ?? [], _activity?.Value.RecentlyAdded ?? [], _activity?.Value.Events ?? [], e.Message);
        }
    }

    private static bool IsPlay(JsonElement e) => Str(e, "Type") is "VideoPlayback" or "AudioPlayback";

    /// <summary>Playback starts from Jellyfin's activity log, newest first, with their titles.</summary>
    public static List<StatsPlay> Plays(IEnumerable<JsonElement> entries, IReadOnlyDictionary<string, JsonElement> items, Lookup lookup) =>
        entries.Where(IsPlay).Select(e =>
        {
            var jfUser = Str(e, "UserId");
            var account = jfUser != null ? lookup.ByJellyfinUser.GetValueOrDefault(jfUser) : null;
            var text = Str(e, "Name") ?? "";
            var item = Str(e, "ItemId") is { } id && items.TryGetValue(id, out var i) ? ItemOf(i) : null;
            // Jellyfin's text: "{user} is playing {title} on {client} - {device}".
            var on = text.LastIndexOf(" on ", StringComparison.Ordinal);
            var device = on > 0 ? text[(on + 4)..] : null;
            return new StatsPlay(Date(e, "Date") ?? DateTime.MinValue, account != null ? new StatsUser(account.Id, account.Name, account.Username) : null, item, device, text);
        }).ToList();

    private static string? UserName(string? jfUser, Lookup lookup) => jfUser != null && lookup.ByJellyfinUser.TryGetValue(jfUser, out var a) ? a.Name : null;

    // ================================================================== health

    private sealed record HealthResult(string ServerName, string? JellyfinVersion, bool RestartPending, string? JellyfinError, object? Host,
        List<StatsDisk> Disks, object? Tasks, List<(string Name, string When)> FailedTasks, object Inbox, int InboxReview, object? Helper, string? HelperError);

    private async Task<HealthResult> HealthAsync(CancellationToken ct)
    {
        string name = Environment.MachineName;
        string? version = null, error = _c.Jellyfin.Error;
        var restart = false;
        object? tasks = null;
        var failed = new List<(string, string)>();
        if (_c.Jellyfin.Ready)
        {
            try
            {
                var info = await _c.Jellyfin.SystemInfoAsync(ct);
                name = Str(info, "ServerName") is { Length: > 0 } n ? n : name;
                version = Str(info, "Version");
                restart = Bool(info, "HasPendingRestart");
                var all = (await _c.Jellyfin.TasksAsync(ct)).EnumerateArray().ToList();
                tasks = all.Where(t => Str(t, "State") is not "Idle").Select(t => new { name = Str(t, "Name"), state = Str(t, "State")?.ToLowerInvariant(), progress = Double(t, "CurrentProgressPercentage") }).ToList();
                foreach (var t in all)
                {
                    if (t.TryGetProperty("LastExecutionResult", out var l) && l.ValueKind == JsonValueKind.Object && Str(l, "Status") is "Failed" or "Aborted" &&
                        Date(l, "EndTimeUtc") is { } end && DateTime.UtcNow - end < TimeSpan.FromDays(2))
                    {
                        failed.Add((Str(t, "Name") ?? "A task", end.ToString("O", CultureInfo.InvariantCulture)));
                    }
                }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
            {
                error = e.Message;
            }
        }
        object? helper = null;
        string? helperError = null;
        if (_c.Helper.Available)
        {
            try
            {
                helper = await _c.Helper.CallAsync("status", timeout: TimeSpan.FromSeconds(5), ct: ct);
            }
            catch (HostHelperException e)
            {
                helperError = e.Message;
                helper = new { error = e.Message };
            }
        }
        var review = _c.Ingest.Entries.Count(e => e.Status is InboxStatus.Review or InboxStatus.Failed);
        var inbox = new { waiting = _c.Ingest.Entries.Count(e => e.Status == InboxStatus.Waiting), review };
        return new HealthResult(name, version, restart, error, HostInfo(), Disks(_c), tasks, failed, inbox, review, helper, helperError);
    }

    /// <summary>The disks behind the media folders and the Inbox (one entry per file system).</summary>
    internal static List<StatsDisk> Disks(ServerContext c)
    {
        var disks = new List<StatsDisk>();
        var seen = new HashSet<string>();
        foreach (var root in c.Server.BrowseRoots.Append(c.Server.InboxDir).Where(Directory.Exists))
        {
            try
            {
                var d = new DriveInfo(root);
                if (seen.Add($"{d.TotalSize}:{d.AvailableFreeSpace / (64 * 1024 * 1024)}"))
                {
                    disks.Add(new StatsDisk(root, d.TotalSize, d.AvailableFreeSpace, ServerApi.IsNetwork(root)));
                }
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
            {
            }
        }
        return disks;
    }

    /// <summary>Load and memory from /proc (the container sees the host's), null elsewhere.</summary>
    private static object? HostInfo()
    {
        try
        {
            if (!File.Exists("/proc/loadavg"))
            {
                return null;
            }
            var load = File.ReadAllText("/proc/loadavg").Split(' ').Take(3).Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            long Mem(string key) => File.ReadLines("/proc/meminfo").FirstOrDefault(l => l.StartsWith(key + ":", StringComparison.Ordinal)) is { } l
                ? long.Parse(l.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1], CultureInfo.InvariantCulture) * 1024 : 0;
            return new { cpus = Environment.ProcessorCount, load, memTotal = Mem("MemTotal"), memAvailable = Mem("MemAvailable") };
        }
        catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ================================================================== warnings

    private List<StatsWarning> Warnings(HealthResult h, List<StatsSession> sessions, string? sessionError, string? activityError)
    {
        var w = new List<StatsWarning>();
        if (!_c.Jellyfin.Ready)
        {
            w.Add(new("error", "jellyfin-down", $"The library engine is {_c.Jellyfin.State}{(h.JellyfinError != null ? $": {h.JellyfinError}" : "")}."));
        }
        else if (sessionError != null)
        {
            w.Add(new("warn", "sessions-unavailable", $"Couldn't read who is watching: {sessionError}"));
        }
        if (h.RestartPending)
        {
            w.Add(new("warn", "restart-pending", "Jellyfin wants a restart."));
        }
        foreach (var d in h.Disks)
        {
            var pct = d.Total > 0 ? d.Free * 100.0 / d.Total : 100;
            if (pct < 5 || d.Free < 10L * 1024 * 1024 * 1024)
            {
                w.Add(new("error", "disk-full", $"{d.Path} is almost full ({Gb(d.Free)} free of {Gb(d.Total)})."));
            }
            else if (pct < 10)
            {
                w.Add(new("warn", "disk-low", $"{d.Path} is getting full ({Gb(d.Free)} free of {Gb(d.Total)})."));
            }
        }
        foreach (var (name, _) in h.FailedTasks)
        {
            w.Add(new("warn", "task-failed", $"Jellyfin task failed: {name}."));
        }
        if (h.InboxReview > 0)
        {
            w.Add(new("info", "inbox-review", $"{h.InboxReview} {(h.InboxReview == 1 ? "file waits" : "files wait")} in the Inbox for a decision."));
        }
        if (h.HelperError != null)
        {
            w.Add(new("warn", "helper-error", $"Host helper: {h.HelperError}"));
        }
        if (_c.Server.HwAccel is not ("none" or "") && sessions.Any(s => s.Transcode is { By: "jellyfin", Hardware: null, VideoDirect: false }))
        {
            w.Add(new("warn", "cpu-transcode", "A stream is converted on the CPU although hardware transcoding is available."));
        }
        if (_updater.UpdateAvailable)
        {
            w.Add(new("info", "update-available", $"Lightcone Server {_updater.Latest!.Version} is available."));
        }
        if (activityError != null && _c.Jellyfin.Ready)
        {
            w.Add(new("info", "activity-unavailable", $"Couldn't read recent activity: {activityError}"));
        }
        return w;
    }

    private static string Gb(long bytes) => bytes >= 1L << 40 ? $"{bytes / (double)(1L << 40):0.0} TB" : $"{bytes / (double)(1L << 30):0} GB";

    // ================================================================== JSON helpers

    private static IEnumerable<JsonElement> Arr(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    private static string? Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int? Int(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    private static long? Long(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var i) ? i : null;

    private static double? Double(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static bool Bool(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static double? Ticks(JsonElement e, string name) => Long(e, name) is { } t ? Math.Round(t / 10_000_000.0, 1) : null;

    private static DateTime? Date(JsonElement e, string name) =>
        Str(e, name) is { } s && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;

    private static double? Percent(double? position, double? duration) =>
        position is { } p && duration is > 0 ? Math.Round(Math.Clamp(p / duration.Value * 100, 0, 100), 1) : null;

    /// <summary>Jellyfin 10.9+ sends an array of names; older ones a comma-separated string.</summary>
    private static List<string> Reasons(JsonElement tc)
    {
        if (!tc.TryGetProperty("TranscodeReasons", out var r))
        {
            return [];
        }
        return r.ValueKind switch
        {
            JsonValueKind.Array => r.EnumerateArray().Select(x => x.GetString()).OfType<string>().ToList(),
            JsonValueKind.String => (r.GetString() ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            _ => [],
        };
    }
}

public sealed record NameOnlyBody(string? Name);
