using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>What the companion keeps about the Jellyfin it runs (jellyfin.json, owner-only).</summary>
public sealed record JellyfinSecrets
{
    public string AdminUser { get; init; } = "lightcone-admin";
    public string AdminPassword { get; init; } = "";
    public string ApiKey { get; init; } = "";
    public string ServerId { get; init; } = "";

    /// <summary>The hardware acceleration last written to Jellyfin's encoding settings.</summary>
    public string? HwAccelApplied { get; init; }
}

/// <summary>
/// Lightcone Server's headless Jellyfin: sets it up on first start (its startup wizard, a hidden
/// admin, an API key, hardware transcoding) and wraps the admin API the web UI needs (users,
/// libraries, fixing matches, artwork, health). Jellyfin itself is stock and never forked; this is
/// HTTP only.
/// </summary>
public sealed class JellyfinAdmin
{
    private const string AuthPrefix = "MediaBrowser Client=\"Lightcone Server\", Device=\"companion\", DeviceId=\"lightcone-server\", Version=\"1\"";
    private readonly HttpClient _http;
    private readonly string _file;
    private readonly object _gate = new();
    private JellyfinSecrets _secrets;

    public JellyfinAdmin(string url, string dataDir, HttpClient http)
    {
        Url = url.TrimEnd('/');
        _http = http;
        _file = Path.Combine(dataDir, "jellyfin.json");
        _secrets = Load(_file);
        // "Use my Jellyfin": an API key given by environment wins.
        if (Environment.GetEnvironmentVariable("LIGHTCONE_JELLYFIN_API_KEY") is { Length: > 0 } key && key != _secrets.ApiKey)
        {
            Save(_secrets with { ApiKey = key });
        }
    }

    /// <summary>Jellyfin as the companion reaches it (inside the compose network: http://jellyfin:8096).</summary>
    public string Url { get; }

    /// <summary>"starting", "ready" or "error".</summary>
    public string State { get; private set; } = "starting";
    public string? Error { get; private set; }
    public string? Version { get; private set; }
    public string ServerId => _secrets.ServerId;
    public bool Ready => State == "ready";

    /// <summary>Fires once Jellyfin is set up and the API key works.</summary>
    public event Action? BecameReady;

    // ------------------------------------------------------------------ setup

