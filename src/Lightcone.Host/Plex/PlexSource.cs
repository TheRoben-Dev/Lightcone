using System.Globalization;
using System.Text.Json;
using Lightcone.Host.Library;

namespace Lightcone.Host.Plex;

/// <summary>What the server knows about an item's playback (from any device).</summary>
public sealed record PlexState(double? Offset, bool Watched, DateTime? LastViewed);

/// <summary>
/// One Plex Media Server as a source: its movie, show and music libraries, continue-watching
/// positions and watched state from the server, progress reported back while playing, and
/// intro / credits markers. Items are cached on disk, so the library shows instantly at
/// startup (and offline) while a refresh runs in the background. Files play directly
/// (direct play through mpv); nothing is transcoded.
/// </summary>
public sealed class PlexSource : IMediaSource
{
    private readonly PlexClient _client;
    private readonly string _cacheFile;
    private readonly object _gate = new();
    private PlexServerEntry _entry;
    private IReadOnlyList<MediaItem> _items = [];
    private IReadOnlyList<ServerCollection> _serverCollections = [];
    private Dictionary<string, PlexState> _state = new();
    private readonly Dictionary<string, IReadOnlyList<Marker>> _markers = new();
    private readonly Dictionary<string, SeekPreview> _previews = new();
    private readonly Dictionary<string, ItemDetails> _details = new();
    private List<(string Key, string Type)> _sections = new();
    private readonly Dictionary<string, DateTime> _lastReport = new();

    public PlexSource(PlexClient client, PlexServerEntry entry, string cacheFile)
    {
        _client = client;
        _entry = entry;
        _cacheFile = cacheFile;
        LoadCache();
    }

    public string Id => SourceIdFor(_entry.MachineId);
    public string Name => _entry.Name;
    public string Type => "Plex";
    public PlexServerEntry Entry => _entry;

    public static string SourceIdFor(string machineId) => "plex:" + machineId;

    /// <summary>"Connected", "Offline (showing what was cached)", or what went wrong.</summary>
    public string Status { get; private set; } = "Connecting…";

    public bool Online { get; private set; }

    /// <summary>Raised after a refresh (with the entry, whose last working address may have changed).</summary>
    public event Action? Changed;

    public event Action<PlexServerEntry>? EntryChanged;

    public IReadOnlyList<MediaItem> Items
    {
        get
        {
            lock (_gate)
            {
                return _items;
            }
        }
    }

    public IReadOnlyList<ServerCollection> ServerCollections
    {
        get
        {
            lock (_gate)
            {
                return _serverCollections;
            }
        }
    }

    private string? Base => _entry.LastUri;

    private string RatingKey(string itemId) => itemId[(Id.Length + 1)..];

    // ---- server state ----

    // Durations by id for the items as they are now (was a scan of the whole library per call,
    // and this runs for every item when Home works out what's in progress).
    private Dictionary<string, double?>? _durations;
    private IReadOnlyList<MediaItem>? _durationsOf;

    private double? DurationOf(string itemId)
    {
        if (!ReferenceEquals(_durationsOf, _items) || _durations == null)
        {
            var map = new Dictionary<string, double?>(StringComparer.Ordinal);
            foreach (var i in _items)
            {
                map.TryAdd(i.Id, i.Duration);
            }
            _durations = map;
            _durationsOf = _items;
        }
        return _durations.GetValueOrDefault(itemId);
    }

    public Progress? ServerProgress(string itemId)
    {
        lock (_gate)
        {
            return _state.TryGetValue(itemId, out var s) && s.Offset is > 0 && !s.Watched
                ? new Progress(s.Offset.Value, DurationOf(itemId), s.LastViewed ?? DateTime.MinValue)
                : null;
        }
    }

    public DateTime? ServerLastViewed(string itemId)
    {
        lock (_gate)
        {
            return _state.TryGetValue(itemId, out var s) ? s.LastViewed : null;
        }
    }

    public bool? ServerWatched(string itemId)
    {
        lock (_gate)
        {
            return _state.TryGetValue(itemId, out var s) ? s.Watched : null;
        }
    }

    /// <summary>The account's watchlist on plex.tv (shared by every server of the account).</summary>
    public PlexWatchlist? Watchlist { get; set; }

    public bool? ServerWatchlist(MediaItem item) =>
        item.Kind is MediaKind.Movie or MediaKind.Show ? Watchlist?.Has(item.Guid) : null;

    public void OnWatchlist(MediaItem item, bool on)
    {
        if (item.Guid is { } g && item.Kind is MediaKind.Movie or MediaKind.Show)
        {
            Watchlist?.Set(g, on);
        }
    }

    public IReadOnlyList<Marker> MarkersOf(string itemId)
    {
        lock (_gate)
        {
            return _markers.GetValueOrDefault(itemId) ?? [];
        }
    }

    // ---- reporting ----

    /// <summary>Tells the server where playback is (its "timeline"), at most every 10 s while playing.</summary>
    public void OnProgress(MediaItem item, double position, double? duration, PlaybackState state)
    {
        if (Base is not { } b || !item.Id.StartsWith(Id + ":", StringComparison.Ordinal))
        {
            return;
        }
        var now = DateTime.UtcNow;
        lock (_gate)
        {
            if (state == PlaybackState.Playing && _lastReport.TryGetValue(item.Id, out var last) && now - last < TimeSpan.FromSeconds(10))
            {
                return;
            }
            _lastReport[item.Id] = now;
            var watched = Lightcone.Playback.ResumePolicy.IsWatched(position, duration);
            var prev = _state.GetValueOrDefault(item.Id);
            _state[item.Id] = new PlexState(watched ? null : position, watched || prev?.Watched == true && position < 1, now);
        }
        var rk = RatingKey(item.Id);
        var s = state switch { PlaybackState.Paused => "paused", PlaybackState.Stopped => "stopped", _ => "playing" };
        var url = string.Create(CultureInfo.InvariantCulture,
            $"{b}/:/timeline?ratingKey={rk}&key=%2Flibrary%2Fmetadata%2F{rk}&state={s}&time={(long)(position * 1000)}&duration={(long)((duration ?? 0) * 1000)}");
        Fire(url, $"timeline {s}");
        if (state == PlaybackState.Stopped && Lightcone.Playback.ResumePolicy.IsWatched(position, duration))
        {
            Fire($"{b}/:/scrobble?identifier=com.plexapp.plugins.library&key={rk}", "scrobble");
        }
    }