    /// <summary>Waits for Jellyfin, runs its first-start setup when needed, then keeps the encoding settings in line.</summary>
    public async Task RunAsync(string metadataLanguage, string metadataCountry, string hwAccel, CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(2);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await EnsureAsync(metadataLanguage, metadataCountry, ct);
                await ApplyHwAccelAsync(hwAccel, ct);
                if (State != "ready")
                {
                    State = "ready";
                    Error = null;
                    AppLog.Info($"server: Jellyfin {Version} ready at {Url}");
                    BecameReady?.Invoke();
                }
                return;
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                // Anything while Jellyfin starts (refused, reset, half-sent replies, 503s): wait and try again.
                Error = e.Message;
                if (delay > TimeSpan.FromSeconds(10))
                {
                    State = "error";
                    AppLog.Warn($"server: Jellyfin not ready yet: {e.Message}");
                }
                await Task.Delay(delay, ct);
                delay = TimeSpan.FromSeconds(Math.Min(30, delay.TotalSeconds * 2));
            }
        }
    }

    private async Task EnsureAsync(string language, string country, CancellationToken ct)
    {
        using var info = await GetAsync("/System/Info/Public", ct, anonymous: true);
        var r = info.RootElement;
        Version = r.GetProperty("Version").GetString();
        var serverId = r.GetProperty("Id").GetString() ?? "";
        var wizardDone = r.TryGetProperty("StartupWizardCompleted", out var w) && w.GetBoolean();
        if (!wizardDone)
        {
            AppLog.Info("server: running Jellyfin's first-start setup");
            var password = AccountStore.NewSecret();
            await SendAnonAsync(HttpMethod.Post, "/Startup/Configuration", new { ServerName = "Lightcone", UICulture = "en-US", MetadataCountryCode = country, PreferredMetadataLanguage = language }, ct);
            // Jellyfin needs the GET before the first user can be renamed.
            using (await GetAsync("/Startup/User", ct, anonymous: true))
            {
            }
            await SendAnonAsync(HttpMethod.Post, "/Startup/User", new { Name = _secrets.AdminUser, Password = password }, ct);
            await SendAnonAsync(HttpMethod.Post, "/Startup/RemoteAccess", new { EnableRemoteAccess = true, EnableAutomaticPortMapping = false }, ct);
            await SendAnonAsync(HttpMethod.Post, "/Startup/Complete", null, ct);
            Save(_secrets with { AdminPassword = password, ApiKey = "" });
        }
        if (_secrets.ApiKey.Length > 0 && await KeyWorksAsync(ct))
        {
            if (_secrets.ServerId != serverId)
            {
                Save(_secrets with { ServerId = serverId });
            }
            return;
        }
        if (_secrets.AdminPassword.Length == 0)
        {
            throw new InvalidOperationException("This Jellyfin was set up before Lightcone Server. Set LIGHTCONE_JELLYFIN_API_KEY to an API key from it (Dashboard > API Keys).");
        }
        // Sign in as the hidden admin once and make the API key everything else uses.
        using var login = await SendJsonAsync(HttpMethod.Post, "/Users/AuthenticateByName", null, new { Username = _secrets.AdminUser, Pw = _secrets.AdminPassword }, ct)
            ?? throw new InvalidOperationException("Jellyfin didn't accept the admin sign-in.");
        var token = login.RootElement.GetProperty("AccessToken").GetString()!;
        using (await SendJsonAsync(HttpMethod.Post, "/Auth/Keys?app=" + Uri.EscapeDataString("Lightcone Server"), token, null, ct))
        {
        }
        using var keys = await GetAsync("/Auth/Keys", ct, token: token);
        var key = keys.RootElement.GetProperty("Items").EnumerateArray()
            .Where(k => k.GetProperty("AppName").GetString() == "Lightcone Server")
            .Select(k => k.GetProperty("AccessToken").GetString())
            .LastOrDefault() ?? throw new InvalidOperationException("Jellyfin didn't create the API key.");
        Save(_secrets with { ApiKey = key, ServerId = serverId });
        // Leave Jellyfin quiet: no UDP discovery, no UPnP.
        try
        {
            using var net = await GetAsync("/System/Configuration/network", ct);
            if (JsonNode.Parse(net.RootElement.GetRawText()) is JsonObject n)
            {
                n["EnableUPnP"] = false;
                n["AutoDiscovery"] = false;
                await SendRawAsync(HttpMethod.Post, "/System/Configuration/network", n.ToJsonString(), ct);
            }
        }
        catch (HttpRequestException e)
        {
            AppLog.Warn($"server: couldn't adjust Jellyfin's network settings: {e.Message}");
        }
        AppLog.Info("server: Jellyfin set up (admin + API key)");
    }

    /// <summary>Reads Jellyfin's transcoding settings, changes some and writes them all back.</summary>
    public async Task SetEncodingAsync(IReadOnlyDictionary<string, JsonNode?> changes, CancellationToken ct)
    {
        using var doc = await GetAsync("/System/Configuration/encoding", ct);
        var enc = JsonNode.Parse(doc.RootElement.GetRawText())!.AsObject();
        foreach (var (k, v) in changes)
        {
            enc[k] = v?.DeepClone();
        }
        await SendRawAsync(HttpMethod.Post, "/System/Configuration/encoding", enc.ToJsonString(), ct);
    }

    private async Task<bool> KeyWorksAsync(CancellationToken ct)
    {
        try
        {
            using var _ = await GetAsync("/System/Info", ct);
            return true;
        }
        catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return false;
        }
    }

    /// <summary>
    /// Writes Jellyfin's hardware transcoding: "qsv" (Intel Quick Sync), "vaapi" (Intel/AMD),
    /// "nvenc" (NVIDIA) or "none". The installer picks it after a test encode on the real GPU.
    /// </summary>
    public async Task ApplyHwAccelAsync(string hwAccel, CancellationToken ct, bool force = false)
    {
        hwAccel = hwAccel is "qsv" or "vaapi" or "nvenc" ? hwAccel : "none";
        if (!force && _secrets.HwAccelApplied == hwAccel)
        {
            return;
        }
        using var doc = await GetAsync("/System/Configuration/encoding", ct);
        if (JsonNode.Parse(doc.RootElement.GetRawText()) is not JsonObject enc)
        {
            return;
        }
        enc["HardwareAccelerationType"] = hwAccel;
        enc["EnableHardwareEncoding"] = hwAccel != "none";
        enc["VaapiDevice"] = "/dev/dri/renderD128";
        if (hwAccel == "qsv")
        {
            enc["QsvDevice"] = "/dev/dri/renderD128";
        }
        // Decode what every GPU of the last ~8 years handles; HEVC 10-bit is the big one for 4K HDR.
        enc["HardwareDecodingCodecs"] = hwAccel == "none" ? new JsonArray() : new JsonArray("h264", "hevc", "mpeg2video", "vc1", "vp9");
        enc["EnableDecodingColorDepth10Hevc"] = hwAccel != "none";
        enc["EnableDecodingColorDepth10Vp9"] = hwAccel != "none";
        enc["EnableTonemapping"] = hwAccel != "none";
        enc["AllowHevcEncoding"] = false;   // H.264 output plays everywhere; HEVC encode is opt-in later.
        await SendRawAsync(HttpMethod.Post, "/System/Configuration/encoding", enc.ToJsonString(), ct);
        Save(_secrets with { HwAccelApplied = hwAccel });
        AppLog.Info($"server: Jellyfin hardware transcoding set to {hwAccel}");
    }

    // ------------------------------------------------------------------ users

    /// <summary>Creates the Jellyfin user behind an account and returns its id.</summary>
    public async Task<string> CreateUserAsync(string name, string password, int? maxRating, IReadOnlyList<string>? libraries, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(HttpMethod.Post, "/Users/New", _secrets.ApiKey, new { Name = name, Password = password }, ct)
            ?? throw new InvalidOperationException("Jellyfin didn't create the user.");
        var id = doc.RootElement.GetProperty("Id").GetString()!;
        await SetPolicyAsync(id, maxRating, libraries, ct);
        return id;
    }

    /// <param name="libraries">The ids of the libraries the person sees, or null for all of them. Collections always come along: they only show titles the person may see.</param>
    public async Task SetPolicyAsync(string userId, int? maxRating, IReadOnlyList<string>? libraries, CancellationToken ct)
    {
        using var user = await GetAsync($"/Users/{userId}", ct);
        if (JsonNode.Parse(user.RootElement.GetProperty("Policy").GetRawText()) is not JsonObject p)
        {
            return;
        }
        p["IsAdministrator"] = false;
        p["IsHidden"] = true;
        p["EnableAllFolders"] = libraries == null;
        var folders = new JsonArray();
        if (libraries != null)
        {
            using var all = await GetAsync("/Library/VirtualFolders", ct);
            foreach (var l in all.RootElement.EnumerateArray())
            {
                if (l.TryGetProperty("ItemId", out var i) && i.GetString() is { Length: > 0 } id &&
                    (libraries.Contains(id) || l.TryGetProperty("CollectionType", out var k) && k.GetString() == "boxsets"))
                {
                    folders.Add(id);
                }
            }
        }
        p["EnabledFolders"] = folders;
        p["EnableRemoteAccess"] = true;
        p["EnableContentDeletion"] = false;
        p["EnableMediaPlayback"] = true;
        p["EnableVideoPlaybackTranscoding"] = true;
        p["EnableAudioPlaybackTranscoding"] = true;
        p["EnablePlaybackRemuxing"] = true;
        p["EnableSubtitleManagement"] = true;   // off by default in Jellyfin, which then refuses "Find subtitles online"
        p["MaxParentalRating"] = maxRating;
        // Kids accounts also skip titles with no rating at all.
        p["BlockUnratedItems"] = maxRating == null ? new JsonArray() : new JsonArray("Movie", "Series", "Trailer");
        await SendRawAsync(HttpMethod.Post, $"/Users/{userId}/Policy", p.ToJsonString(), ct);
    }

    /// <summary>Lets a user made by an older Lightcone Server search for subtitles. Leaves the rest of the policy alone.</summary>
    public async Task AllowSubtitlesAsync(string userId, CancellationToken ct)
    {
        using var user = await GetAsync($"/Users/{userId}", ct);
        if (JsonNode.Parse(user.RootElement.GetProperty("Policy").GetRawText()) is not JsonObject p || p["EnableSubtitleManagement"]?.GetValue<bool>() == true)
        {
            return;
        }
        p["EnableSubtitleManagement"] = true;
        await SendRawAsync(HttpMethod.Post, $"/Users/{userId}/Policy", p.ToJsonString(), ct);
    }

    public async Task SetUserPasswordAsync(string userId, string password, CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Post, $"/Users/{userId}/Password", _secrets.ApiKey, new { NewPw = password, ResetPassword = false }, ct);
    }

    public async Task DeleteUserAsync(string userId, CancellationToken ct)
    {
        try
        {
            using var _ = await SendJsonAsync(HttpMethod.Delete, $"/Users/{userId}", _secrets.ApiKey, null, ct);
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
        }
    }

    // ------------------------------------------------------------------ libraries

    public async Task<JsonElement> LibrariesAsync(CancellationToken ct)
    {
        using var doc = await SoonAsync("/Library/VirtualFolders", 12, ct);
        return Once(doc.RootElement);
    }

    /// <summary>Jellyfin lists a folder that was added to a library twice two times. Nobody here needs to know.</summary>
    internal static JsonElement Once(JsonElement libraries)
    {
        var all = JsonNode.Parse(libraries.GetRawText())!.AsArray();
        foreach (var l in all.OfType<JsonObject>())
        {
            if (l["Locations"] is JsonArray paths)
            {
                l["Locations"] = new JsonArray(paths.Select(p => p?.GetValue<string>()).OfType<string>().DistinctBy(p => p.TrimEnd('/')).Select(p => (JsonNode?)JsonValue.Create(p)).ToArray());
            }
        }
        return JsonSerializer.SerializeToElement(all);
    }

    /// <summary>"movies" or "tvshows".</summary>
    public async Task AddLibraryAsync(string name, string type, IEnumerable<string> paths, CancellationToken ct)
    {
        var options = new
        {
            LibraryOptions = new
            {
                Enabled = true,
                EnableRealtimeMonitor = true,
                EnableTrickplayImageExtraction = true,
                ExtractTrickplayImagesDuringLibraryScan = false,
                EnableChapterImageExtraction = false,
                SaveLocalMetadata = false,
                AutomaticallyAddToCollection = type == "movies",
                PathInfos = paths.Select(p => new { Path = p }).ToArray(),
            },
        };
        var q = $"/Library/VirtualFolders?name={Uri.EscapeDataString(name)}&collectionType={Uri.EscapeDataString(type)}&refreshLibrary=true";
        using var _ = await SendJsonAsync(HttpMethod.Post, q, _secrets.ApiKey, options, ct);
    }

    public async Task AddLibraryPathAsync(string name, string path, CancellationToken ct)
    {
        if (await CountAsync(name, path, ct) > 0)
        {
            return;   // Jellyfin would add it a second time
        }
        using var _ = await SendJsonAsync(HttpMethod.Post, "/Library/VirtualFolders/Paths?refreshLibrary=true", _secrets.ApiKey,
            new { Name = name, PathInfo = new { Path = path } }, ct);
    }

    /// <summary>How many times a folder is in a library.</summary>
    private async Task<int> CountAsync(string name, string path, CancellationToken ct)
    {
        using var doc = await GetAsync("/Library/VirtualFolders", ct);
        return doc.RootElement.EnumerateArray().Where(l => l.GetProperty("Name").GetString() == name && l.TryGetProperty("Locations", out _))
            .SelectMany(l => l.GetProperty("Locations").EnumerateArray()).Count(x => x.GetString()?.TrimEnd('/') == path.TrimEnd('/'));
    }

    public async Task RemoveLibraryPathAsync(string name, string path, CancellationToken ct)
    {
        for (var left = await CountAsync(name, path, ct); left > 1; left--)   // each call takes one of them away
        {
            using var __ = await SendJsonAsync(HttpMethod.Delete,
                $"/Library/VirtualFolders/Paths?name={Uri.EscapeDataString(name)}&path={Uri.EscapeDataString(path)}&refreshLibrary=false", _secrets.ApiKey, null, ct);
        }
        using var _ = await SendJsonAsync(HttpMethod.Delete,
            $"/Library/VirtualFolders/Paths?name={Uri.EscapeDataString(name)}&path={Uri.EscapeDataString(path)}&refreshLibrary=true", _secrets.ApiKey, null, ct);
    }

    public async Task RemoveLibraryAsync(string name, CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Delete, $"/Library/VirtualFolders?name={Uri.EscapeDataString(name)}&refreshLibrary=true", _secrets.ApiKey, null, ct);
    }

    /// <summary>One library's settings as Jellyfin keeps them, with its id and type. Null when there is no such library.</summary>
    public async Task<(string Id, string Type, JsonObject Options)?> LibraryOptionsAsync(string name, CancellationToken ct)
    {
        using var doc = await SoonAsync("/Library/VirtualFolders", 12, ct);
        foreach (var l in doc.RootElement.EnumerateArray().Where(l => l.GetProperty("Name").GetString() == name))
        {
            return (l.GetProperty("ItemId").GetString()!, l.TryGetProperty("CollectionType", out var t) ? t.GetString() ?? "" : "", JsonNode.Parse(l.GetProperty("LibraryOptions").GetRawText())!.AsObject());
        }
        return null;
    }

    public Task SetLibraryOptionsAsync(string id, JsonObject options, CancellationToken ct) =>
        SendRawAsync(HttpMethod.Post, "/Library/VirtualFolders/LibraryOptions", new JsonObject { ["Id"] = id, ["LibraryOptions"] = options.DeepClone() }.ToJsonString(), ct);

    /// <summary>Where Jellyfin can get details and pictures from, per type of title.</summary>
    public async Task<JsonElement> LibrarySourcesAsync(string type, CancellationToken ct)
    {
        using var doc = await SoonAsync($"/Libraries/AvailableOptions?libraryContentType={Uri.EscapeDataString(type)}&isNewLibrary=false", 12, ct);
        return doc.RootElement.GetProperty("TypeOptions").Clone();
    }

    public async Task ScanAllAsync(CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Post, "/Library/Refresh", _secrets.ApiKey, null, ct);
    }

    /// <summary>Tells Jellyfin a folder or file changed, so it scans just that (not the whole library).</summary>
    public async Task MediaUpdatedAsync(IEnumerable<string> paths, CancellationToken ct, string what = "Created")
    {
        var updates = paths.Select(p => new { Path = p, UpdateType = what }).ToArray();
        if (updates.Length == 0)
        {
            return;
        }
        using var _ = await SendJsonAsync(HttpMethod.Post, "/Library/Media/Updated", _secrets.ApiKey, new { Updates = updates }, ct);
    }

    // ------------------------------------------------------------------ items

    private const string AdminFields = "ProviderIds,Path,Overview,Genres,Tags,OfficialRating,SortName,LockedFields,ProductionYear,PremiereDate,DateCreated,MediaSources,Taglines,DisplayOrder,ChildCount,RecursiveItemCount";

    public async Task<JsonElement> ItemsAsync(string? search, string? types, string? parentId, int start, int limit, CancellationToken ct)
    {
        var q = new StringBuilder($"/Items?Recursive=true&Fields={AdminFields}&EnableImageTypes=Primary&ImageTypeLimit=1&SortBy=SortName&StartIndex={start}&Limit={limit}");
        q.Append("&IncludeItemTypes=").Append(Uri.EscapeDataString(types is { Length: > 0 } ? types : "Movie,Series"));
        if (search is { Length: > 0 })
        {
            q.Append("&SearchTerm=").Append(Uri.EscapeDataString(search));
        }
        if (parentId is { Length: > 0 })
        {
            q.Append("&ParentId=").Append(Uri.EscapeDataString(parentId));
        }
        using var doc = await GetAsync(q.ToString(), ct);
        return doc.RootElement.Clone();
    }

    /// <summary>Movies and shows with no TMDB/TVDB/IMDb id or no poster: the "Needs attention" queue.</summary>
    public async Task<List<JsonElement>> NeedsAttentionAsync(CancellationToken ct)
    {
        var all = await ItemsAsync(null, "Movie,Series", null, 0, 5000, ct);
        var list = new List<JsonElement>();
        foreach (var i in all.GetProperty("Items").EnumerateArray())
        {
            var ids = i.TryGetProperty("ProviderIds", out var p) ? p.EnumerateObject().Count(x => x.Value.GetString() is { Length: > 0 }) : 0;
            var poster = i.TryGetProperty("ImageTags", out var t) && t.TryGetProperty("Primary", out _);
            if (ids == 0 || !poster)
            {
                list.Add(i.Clone());
            }
        }
        return list;
    }

    public async Task<JsonObject?> ItemAsync(string id, CancellationToken ct)
    {
        using var doc = await GetAsync($"/Items/{Uri.EscapeDataString(id)}?userId={await AdminUserIdAsync(ct)}", ct);
        return JsonNode.Parse(doc.RootElement.GetRawText()) as JsonObject;
    }

    private string? _adminUserId;

    private async Task<string> AdminUserIdAsync(CancellationToken ct)
    {
        if (_adminUserId != null)
        {
            return _adminUserId;
        }
        using var users = await GetAsync("/Users", ct);
        var admin = users.RootElement.EnumerateArray().FirstOrDefault(u => u.GetProperty("Name").GetString() == _secrets.AdminUser);
        if (admin.ValueKind != JsonValueKind.Object)
        {
            admin = users.RootElement.EnumerateArray().First(u => u.GetProperty("Policy").GetProperty("IsAdministrator").GetBoolean());
        }
        return _adminUserId = admin.GetProperty("Id").GetString()!;
    }

    /// <summary>Changes chosen fields of an item and locks them, so a later refresh keeps them.</summary>
    public async Task UpdateItemAsync(string id, IReadOnlyDictionary<string, JsonNode?> changes, CancellationToken ct)
    {
        var item = await ItemAsync(id, ct) ?? throw new InvalidOperationException("No such item.");
        var locked = item["LockedFields"] as JsonArray ?? new JsonArray();
        var lockedNames = locked.Select(x => x?.GetValue<string>()).ToHashSet();
        foreach (var (k, v) in changes)
        {
            item[k] = v?.DeepClone();
            var lockName = k switch
            {
                "Name" => "Name",
                "Overview" => "Overview",
                "Genres" => "Genres",
                "OfficialRating" => "OfficialRating",
                "Tags" => "Tags",
                _ => null,
            };
            if (lockName != null && lockedNames.Add(lockName))
            {
                locked.Add(lockName);
            }
        }
        item["LockedFields"] = locked;
        await SendRawAsync(HttpMethod.Post, $"/Items/{Uri.EscapeDataString(id)}", Writable(item), ct);
    }

    /// <summary>
    /// A title the way Jellyfin takes it back. What it works out itself stays out: it ignores that, and its own description of
    /// the seek bar previews (Trickplay) makes it answer 500, because it can write that type but not read it (10.11).
    /// </summary>
    internal static string Writable(JsonObject item)
    {
        var copy = (JsonObject)item.DeepClone();
        foreach (var own in new[] { "Trickplay", "MediaSources", "MediaStreams", "Chapters", "UserData" })
        {
            copy.Remove(own);
        }
        return copy.ToJsonString();
    }

    /// <summary>Searches TMDB/TVDB (through Jellyfin's own providers) for what a title could be.</summary>
    public async Task<JsonElement> RemoteSearchAsync(string kind, string name, int? year, string? itemId, CancellationToken ct)
    {
        var type = kind is "Series" or "series" or "show" ? "Series" : "Movie";
        var body = new Dictionary<string, object?>
        {
            ["SearchInfo"] = new { Name = name, Year = year },
            ["IncludeDisabledProviders"] = false,
        };
        if (itemId is { Length: > 0 })
        {
            body["ItemId"] = itemId;
        }
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/Items/RemoteSearch/{type}", _secrets.ApiKey, body, ct);
        return doc?.RootElement.Clone() ?? JsonDocument.Parse("[]").RootElement.Clone();
    }

    public async Task ApplyMatchAsync(string itemId, JsonElement result, CancellationToken ct)
    {
        await SendRawAsync(HttpMethod.Post, $"/Items/RemoteSearch/Apply/{Uri.EscapeDataString(itemId)}?replaceAllImages=true", result.GetRawText(), ct);
    }

    public async Task<JsonElement> RemoteImagesAsync(string itemId, string type, CancellationToken ct)
    {
        using var doc = await GetAsync($"/Items/{Uri.EscapeDataString(itemId)}/RemoteImages?type={Uri.EscapeDataString(type)}&limit=40&includeAllLanguages=false", ct);
        return doc.RootElement.Clone();
    }

    public async Task DownloadImageAsync(string itemId, string type, string imageUrl, CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Post,
            $"/Items/{Uri.EscapeDataString(itemId)}/RemoteImages/Download?type={Uri.EscapeDataString(type)}&imageUrl={Uri.EscapeDataString(imageUrl)}", _secrets.ApiKey, null, ct);
    }

    /// <summary>Sets an uploaded picture (JPEG/PNG/WebP bytes) as the item's poster, backdrop or logo.</summary>
    public async Task UploadImageAsync(string itemId, string type, byte[] data, string contentType, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Url}/Items/{Uri.EscapeDataString(itemId)}/Images/{Uri.EscapeDataString(type)}");
        Auth(req, _secrets.ApiKey);
        req.Content = new StringContent(Convert.ToBase64String(data), Encoding.ASCII);
        req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        using var res = await _http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
    }

    /// <summary>One of an item's pictures as it is kept, or null.</summary>
    public async Task<(byte[] Data, string Type)?> PictureAsync(string itemId, string type, int index, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{Url}/Items/{Uri.EscapeDataString(itemId)}/Images/{Uri.EscapeDataString(type)}/{index}");
        Auth(req, _secrets.ApiKey);
        using var res = await _http.SendAsync(req, ct);
        return res.IsSuccessStatusCode ? (await res.Content.ReadAsByteArrayAsync(ct), res.Content.Headers.ContentType?.MediaType ?? "image/jpeg") : null;
    }

    public async Task RemovePictureAsync(string itemId, string type, int index, CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Delete, $"/Items/{Uri.EscapeDataString(itemId)}/Images/{Uri.EscapeDataString(type)}/{index}", _secrets.ApiKey, null, ct);
    }

    /// <summary>Everything Jellyfin says about one title, for giving it to another.</summary>
    public Task SetItemAsync(string id, JsonObject item, CancellationToken ct) => SendRawAsync(HttpMethod.Post, $"/Items/{Uri.EscapeDataString(id)}", Writable(item), ct);

    public async Task SetUserDataAsync(string userId, string itemId, object data, CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Post, $"/UserItems/{Uri.EscapeDataString(itemId)}/UserData?userId={Uri.EscapeDataString(userId)}", _secrets.ApiKey, data, ct);
    }

    public async Task AddToCollectionAsync(string collectionId, IEnumerable<string> ids, CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Post, $"/Collections/{Uri.EscapeDataString(collectionId)}/Items?ids={string.Join(',', ids)}", _secrets.ApiKey, null, ct);
    }

    public async Task RemoveFromCollectionAsync(string collectionId, IEnumerable<string> ids, CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Delete, $"/Collections/{Uri.EscapeDataString(collectionId)}/Items?ids={string.Join(',', ids)}", _secrets.ApiKey, null, ct);
    }

    public async Task<string> CreateCollectionAsync(string name, IEnumerable<string> ids, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/Collections?name={Uri.EscapeDataString(name)}&ids={string.Join(',', ids)}", _secrets.ApiKey, null, ct)
            ?? throw new InvalidOperationException("Jellyfin didn't make the collection.");
        return doc.RootElement.GetProperty("Id").GetString()!;
    }

    public async Task<List<JsonElement>> CollectionsAsync(CancellationToken ct)
    {
        using var doc = await SoonAsync($"/Items?Recursive=true&IncludeItemTypes=BoxSet&Fields=Overview,DisplayOrder,Path&EnableImages=false&SortBy=SortName&userId={await AdminUserIdAsync(ct)}", 12, ct);
        return doc.RootElement.GetProperty("Items").EnumerateArray().Select(x => x.Clone()).ToList();
    }

    /// <summary>What is in a collection. Without a user Jellyfin says every collection is empty.</summary>
    public async Task<List<JsonElement>> InCollectionAsync(string id, CancellationToken ct)
    {
        using var doc = await SoonAsync($"/Items?ParentId={Uri.EscapeDataString(id)}&userId={await AdminUserIdAsync(ct)}&EnableImages=false&EnableUserData=false&Fields=SortName", 12, ct);
        return doc.RootElement.GetProperty("Items").EnumerateArray().Select(x => x.Clone()).ToList();
    }

    public async Task RefreshItemAsync(string itemId, bool replaceAll, CancellationToken ct)
    {
        var q = $"/Items/{Uri.EscapeDataString(itemId)}/Refresh?metadataRefreshMode=FullRefresh&imageRefreshMode=FullRefresh&replaceAllMetadata={(replaceAll ? "true" : "false")}&replaceAllImages={(replaceAll ? "true" : "false")}";
        using var _ = await SendJsonAsync(HttpMethod.Post, q, _secrets.ApiKey, null, ct);
    }

    public async Task DeleteItemAsync(string itemId, CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Delete, $"/Items/{Uri.EscapeDataString(itemId)}", _secrets.ApiKey, null, ct);
    }

    public async Task MergeVersionsAsync(IEnumerable<string> ids, CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Post, "/Videos/MergeVersions?ids=" + string.Join(',', ids.Select(Uri.EscapeDataString)), _secrets.ApiKey, null, ct);
    }

    public async Task SplitVersionsAsync(string id, CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Delete, $"/Videos/{Uri.EscapeDataString(id)}/AlternateSources", _secrets.ApiKey, null, ct);
    }

    /// <summary>Streams one of an item's pictures from Jellyfin (for the admin screens).</summary>
    public async Task<HttpResponseMessage> ImageAsync(string itemId, string type, int maxHeight, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, $"{Url}/Items/{Uri.EscapeDataString(itemId)}/Images/{Uri.EscapeDataString(type)}?maxHeight={maxHeight}&quality=85");
        Auth(req, _secrets.ApiKey);
        return await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    // ------------------------------------------------------------------ plugins

    /// <summary>An installed plugin's version and status ("Active", "Restart", "NotSupported"…), or null.</summary>
    public async Task<(string Version, string Status)?> PluginAsync(string id, CancellationToken ct)
    {
        using var doc = await GetAsync("/Plugins", ct);
        var hits = doc.RootElement.EnumerateArray()
            .Where(p => Guid.TryParse(p.GetProperty("Id").GetString(), out var g) && g == Guid.Parse(id))
            .Select(p => (p.GetProperty("Version").GetString() ?? "", p.GetProperty("Status").GetString() ?? ""))
            .ToList();
        return hits.Count == 0 ? null : hits.OrderByDescending(h => h.Item2 == "Active").First();
    }

    /// <summary>Installs a plugin from Jellyfin's own catalogue. It loads at Jellyfin's next start.</summary>
    public async Task InstallPluginAsync(string name, string id, CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Post, $"/Packages/Installed/{Uri.EscapeDataString(name)}?assemblyGuid={id}", _secrets.ApiKey, null, ct);
    }

    public async Task<JsonObject> PluginConfigAsync(string id, CancellationToken ct)
    {
        using var doc = await GetAsync($"/Plugins/{id}/Configuration", ct);
        return JsonNode.Parse(doc.RootElement.GetRawText()) as JsonObject ?? [];
    }

    public Task SetPluginConfigAsync(string id, JsonObject config, CancellationToken ct) =>
        SendRawAsync(HttpMethod.Post, $"/Plugins/{id}/Configuration", config.ToJsonString(), ct);

    /// <summary>Restarts Jellyfin (inside its container).</summary>
    public async Task RestartAsync(CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Post, "/System/Restart", _secrets.ApiKey, null, ct);
    }

    /// <summary>A POST whose refusal the caller reads: the status and the answer's text.</summary>
    public async Task<(HttpStatusCode Status, string Body)> TryPostAsync(string path, object body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, Url + path);
        Auth(req, _secrets.ApiKey);
        req.Content = JsonContent.Create(body);
        using var res = await _http.SendAsync(req, ct);
        return (res.StatusCode, await res.Content.ReadAsStringAsync(ct));
    }

    // ------------------------------------------------------------------ health

    public async Task<JsonElement> SystemInfoAsync(CancellationToken ct)
    {
        using var doc = await SoonAsync("/System/Info", 6, ct);
        return doc.RootElement.Clone();
    }

    public sealed record LibraryScan(bool Running, int Percent, DateTimeOffset? Ended, string? Result)
    {
        internal string Id { get; init; } = "";
        internal bool Stopping { get; init; }
    }

    /// <summary>The scan of all libraries: whether it runs, how far it is, and how the last one went (completed, failed, cancelled or aborted).</summary>
    public async Task<LibraryScan> ScanAsync(CancellationToken ct)
    {
        foreach (var t in (await TasksAsync(ct)).EnumerateArray().Where(t => t.GetProperty("Key").GetString() == "RefreshLibrary"))
        {
            var last = t.TryGetProperty("LastExecutionResult", out var l) && l.ValueKind == JsonValueKind.Object ? l : default;
            var state = t.GetProperty("State").GetString();
            return new LibraryScan(state != "Idle", t.TryGetProperty("CurrentProgressPercentage", out var p) && p.ValueKind == JsonValueKind.Number ? (int)p.GetDouble() : 0,
                last.ValueKind == JsonValueKind.Object && last.TryGetProperty("EndTimeUtc", out var e) && e.TryGetDateTimeOffset(out var at) ? at : null,
                last.ValueKind == JsonValueKind.Object && last.TryGetProperty("Status", out var s) ? s.GetString()?.ToLowerInvariant() : null) { Id = t.GetProperty("Id").GetString() ?? "", Stopping = state == "Cancelling" };
        }
        return new LibraryScan(false, 0, null, null);
    }

    public async Task StopScanAsync(CancellationToken ct)
    {
        if (await ScanAsync(ct) is { Running: true, Id.Length: > 0 } scan)
        {
            using var _ = await SendJsonAsync(HttpMethod.Delete, $"/ScheduledTasks/Running/{scan.Id}", _secrets.ApiKey, null, ct);
        }
    }

    public async Task<JsonElement> TasksAsync(CancellationToken ct)
    {
        using var doc = await SoonAsync("/ScheduledTasks?isHidden=false", 12, ct);
        return doc.RootElement.Clone();
    }

    public async Task StartTaskAsync(string id, CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Post, $"/ScheduledTasks/Running/{Uri.EscapeDataString(id)}", _secrets.ApiKey, null, ct);
    }

    public async Task StopTaskAsync(string id, CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Delete, $"/ScheduledTasks/Running/{Uri.EscapeDataString(id)}", _secrets.ApiKey, null, ct);
    }

    /// <summary>When a task starts by itself. Replaces all its times.</summary>
    public async Task SetTaskTriggersAsync(string id, object triggers, CancellationToken ct)
    {
        using var _ = await SendJsonAsync(HttpMethod.Post, $"/ScheduledTasks/{Uri.EscapeDataString(id)}/Triggers", _secrets.ApiKey, triggers, ct);
    }

    public sealed record LogFile(string Name, long Size, DateTimeOffset? Changed);

    /// <summary>Jellyfin's log files, the one written to last first.</summary>
    public async Task<List<LogFile>> LogFilesAsync(CancellationToken ct)
    {
        using var doc = await GetAsync("/System/Logs", ct);
        return doc.RootElement.EnumerateArray().Select(f => new LogFile(f.GetProperty("Name").GetString() ?? "", f.TryGetProperty("Size", out var s) ? s.GetInt64() : 0,
            f.TryGetProperty("DateModified", out var m) && m.TryGetDateTimeOffset(out var at) ? at : null)).OrderByDescending(f => f.Changed).ToList();
    }

    /// <summary>The end of a log file, <paramref name="most"/> bytes of it.</summary>
    public async Task<string> LogAsync(string name, int most, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{Url}/System/Logs/Log?name={Uri.EscapeDataString(name)}");
        Auth(req, _secrets.ApiKey);
        using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        await using var from = await res.Content.ReadAsStreamAsync(ct);
        var (kept, last, buf) = (new MemoryStream(), new MemoryStream(), new byte[64 * 1024]);
        for (int n; (n = await from.ReadAsync(buf, ct)) > 0;)
        {
            if (last.Length >= most)
            {
                (kept, last) = (last, new MemoryStream());   // never more than twice that in memory, whatever the file's size
            }
            last.Write(buf, 0, n);
        }
        var all = kept.ToArray().Concat(last.ToArray()).ToArray();
        return Encoding.UTF8.GetString(all, Math.Max(0, all.Length - most), Math.Min(all.Length, most));
    }

    public async Task<JsonElement> SessionsAsync(CancellationToken ct)
    {
        using var doc = await SoonAsync("/Sessions?activeWithinSeconds=120", 12, ct);
        return doc.RootElement.Clone();
    }

    /// <summary>Any read-only admin GET (path with its query), for the stats API.</summary>
    public async Task<JsonElement> QueryAsync(string pathAndQuery, CancellationToken ct)
    {
        using var doc = await GetAsync(pathAndQuery, ct);
        return doc.RootElement.Clone();
    }

    public async Task<JsonElement> EncodingAsync(CancellationToken ct)
    {
        using var doc = await GetAsync("/System/Configuration/encoding", ct);
        return doc.RootElement.Clone();
    }

    // ------------------------------------------------------------------ plumbing

    /// <summary>The API key, for the companion's own proxy and stream calls.</summary>
    public string ApiKey => _secrets.ApiKey;

    private static void Auth(HttpRequestMessage req, string? token)
    {
        req.Headers.TryAddWithoutValidation("Authorization", token is { Length: > 0 } ? $"{AuthPrefix}, Token=\"{token}\"" : AuthPrefix);
    }

    private async Task<JsonDocument> GetAsync(string path, CancellationToken ct, bool anonymous = false, string? token = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Url + path);
        Auth(req, anonymous ? null : token ?? _secrets.ApiKey);
        using var res = await _http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Jellyfin answered {(int)res.StatusCode} for {path.Split('?')[0]}", null, res.StatusCode);
        }
        var text = await res.Content.ReadAsStringAsync(ct);
        return JsonDocument.Parse(text);
    }

    /// <summary>What a page waits for. A Jellyfin that hangs counts as one that is away, so the page with its restart button still opens.</summary>
    private async Task<JsonDocument> SoonAsync(string path, int seconds, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));
        try
        {
            return await GetAsync(path, cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new HttpRequestException($"Jellyfin didn't answer within {seconds} seconds ({path.Split('?')[0]})");
        }
    }

    private Task SendAnonAsync(HttpMethod method, string path, object? body, CancellationToken ct) =>
        SendJsonAsync(method, path, null, body, ct).ContinueWith(t => t.Result?.Dispose(), ct, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);

    private async Task<JsonDocument?> SendJsonAsync(HttpMethod method, string path, string? token, object? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, Url + path);
        Auth(req, token);
        if (body != null)
        {
            req.Content = JsonContent.Create(body);
        }
        using var res = await _http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
        {
            var detail = await res.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"Jellyfin answered {(int)res.StatusCode} for {path.Split('?')[0]}" + (detail.Length is > 0 and < 300 ? $": {detail}" : ""), null, res.StatusCode);
        }
        var text = await res.Content.ReadAsStringAsync(ct);
        return text.Length > 0 && text[0] is '{' or '[' ? JsonDocument.Parse(text) : null;
    }

    private async Task SendRawAsync(HttpMethod method, string path, string json, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, Url + path);
        Auth(req, _secrets.ApiKey);
        req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        using var res = await _http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
        {
            var detail = await res.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"Jellyfin answered {(int)res.StatusCode} for {path.Split('?')[0]}" + (detail.Length is > 0 and < 300 ? $": {detail}" : ""), null, res.StatusCode);
        }
    }

    private void Save(JellyfinSecrets s)
    {
        lock (_gate)
        {
            _secrets = s;
            Json.Save(_file, s);
            Json.Private(_file);
        }
    }

    private static JellyfinSecrets Load(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<JellyfinSecrets>(File.ReadAllText(file), Json.Options) ?? new() : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }
}