    /// <summary>Plex keeps user ratings out of 10: one star is 2.</summary>
    public async Task RateAsync(MediaItem item, int stars, CancellationToken ct = default)
    {
        if (Base is not { } b)
        {
            return;
        }
        var url = string.Create(CultureInfo.InvariantCulture,
            $"{b}/:/rate?key={RatingKey(item.Id)}&identifier=com.plexapp.plugins.library&rating={(stars <= 0 ? -1 : stars * 2)}");
        try
        {
            await _client.SendAsync(HttpMethod.Put, url, _entry.AccessToken, ct);
            AppLog.Info($"plex {Name}: rated {item.Id} {stars}/5");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or PlexAuthException)
        {
            AppLog.Warn($"plex {Name}: rating not sent: {e.Message}");
        }
    }

    public void OnWatched(MediaItem item, bool watched)
    {
        if (Base is not { } b)
        {
            return;
        }
        lock (_gate)
        {
            _state[item.Id] = new PlexState(null, watched, DateTime.UtcNow);
        }
        var rk = RatingKey(item.Id);
        Fire($"{b}/:/{(watched ? "scrobble" : "unscrobble")}?identifier=com.plexapp.plugins.library&key={rk}", watched ? "scrobble" : "unscrobble");
        SaveCache();
    }

    private Task _reports = Task.CompletedTask;

    /// <summary>Sends a report in the background, one after another so the server sees them in order.</summary>
    private void Fire(string url, string what)
    {
        lock (_gate)
        {
            _reports = _reports.ContinueWith(async _ =>
            {
                try
                {
                    await _client.SendAsync(HttpMethod.Get, url, _entry.AccessToken);
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or PlexAuthException)
                {
                    AppLog.Warn($"plex {Name}: {what} not sent: {e.Message}");
                }
            }, TaskScheduler.Default).Unwrap();
        }
    }

    // ---- markers ----

    public async Task PrepareAsync(MediaItem item, CancellationToken ct = default)
    {
        if (Base is not { } b || item.Kind != MediaKind.Episode && item.Kind != MediaKind.Movie)
        {
            return;
        }
        try
        {
            using var doc = await _client.GetJsonAsync($"{b}/library/metadata/{RatingKey(item.Id)}?includeMarkers=1", _entry.AccessToken, ct, TimeSpan.FromSeconds(10));
            var meta = Metadata(doc.RootElement).ToList();
            var markers = meta.Select(ParseMarkers).FirstOrDefault() ?? [];
            var part = meta.Select(PreviewPart).FirstOrDefault(p => p != null);
            lock (_gate)
            {
                _markers[item.Id] = markers;
                if (part != null && !_previews.ContainsKey(item.Id))
                {
                    var token = _entry.AccessToken;
                    _previews[item.Id] = new BifPreview(c => _client.GetBytesAsync($"{b}/library/parts/{part}/indexes/sd", token, c));
                }
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or PlexAuthException)
        {
            AppLog.Warn($"plex {Name}: no markers for {item.Id}: {e.Message}");
        }
    }

    public SeekPreview? PreviewOf(string itemId)
    {
        lock (_gate)
        {
            return _previews.GetValueOrDefault(itemId);
        }
    }

    /// <summary>The part id of a video whose seek thumbnails the server made ("indexes": "sd"), else null.</summary>
    internal static string? PreviewPart(JsonElement m) =>
        m.TryGetProperty("Media", out var media) && media.ValueKind == JsonValueKind.Array
            ? media.EnumerateArray().SelectMany(x => x.TryGetProperty("Part", out var parts) && parts.ValueKind == JsonValueKind.Array ? parts.EnumerateArray() : [])
                .Where(p => (PlexClient.Str(p, "indexes") ?? "").Split(',').Contains("sd")).Select(p => PlexClient.Str(p, "id")).FirstOrDefault(id => id != null)
            : null;

    // ---- cast, crew and extras ----

    public async Task<ItemDetails?> DetailsAsync(MediaItem item, CancellationToken ct = default)
    {
        if (Base is not { } b || item.Kind is not (MediaKind.Movie or MediaKind.Show or MediaKind.Episode) || !item.Id.StartsWith(Id + ":", StringComparison.Ordinal))
        {
            return null;
        }
        lock (_gate)
        {
            if (_details.TryGetValue(item.Id, out var cached))
            {
                return cached;
            }
        }
        using var doc = await _client.GetJsonAsync($"{b}/library/metadata/{RatingKey(item.Id)}?includeExtras=1", _entry.AccessToken, ct, TimeSpan.FromSeconds(15));
        var details = Metadata(doc.RootElement).Select(m => ParseDetails(m, b, _entry.AccessToken)).FirstOrDefault() ?? new ItemDetails([], []);
        lock (_gate)
        {
            _details[item.Id] = details;
        }
        return details;
    }

    internal ItemDetails ParseDetails(JsonElement m, string uri, string token)
    {
        var people = new List<Person>();
        foreach (var (field, job, filter) in new[] { ("Role", Person.Actor, "actor"), ("Director", Person.Director, "director"), ("Writer", Person.Writer, "writer") })
        {
            if (!m.TryGetProperty(field, out var arr) || arr.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            foreach (var p in arr.EnumerateArray().Take(job == Person.Actor ? 30 : 4))
            {
                if (PlexClient.Str(p, "tag") is not { } name)
                {
                    continue;
                }
                var thumb = PlexClient.Str(p, "thumb");
                var key = PlexClient.Str(p, "id") is { } tagId ? $"{filter}:{tagId}" : $"{filter}:name:{name}";
                people.Add(new Person(name, job == Person.Actor ? PlexClient.Str(p, "role") : null, job,
                    thumb == null ? null : PhotoUrl(uri, token, thumb, 300, 300), Id, key));
            }
        }
        var extras = new List<Extra>();
        if (m.TryGetProperty("Extras", out var ex) && ex.TryGetProperty("Metadata", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var x in list.EnumerateArray())
            {
                if (FirstPart(x) is not { } part || PlexClient.Str(x, "title") is not { } title)
                {
                    continue;
                }
                var kind = ItemDetails.ExtraKind(PlexClient.Str(x, "subtype") ?? (PlexClient.Num(x, "extraType") == 1 ? "trailer" : null));
                var play = part.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? part : $"{uri}{part}?X-Plex-Token={Uri.EscapeDataString(token)}";
                var thumb = PlexClient.Str(x, "thumb");
                extras.Add(new Extra(title, kind, PlexClient.Num(x, "duration") is { } d ? d / 1000 : null, play,
                    thumb == null ? null : PhotoUrl(uri, token, thumb, 640, 360)));
            }
        }
        // Trailers first, then the rest in the server's order.
        return new ItemDetails(people, extras.OrderBy(e => e.IsTrailer ? 0 : 1).ToList());
    }

    public bool Remote => Base is { } b && (_entry.Connections.FirstOrDefault(c => c.Uri == b) is { } c ? !c.Local || c.Relay : !Lightcone.Playback.QualityPolicy.IsLocal(b));

    /// <summary>Plex's universal transcoder: HLS (streaming) or one MP4 file (downloads), H.264 + AAC.</summary>
    internal string? TranscodeUrl(MediaItem item, Lightcone.Playback.Quality q, bool download)
    {
        if (Base is not { } b || q.Original || item.Kind is not (MediaKind.Movie or MediaKind.Episode) || !item.Id.StartsWith(Id + ":", StringComparison.Ordinal))
        {
            return null;
        }
        var session = Guid.NewGuid().ToString("N");
        var query = new List<(string, string)>
        {
            ("path", $"/library/metadata/{RatingKey(item.Id)}"), ("mediaIndex", "0"), ("partIndex", "0"),
            ("protocol", download ? "http" : "hls"), ("fastSeek", "1"), ("directPlay", "0"), ("directStream", "1"),
            ("directStreamAudio", "1"), ("videoQuality", "100"), ("maxVideoBitrate", q.Kbps.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("videoResolution", $"{q.Width}x{q.Height}"), ("subtitles", download ? "burn" : "auto"), ("copyts", "1"),
            ("session", session), ("X-Plex-Session-Identifier", session), ("X-Plex-Client-Identifier", _client.ClientId),
            ("X-Plex-Product", "Lightcone"), ("X-Plex-Platform", "Generic"),
            ("X-Plex-Client-Profile-Extra", "add-transcode-target(type=videoProfile&context=streaming&protocol=hls&container=mpegts&videoCodec=h264&audioCodec=aac,mp3)+add-transcode-target(type=videoProfile&context=static&protocol=http&container=mp4&videoCodec=h264&audioCodec=aac)"),
            ("X-Plex-Token", _entry.AccessToken),
        };
        var file = download ? "start.mp4" : "start.m3u8";
        return $"{b}/video/:/transcode/universal/{file}?" + string.Join("&", query.Select(x => $"{x.Item1}={Uri.EscapeDataString(x.Item2)}"));
    }

    public string? StreamUrl(MediaItem item, Lightcone.Playback.Quality quality) => TranscodeUrl(item, quality, download: false);

    /// <summary>Plex's converter plays the track that's selected on the file, so select the wanted one first (as Plex's own apps do).</summary>
    public async Task<string?> StreamUrlAsync(MediaItem item, Lightcone.Playback.Quality quality, int? audio, CancellationToken ct = default)
    {
        if (StreamUrl(item, quality) is not { } url || audio is not { } index || Base is not { } b)
        {
            return StreamUrl(item, quality);
        }
        try
        {
            using var doc = await _client.GetJsonAsync($"{b}/library/metadata/{RatingKey(item.Id)}", _entry.AccessToken, ct, TimeSpan.FromSeconds(15));
            if (AudioToSelect(doc.RootElement, index) is { } pick)
            {
                await _client.SendAsync(HttpMethod.Put, $"{b}/library/parts/{pick.Part}?audioStreamID={pick.Stream}", _entry.AccessToken, ct);
            }
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or PlexAuthException || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            AppLog.Warn($"plex: couldn't select audio stream {index} for {item.Id}: {e.Message}");
        }
        return url;
    }

    /// <summary>The part and stream ids to select for the file's stream number <paramref name="index"/>; null when it's selected already or not there.</summary>
    internal static (long Part, long Stream)? AudioToSelect(JsonElement root, int index)
    {
        // The converter is asked for the first part of the first version.
        var part = Metadata(root).SelectMany(m => Arr(m, "Media")).Take(1).SelectMany(m => Arr(m, "Part")).FirstOrDefault();
        if (part.ValueKind != JsonValueKind.Object || PlexClient.Num(part, "id") is not { } partId)
        {
            return null;
        }
        var s = Arr(part, "Stream").FirstOrDefault(x => PlexClient.Num(x, "streamType") == 2 && PlexClient.Num(x, "index") == index);
        var selected = s.ValueKind == JsonValueKind.Object && s.TryGetProperty("selected", out var v) && (v.ValueKind == JsonValueKind.True || v.ToString() == "1");
        return s.ValueKind == JsonValueKind.Object && !selected && PlexClient.Num(s, "id") is { } id ? ((long)partId, (long)id) : null;
    }

    public string? DownloadUrl(MediaItem item, Lightcone.Playback.Quality quality) =>
        quality.Original ? item.PlayUrl is { } u ? u + "&download=1" : null : TranscodeUrl(item, quality, download: true);

    // ---- subtitle search (Plex's own OpenSubtitles integration) ----

    public bool CanSearchSubtitles(MediaItem item) => Base != null && item.Kind is MediaKind.Movie or MediaKind.Episode && item.Id.StartsWith(Id + ":", StringComparison.Ordinal);

    public async Task<IReadOnlyList<SubtitleResult>> SearchSubtitlesAsync(MediaItem item, string language, CancellationToken ct = default)
    {
        if (!CanSearchSubtitles(item) || Base is not { } b)
        {
            return [];
        }
        using var doc = await _client.GetJsonAsync($"{b}/library/metadata/{RatingKey(item.Id)}/subtitles?language={Uri.EscapeDataString(language)}&hearingImpaired=0&forced=0",
            _entry.AccessToken, ct, TimeSpan.FromSeconds(30));
        return ParseSubtitleSearch(doc.RootElement, language);
    }

    internal static IReadOnlyList<SubtitleResult> ParseSubtitleSearch(JsonElement root, string language) =>
        Children(root, "Stream").Select(s => PlexClient.Str(s, "key") is { } key
                ? new SubtitleResult(key, PlexClient.Str(s, "title") ?? PlexClient.Str(s, "displayTitle") ?? "Subtitle", PlexClient.Str(s, "providerTitle") ?? "OpenSubtitles",
                    PlexClient.Str(s, "languageCode") ?? language, PlexClient.Num(s, "score"), PlexClient.Str(s, "hearingImpaired") is "1" or "true")
                : null)
            .OfType<SubtitleResult>().OrderByDescending(r => r.Score ?? 0).ToList();

    /// <summary>How long to wait for the server to finish downloading a picked subtitle, and how often to look.</summary>
    internal static TimeSpan SubtitleWait = TimeSpan.FromSeconds(30);
    internal static TimeSpan SubtitlePoll = TimeSpan.FromSeconds(1);

    public async Task<string?> FetchSubtitleAsync(MediaItem item, SubtitleResult result, CancellationToken ct = default)
    {
        if (!CanSearchSubtitles(item) || Base is not { } b)
        {
            throw new SubtitleException($"{Name} isn't reachable right now.");
        }
        var rk = RatingKey(item.Id);
        try
        {
            // Plex keeps a picked subtitle as a new sidecar stream on the part. Picking it is
            // asynchronous: the PUT returns before the server has fetched it from OpenSubtitles, so
            // note the streams there now and wait for a new one to show up.
            var before = await SubtitleStreamsAsync(b, rk, ct);
            var known = before.Select(s => s.Id).ToHashSet();
            await _client.SendAsync(HttpMethod.Put, $"{b}/library/metadata/{rk}/subtitles?key={Uri.EscapeDataString(result.Id)}", _entry.AccessToken, ct);
            var until = DateTime.UtcNow + SubtitleWait;
            (long Id, string Key, string? Title, string? Codec) stream = default;
            while (stream == default)
            {
                await Task.Delay(SubtitlePoll, ct);
                var now = await SubtitleStreamsAsync(b, rk, ct);
                stream = now.Where(s => !known.Contains(s.Id)).OrderByDescending(s => s.Id).FirstOrDefault();
                if (stream == default && DateTime.UtcNow > until)
                {
                    // Picked before: Plex may keep the stream it already has instead of adding one.
                    stream = now.FirstOrDefault(s => s.Title == result.Title);
                    if (stream == default)
                    {
                        throw new SubtitleException($"{Name} didn't finish downloading that subtitle. OpenSubtitles may be out of downloads for today, or the file is gone. Try another one.");
                    }
                }
            }
            AppLog.Info($"plex subtitle for {item.Id}: stream {stream.Id} ({stream.Codec ?? "?"})");
            var data = await _client.GetBytesAsync($"{b}{stream.Key}", _entry.AccessToken, ct);
            return SubtitleFiles.Save(data, $"{item.Id}|{stream.Id}", stream.Codec is { } c ? "sub." + c : null);
        }
        catch (HttpRequestException e)
        {
            throw SubtitleException.FromHttp(e, Name, "get that subtitle");
        }
        catch (PlexAuthException e)
        {
            throw new SubtitleException($"{Name} says you're signed out. Sign in to Plex again in Sources.", e);
        }
    }

    /// <summary>The item's sidecar subtitle streams (the ones with a file to fetch).</summary>
    private async Task<List<(long Id, string Key, string? Title, string? Codec)>> SubtitleStreamsAsync(string b, string rk, CancellationToken ct)
    {
        using var doc = await _client.GetJsonAsync($"{b}/library/metadata/{rk}", _entry.AccessToken, ct, TimeSpan.FromSeconds(15));
        return ParseSubtitleStreams(doc.RootElement);
    }

    internal static List<(long Id, string Key, string? Title, string? Codec)> ParseSubtitleStreams(JsonElement root) =>
        Metadata(root).SelectMany(m => Arr(m, "Media")).SelectMany(m => Arr(m, "Part")).SelectMany(p => Arr(p, "Stream"))
            .Where(s => PlexClient.Num(s, "streamType") == 3 && PlexClient.Str(s, "key") is not null && PlexClient.Num(s, "id") is not null)
            .Select(s => ((long)PlexClient.Num(s, "id")!.Value, PlexClient.Str(s, "key")!, PlexClient.Str(s, "title"), PlexClient.Str(s, "codec")))
            .ToList();

    public async Task<TrackLanguages?> LanguagesAsync(MediaItem item, CancellationToken ct = default)
    {
        if (Base is not { } b)
        {
            return null;
        }
        using var doc = await _client.GetJsonAsync($"{b}/library/metadata/{item.Id[(Id.Length + 1)..]}", _entry.AccessToken, ct, TimeSpan.FromSeconds(15));
        return TrackLanguages.Of(Metadata(doc.RootElement).SelectMany(m => Arr(m, "Media")).SelectMany(m => Arr(m, "Part")).SelectMany(p => Arr(p, "Stream"))
            .Where(s => PlexClient.Num(s, "streamType") is 2 or 3).Select(s => (PlexClient.Num(s, "streamType") == 2, PlexClient.Str(s, "languageCode"))));
    }

    public async Task<IReadOnlyList<string>> SimilarAsync(MediaItem item, CancellationToken ct = default)
    {
        if (Base is not { } b || item.Kind is not (MediaKind.Movie or MediaKind.Show) || !item.Id.StartsWith(Id + ":", StringComparison.Ordinal))
        {
            return [];
        }
        using var doc = await _client.GetJsonAsync($"{b}/library/metadata/{RatingKey(item.Id)}/similar?count=30", _entry.AccessToken, ct, TimeSpan.FromSeconds(15));
        return Metadata(doc.RootElement).Select(x => PlexClient.Str(x, "ratingKey")).OfType<string>().Select(rk => $"{Id}:{rk}").ToList();
    }

    public bool CanCast => true;

    private int _commandId;

    /// <summary>Plex apps that take Plex Companion commands: the account's players on plex.tv, and ones the server sees on the network.</summary>
    public async Task<IReadOnlyList<CastTarget>> CastTargetsAsync(CancellationToken ct = default)
    {
        var found = new List<CastTarget>();
        try
        {
            using var doc = await _client.GetJsonAsync($"{PlexClient.PlexTv}/api/v2/resources?includeHttps=1&includeRelay=0", _entry.AccessToken, ct, TimeSpan.FromSeconds(10));
            found.AddRange(ParsePlayers(doc.RootElement, Id, _client.ClientId));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or PlexAuthException)
        {
            AppLog.Info($"plex players from plex.tv: {e.Message}");
        }
        if (Base is { } b)
        {
            try
            {
                using var doc = await _client.GetJsonAsync($"{b}/clients", _entry.AccessToken, ct, TimeSpan.FromSeconds(8));
                found.AddRange(ParseClients(doc.RootElement, Id, _client.ClientId));
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or PlexAuthException)
            {
                AppLog.Info($"plex clients on {Name}: {e.Message}");
            }
        }
        // The same player can turn up in both lists: keep the one with an address.
        return found.GroupBy(t => t.Id).Select(g => g.OrderBy(t => t.Uri == null).First()).ToList();
    }

    internal static IEnumerable<CastTarget> ParsePlayers(JsonElement root, string sourceId, string ownId)
    {
        if (root.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }
        foreach (var r in root.EnumerateArray())
        {
            var provides = (PlexClient.Str(r, "provides") ?? "").Split(',');
            if (!provides.Contains("player") || PlexClient.Str(r, "clientIdentifier") is not { } id || id == ownId)
            {
                continue;
            }
            string? uri = null;
            if (r.TryGetProperty("connections", out var cs) && cs.ValueKind == JsonValueKind.Array)
            {
                uri = cs.EnumerateArray().OrderBy(c => PlexClient.Bool(c, "local") ? 0 : 1)
                    .Select(c => PlexClient.Str(c, "uri")).FirstOrDefault(u => u != null)?.TrimEnd('/');
            }
            yield return new CastTarget(sourceId, id, PlexClient.Str(r, "name") ?? "Plex player", PlexClient.Str(r, "product") ?? "Plex", uri);
        }
    }

    internal static IEnumerable<CastTarget> ParseClients(JsonElement root, string sourceId, string ownId)
    {
        foreach (var c in Children(root, "Server"))
        {
            if (PlexClient.Str(c, "machineIdentifier") is not { } id || id == ownId)
            {
                continue;
            }
            var host = PlexClient.Str(c, "address") ?? PlexClient.Str(c, "host");
            var port = PlexClient.Num(c, "port");
            var uri = host != null && port is { } p ? string.Create(CultureInfo.InvariantCulture, $"http://{host}:{(int)p}") : null;
            yield return new CastTarget(sourceId, id, PlexClient.Str(c, "name") ?? "Plex player", PlexClient.Str(c, "product") ?? "Plex", uri);
        }
    }

    public async Task CastAsync(CastTarget target, MediaItem item, double position, CancellationToken ct = default)
    {
        if (Base is not { } b)
        {
            throw new IOException("the server isn't reachable");
        }
        var server = new Uri(b);
        var key = $"/library/metadata/{RatingKey(item.Id)}";
        var query = string.Create(CultureInfo.InvariantCulture,
            $"key={Uri.EscapeDataString(key)}&containerKey={Uri.EscapeDataString(key)}&offset={(long)(Math.Max(0, position) * 1000)}" +
            $"&machineIdentifier={_entry.MachineId}&address={Uri.EscapeDataString(server.Host)}&port={server.Port}&protocol={server.Scheme}" +
            $"&token={Uri.EscapeDataString(_entry.AccessToken)}&type=video");
        await PlayerCommandAsync(target, "playback/playMedia", query, ct);
    }

    public Task CastControlAsync(CastTarget target, CastCommand command, CancellationToken ct = default)
    {
        var verb = command switch
        {
            CastCommand.PlayPause => "playback/play",  // Companion has no toggle: play also resumes
            CastCommand.Pause => "playback/pause",
            CastCommand.Play => "playback/play",
            CastCommand.Stop => "playback/stop",
            CastCommand.SkipBack => "playback/stepBack",
            CastCommand.SkipForward => "playback/stepForward",
            CastCommand.Next => "playback/skipNext",
            _ => "playback/skipPrevious",
        };
        return PlayerCommandAsync(target, verb, "type=video", ct);
    }

    /// <summary>Sends to the player's own address first, then through the server (which relays to players signed in to it).</summary>
    private async Task PlayerCommandAsync(CastTarget target, string verb, string query, CancellationToken ct)
    {
        var id = Interlocked.Increment(ref _commandId);
        var path = $"/player/{verb}?{query}&commandID={id}";
        var tries = new[] { target.Uri, Base }.OfType<string>().Distinct().ToList();
        Exception? last = null;
        foreach (var at in tries)
        {
            try
            {
                await _client.SendToPlayerAsync(at + path, _entry.AccessToken, target.Id, ct);
                return;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                last = e;
            }
        }
        throw new HttpRequestException($"{target.Name} didn't answer" + (last != null ? $" ({last.Message})" : ""), last);
    }

    public async Task<IReadOnlyList<string>> TitlesWithAsync(Person person, CancellationToken ct = default)
    {
        if (Base is not { } b || person.SourceId != Id)
        {
            return [];
        }
        var colon = person.Key.IndexOf(':');
        var (filter, value) = (person.Key[..colon], person.Key[(colon + 1)..]);
        if (value.StartsWith("name:", StringComparison.Ordinal))
        {
            return [];
        }
        List<(string Key, string Type)> sections;
        lock (_gate)
        {
            sections = _sections.ToList();
        }
        var ids = new List<string>();
        foreach (var (key, type) in sections.Where(s => s.Type is "movie" or "show"))
        {
            var kind = type == "movie" ? 1 : 2;
            using var doc = await _client.GetJsonAsync($"{b}/library/sections/{key}/all?type={kind}&{filter}={Uri.EscapeDataString(value)}", _entry.AccessToken, ct, TimeSpan.FromSeconds(20));
            ids.AddRange(Metadata(doc.RootElement).Select(x => PlexClient.Str(x, "ratingKey")).OfType<string>().Select(rk => $"{Id}:{rk}"));
        }
        return ids;
    }

    internal static IReadOnlyList<Marker> ParseMarkers(JsonElement m)
    {
        var list = new List<Marker>();
        if (m.TryGetProperty("Marker", out var ms) && ms.ValueKind == JsonValueKind.Array)
        {
            foreach (var x in ms.EnumerateArray())
            {
                var kind = PlexClient.Str(x, "type");
                if (kind is not (Marker.Intro or Marker.Credits) || PlexClient.Num(x, "startTimeOffset") is not { } s || PlexClient.Num(x, "endTimeOffset") is not { } e || e <= s)
                {
                    continue;
                }
                list.Add(new Marker(kind, s / 1000, e / 1000, x.TryGetProperty("final", out var f) && f.ValueKind == JsonValueKind.True));
            }
        }
        return list;
    }

    // ---- refresh ----

    /// <summary>
    /// Reaches the server (last working address first), then reads every movie, show and music
    /// library. Runs on the thread pool: a large library's parsing never lands on the UI thread.
    /// </summary>
    public Task RefreshAsync(CancellationToken ct = default) => Task.Run(() => RefreshCoreAsync(ct), CancellationToken.None);

    /// <summary>Titles per request when reading a library: big libraries come in pages, not one huge answer.</summary>
    internal const int PageSize = 2000;

    private async Task RefreshCoreAsync(CancellationToken ct)
    {
        try
        {
            var uri = await ReachAsync(ct);
            if (uri == null)
            {
                Online = false;
                Status = Items.Count > 0 ? "Offline, showing what was saved" : "Can't reach this server";
                Changed?.Invoke();
                return;
            }
            var (items, state) = await FetchAsync(uri, ct);
            var collections = await FetchCollectionsAsync(uri, ct);
            lock (_gate)
            {
                _items = items;
                _state = state;
                _serverCollections = collections ?? _serverCollections;
            }
            Online = true;
            Status = "Connected";
            SaveCache();
            AppLog.Info($"plex {Name}: {items.Count} items via {(Uri.TryCreate(uri, UriKind.Absolute, out var u) ? u.Host : "?")}");
        }
        catch (PlexAuthException e)
        {
            Online = false;
            Status = e.Message;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            Online = false;
            Status = Items.Count > 0 ? "Offline, showing what was saved" : $"Couldn't load: {e.Message}";
            AppLog.Warn($"plex {Name}: refresh failed: {e.Message}");
        }
        Changed?.Invoke();
    }

    private async Task<string?> ReachAsync(CancellationToken ct)
    {
        if (_entry.LastUri is { } last)
        {
            try
            {
                using var _ = await _client.GetJsonAsync($"{last}/identity", _entry.AccessToken, ct, TimeSpan.FromSeconds(4));
                return last;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
            {
                // Moved networks: try every address again.
            }
        }
        var uri = await _client.ReachAsync(new PlexServer(_entry.MachineId, _entry.Name, _entry.AccessToken, true, _entry.Connections), ct);
        if (uri != null && uri != _entry.LastUri)
        {
            _entry = _entry with { LastUri = uri };
            EntryChanged?.Invoke(_entry);
        }
        return uri;
    }

    private async Task<(IReadOnlyList<MediaItem>, Dictionary<string, PlexState>)> FetchAsync(string uri, CancellationToken ct)
    {
        var token = _entry.AccessToken;
        var items = new List<MediaItem>();
        var state = new Dictionary<string, PlexState>();
        using var sections = await _client.GetJsonAsync($"{uri}/library/sections", token, ct);
        var found = new List<(string, string)>();
        foreach (var d in Directories(sections.RootElement))
        {
            var key = PlexClient.Str(d, "key");
            var type = PlexClient.Str(d, "type");
            if (key != null && type != null)
            {
                found.Add((key, type));
            }
            // Plex list types: 1 movie, 2 show, 4 episode, 9 album, 10 track.
            int[] kinds = type switch { "movie" => [1], "show" => [2, 4], "artist" => [9, 10], _ => [] };
            foreach (var k in kinds)
            {
                for (var start = 0; ; start += PageSize)
                {
                    using var list = await _client.GetJsonAsync(
                        $"{uri}/library/sections/{key}/all?type={k}&includeGuids=1&X-Plex-Container-Start={start}&X-Plex-Container-Size={PageSize}",
                        token, ct, TimeSpan.FromMinutes(2));
                    var n = 0;
                    foreach (var m in Metadata(list.RootElement))
                    {
                        n++;
                        if (Map(m, uri, token) is { } item)
                        {
                            items.Add(item);
                            state[item.Id] = StateOf(m);
                        }
                    }
                    if (!MorePages(list.RootElement, start, n))
                    {
                        break;
                    }
                }
            }
        }
        lock (_gate)
        {
            _sections = found;
        }
        return (items, state);
    }

    /// <summary>
    /// The movie and show libraries' collections (their own poster, summary and sort order). Titles
    /// already name the plain collections they're in; smart collections and ones in a custom order
    /// also have their titles fetched. Null when they couldn't be read (the old ones are kept).
    /// </summary>
    private async Task<IReadOnlyList<ServerCollection>?> FetchCollectionsAsync(string uri, CancellationToken ct)
    {
        var token = _entry.AccessToken;
        List<(string Key, string Type)> sections;
        lock (_gate)
        {
            sections = _sections.Where(s => s.Type is "movie" or "show").ToList();
        }
        var result = new List<ServerCollection>();
        try
        {
            foreach (var (key, _) in sections)
            {
                using var doc = await _client.GetJsonAsync($"{uri}/library/sections/{key}/collections", token, ct, TimeSpan.FromSeconds(30));
                var fetched = 0;
                foreach (var c in Metadata(doc.RootElement))
                {
                    if (ParseCollection(c, uri, token) is not { } sc)
                    {
                        continue;
                    }
                    // Members only where the tags can't tell (bounded, so a server with hundreds of
                    // smart collections doesn't stall the refresh).
                    if ((sc.Smart || sc.Order == CollectionOrder.Custom) && PlexClient.Str(c, "ratingKey") is { } rk && fetched < 60)
                    {
                        fetched++;
                        try
                        {
                            using var kids = await _client.GetJsonAsync($"{uri}/library/collections/{rk}/children", token, ct, TimeSpan.FromSeconds(20));
                            sc = sc with
                            {
                                Members = Metadata(kids.RootElement).Select(x => PlexClient.Str(x, "ratingKey")).OfType<string>().Select(k => $"{Id}:{k}").ToList(),
                            };
                        }
                        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
                        {
                            AppLog.Info($"plex {Name}: titles of collection {sc.Title}: {e.Message}");
                        }
                    }
                    result.Add(sc);
                }
            }
            return result;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
        {
            AppLog.Warn($"plex {Name}: collections not loaded: {e.Message}");
            return null;
        }
    }

    /// <summary>A collection entry from /library/sections/N/collections.</summary>
    internal static ServerCollection? ParseCollection(JsonElement c, string uri, string token)
    {
        if (PlexClient.Str(c, "title") is not { Length: > 0 } title)
        {
            return null;
        }
        var order = PlexClient.Str(c, "collectionSort") switch
        {
            "1" => CollectionOrder.Title,
            "2" => CollectionOrder.Custom,
            _ => CollectionOrder.Release,
        };
        var thumb = PlexClient.Str(c, "thumb");
        return new ServerCollection(title, PlexClient.Str(c, "summary") is { Length: > 0 } sum ? sum : null,
            thumb == null ? null : PhotoUrl(uri, token, thumb, 400, 600), order, PlexClient.Bool(c, "smart"), null);
    }

    /// <summary>
    /// Whether another page follows one of <paramref name="n"/> titles from <paramref name="start"/>:
    /// a full page short of the total. (A server that ignores paging sends everything at once,
    /// more than a page: that's the lot.)
    /// </summary>
    internal static bool MorePages(JsonElement root, int start, int n)
    {
        if (n != PageSize)
        {
            return false;
        }
        var total = root.TryGetProperty("MediaContainer", out var mc) ? PlexClient.Num(mc, "totalSize") : null;
        return total == null || start + n < total;
    }

    internal static IEnumerable<JsonElement> Directories(JsonElement root) => Children(root, "Directory");

    internal static IEnumerable<JsonElement> Metadata(JsonElement root) => Children(root, "Metadata");

    /// <summary>An array property of an element itself (Media → Part → Stream).</summary>
    private static IEnumerable<JsonElement> Arr(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array ? arr.EnumerateArray() : [];

    private static IEnumerable<JsonElement> Children(JsonElement root, string name) =>
        root.TryGetProperty("MediaContainer", out var mc) && mc.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array
            ? arr.EnumerateArray()
            : [];

    internal static PlexState StateOf(JsonElement m)
    {
        var offset = PlexClient.Num(m, "viewOffset") is { } o ? o / 1000 : (double?)null;
        var watched = PlexClient.Num(m, "viewCount") is > 0 && offset == null;
        if (PlexClient.Str(m, "type") == "show")
        {
            watched = PlexClient.Num(m, "leafCount") is { } leaves && leaves > 0 && PlexClient.Num(m, "viewedLeafCount") == leaves;
        }
        var last = PlexClient.Num(m, "lastViewedAt") is { } t ? DateTimeOffset.FromUnixTimeSeconds((long)t).UtcDateTime : (DateTime?)null;
        return new PlexState(offset, watched, last);
    }

    /// <summary>A Plex metadata entry as a Lightcone item, or null for kinds Lightcone doesn't show.</summary>
    internal MediaItem? Map(JsonElement m, string uri, string token)
    {
        var rk = PlexClient.Str(m, "ratingKey");
        var title = PlexClient.Str(m, "title");
        if (rk == null || title == null)
        {
            return null;
        }
        var type = PlexClient.Str(m, "type");
        MediaKind? kind = type switch
        {
            "movie" => MediaKind.Movie,
            "show" => MediaKind.Show,
            "episode" => MediaKind.Episode,
            "album" => MediaKind.Album,
            "track" => MediaKind.Track,
            _ => null,
        };
        if (kind == null)
        {
            return null;
        }
        var year = PlexClient.Num(m, "year") is { } y ? (int)y : (int?)null;
        var genres = new List<string>();
        if (m.TryGetProperty("Genre", out var gs) && gs.ValueKind == JsonValueKind.Array)
        {
            genres.AddRange(gs.EnumerateArray().Select(g => PlexClient.Str(g, "tag")).OfType<string>().Take(4));
        }
        var collections = new List<string>();
        if (m.TryGetProperty("Collection", out var cs) && cs.ValueKind == JsonValueKind.Array)
        {
            collections.AddRange(cs.EnumerateArray().Select(c => PlexClient.Str(c, "tag")).OfType<string>());
        }
        var directors = new List<string>();
        if (m.TryGetProperty("Director", out var ds) && ds.ValueKind == JsonValueKind.Array)
        {
            directors.AddRange(ds.EnumerateArray().Select(d => PlexClient.Str(d, "tag")).OfType<string>().Take(3));
        }
        var countries = new List<string>();
        if (m.TryGetProperty("Country", out var cty) && cty.ValueKind == JsonValueKind.Array)
        {
            countries.AddRange(cty.EnumerateArray().Select(c => PlexClient.Str(c, "tag")).OfType<string>().Take(3));
        }
        var rating = PlexClient.Num(m, "audienceRating") ?? PlexClient.Num(m, "rating");
        var duration = PlexClient.Num(m, "duration") is { } ms ? ms / 1000 : (double?)null;
        var added = PlexClient.Num(m, "addedAt") is { } a ? DateTimeOffset.FromUnixTimeSeconds((long)a).UtcDateTime : DateTime.MinValue;
        string? parent = null, parentTitle = null, subtitle = null;
        int? index = PlexClient.Num(m, "index") is { } ix ? (int)ix : null;
        int? season = null;
        string? seasonTitle = null, seasonThumb = null;
        switch (kind)
        {
            case MediaKind.Movie:
                subtitle = string.Join(" · ", new[] { year?.ToString(CultureInfo.InvariantCulture), genres.FirstOrDefault() }.OfType<string>());
                break;
            case MediaKind.Show:
                subtitle = PlexClient.Num(m, "leafCount") is { } n ? $"{n:0} episode{(n == 1 ? "" : "s")}" : null;
                break;
            case MediaKind.Episode:
                parent = PlexClient.Str(m, "grandparentRatingKey") is { } g ? $"{Id}:{g}" : null;
                parentTitle = PlexClient.Str(m, "grandparentTitle");
                season = PlexClient.Num(m, "parentIndex") is { } si ? (int)si : null;
                seasonTitle = PlexClient.Str(m, "parentTitle");
                seasonThumb = PlexClient.Str(m, "parentThumb");
                subtitle = string.Join(" · ", new[] { parentTitle, season is { } s ? $"S{s}" : null, index is { } e ? $"E{e}" : null }.OfType<string>());
                break;
            case MediaKind.Album:
                parentTitle = PlexClient.Str(m, "parentTitle");
                subtitle = parentTitle;
                break;
            case MediaKind.Track:
                parent = PlexClient.Str(m, "parentRatingKey") is { } p ? $"{Id}:{p}" : null;
                parentTitle = PlexClient.Str(m, "grandparentTitle");
                subtitle = PlexClient.Str(m, "originalTitle") ?? parentTitle;
                break;
        }
        string? play = null;
        if (kind is MediaKind.Movie or MediaKind.Episode or MediaKind.Track && FirstPart(m) is { } part)
        {
            play = $"{uri}{part}?X-Plex-Token={Uri.EscapeDataString(token)}";
        }
        var thumb = kind == MediaKind.Episode ? PlexClient.Str(m, "thumb") ?? PlexClient.Str(m, "grandparentThumb") : PlexClient.Str(m, "thumb");
        if (kind == MediaKind.Track)
        {
            thumb = PlexClient.Str(m, "parentThumb") ?? thumb;
        }
        var (w, h) = kind switch { MediaKind.Episode => (640, 360), MediaKind.Album or MediaKind.Track => (500, 500), _ => (400, 600) };
        return new MediaItem
        {
            Id = $"{Id}:{rk}",
            Title = title,
            Kind = kind.Value,
            Subtitle = subtitle is { Length: > 0 } ? subtitle : null,
            Year = year,
            Overview = PlexClient.Str(m, "summary") is { Length: > 0 } sum ? sum : null,
            Genres = genres,
            Duration = duration,
            Added = added,
            Aired = PlexClient.Str(m, "originallyAvailableAt") is { } oa && DateTime.TryParse(oa, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var premiere) ? premiere.Date : null,
            SourceId = Id,
            SourceName = Name,
            PlayUrl = play,
            PosterUrl = thumb == null ? null : PhotoUrl(uri, token, thumb, w, h),
            ParentId = parent,
            ParentTitle = parentTitle,
            Index = index,
            Season = season,
            SeasonTitle = seasonTitle is { Length: > 0 } ? seasonTitle : null,
            SeasonPosterUrl = seasonThumb == null ? null : PhotoUrl(uri, token, seasonThumb, 400, 600),
            Guid = PlexClient.Str(m, "guid"),
            TmdbId = ExternalId(m, "tmdb"),
            ImdbId = ExternalId(m, "imdb"),
            TvdbId = ExternalId(m, "tvdb"),
            Collections = collections,
            Directors = directors,
            Countries = countries,
            ContentRating = PlexClient.Str(m, "contentRating") is { Length: > 0 } cr ? cr : null,
            Rating = rating is > 0 and <= 10 ? Math.Round(rating.Value, 1) : null,
        };
    }

    /// <summary>A movie's or show's id at TMDB, IMDb or TVDB: the "Guid" list ("tmdb://603"), or an old agent's guid.</summary>
    internal static string? ExternalId(JsonElement m, string site)
    {
        if (PlexClient.Str(m, "type") is not ("movie" or "show"))
        {
            return null;
        }
        if (m.TryGetProperty("Guid", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var g in list.EnumerateArray())
            {
                if (PlexClient.Str(g, "id") is { } id && id.StartsWith(site + "://", StringComparison.OrdinalIgnoreCase) && id.Length > site.Length + 3)
                {
                    return id[(site.Length + 3)..];
                }
            }
        }
        var agent = site switch { "tmdb" => "themoviedb", "tvdb" => "thetvdb", _ => site };
        var prefix = $"com.plexapp.agents.{agent}://";
        if (PlexClient.Str(m, "guid") is { } old && old.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var id = old[prefix.Length..].Split('?', '/')[0];
            return id.Length > 0 ? id : null;
        }
        return null;
    }

    private static string? FirstPart(JsonElement m) =>
        m.TryGetProperty("Media", out var media) && media.ValueKind == JsonValueKind.Array && media.GetArrayLength() > 0 &&
        media[0].TryGetProperty("Part", out var parts) && parts.ValueKind == JsonValueKind.Array && parts.GetArrayLength() > 0
            ? PlexClient.Str(parts[0], "key")
            : null;

    /// <summary>Artwork scaled by the server (small downloads, cached by URL).</summary>
    public static string PhotoUrl(string uri, string token, string thumb, int w, int h) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{uri}/photo/:/transcode?width={w}&height={h}&minSize=1&upscale=1&url={Uri.EscapeDataString(thumb)}&X-Plex-Token={Uri.EscapeDataString(token)}");

    // ---- cache ----

    private sealed record CacheModel(List<MediaItem> Items, Dictionary<string, PlexState> State, List<ServerCollection>? Collections = null);

    private void LoadCache()
    {
        try
        {
            if (File.Exists(_cacheFile) && JsonSerializer.Deserialize<CacheModel>(File.ReadAllText(_cacheFile)) is { } c)
            {
                _items = c.Items;
                _state = c.State;
                _serverCollections = c.Collections ?? [];
                Status = "Offline, showing what was saved";
            }
        }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException)
        {
            AppLog.Warn($"plex {Name}: cache unreadable: {e.Message}");
        }
    }

    private void SaveCache()
    {
        try
        {
            CacheModel model;
            lock (_gate)
            {
                model = new CacheModel(_items.ToList(), new Dictionary<string, PlexState>(_state), _serverCollections.ToList());
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_cacheFile)!);
            var tmp = _cacheFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(model));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);  // play URLs carry the token
            }
            File.Move(tmp, _cacheFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"plex {Name}: couldn't save cache: {e.Message}");
        }
    }

    /// <summary>Deletes the cached items (on sign-out or removing the server).</summary>
    public void DeleteCache()
    {
        try
        {
            File.Delete(_cacheFile);
        }
        catch (IOException)
        {
        }
    }
}
