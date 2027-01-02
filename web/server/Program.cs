using System.Collections.Concurrent;
using System.Text.Json;
using Lightcone.Host;
using Lightcone.Host.Jellyfin;
using Lightcone.Host.Cinema;
using Lightcone.Host.Library;
using Lightcone.Host.Lights;
using Lightcone.Host.Plex;
using Lightcone.Web;
using Microsoft.AspNetCore.Http.Json;

var opts = WebOptions.FromEnvironment();
Directory.CreateDirectory(opts.DataDir);
var adminKeyFile = Path.Combine(opts.DataDir, "admin.key");

// `lightcone-web pair` asks the running server for a pairing code (with the admin key).
if (args is ["pair", ..])
{
    return await Cli.PairAsync(opts, adminKeyFile);
}
if (args is ["version", ..] or ["--version", ..])
{
    var info = typeof(WebOptions).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion;
    Console.WriteLine((info ?? "0.1.0").Split('+')[0]);
    return 0;
}

var paths = opts.AppPaths();
AppLog.Open(opts.LogsDir);
var http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AutomaticDecompression = System.Net.DecompressionMethods.All })
{
    Timeout = TimeSpan.FromMinutes(5),
};
http.DefaultRequestHeaders.UserAgent.ParseAdd("lightcone-web");
var host = new AppHost(paths);
var webSettingsFile = Path.Combine(opts.DataDir, "web.json");
var webSettings = WebSettings.Load(webSettingsFile);
var pairing = new Pairing(Path.Combine(opts.DataDir, "devices.json"));
var images = new Images(opts.CacheDir, http);
var map = new Mapper(host, images);
var streams = new Streams(host, opts, http);
var extras = new Extras();
var remotes = new Remotes(Path.Combine(opts.DataDir, "remotes.json"), http);
streams.Fallback = extras.Find;
var updater = new WebUpdater(http, opts, () => webSettings);
var cinema = new Cinema(host);
var adminKey = Pairing.AdminKey(adminKeyFile);

if (!pairing.AnyPaired)
{
    var code = pairing.NewCode();
    Console.WriteLine();
    Console.WriteLine($"  Lightcone Web is ready. Open http://<this-server>:{opts.Port} on your phone or tablet");
    Console.WriteLine($"  and enter this pairing code: {code}");
    Console.WriteLine();
    AppLog.Info($"web: no devices paired yet; pairing code {code}");
}

var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.UseUrls($"http://{opts.Bind}:{opts.Port}");
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.Configure<JsonOptions>(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
});
var app = builder.Build();

_ = Task.Run(() => host.Plex.RefreshAllAsync());
_ = Task.Run(() => host.Jellyfin.RefreshAllAsync());
_ = Task.Run(() => updater.LoopAsync(() => false, CancellationToken.None));
var refreshTimer = new Timer(_ =>
{
    _ = host.Plex.RefreshAllAsync();
    _ = host.Jellyfin.RefreshAllAsync();
}, null, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(15));

// ---------------- security ----------------

app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path.Value ?? "";
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    var open = path is "/api/hello" or "/api/pair" or "/api/pair/admin" || (!path.StartsWith("/api/", StringComparison.Ordinal) && !path.StartsWith("/stream/", StringComparison.Ordinal));
    if (!open)
    {
        var device = pairing.Check(ctx.Request.Cookies[Pairing.Cookie]);
        if (device == null)
        {
            ctx.Response.StatusCode = 401;
            await ctx.Response.WriteAsJsonAsync(new { error = "not-paired" });
            return;
        }
        ctx.Items["device"] = device;
    }
    await next();
});

static PairedDevice Dev(HttpContext ctx) => (PairedDevice)ctx.Items["device"]!;

// ---------------- pairing & devices ----------------

app.MapGet("/api/hello", (HttpContext ctx) =>
{
    var device = pairing.Check(ctx.Request.Cookies[Pairing.Cookie]);
    return Results.Ok(new
    {
        name = "Lightcone",
        version = updater.Current,
        paired = device != null,
        device = device?.Name,
        firstDevice = !pairing.AnyPaired,
        secure = ctx.Request.IsHttps || ctx.Request.Headers["X-Forwarded-Proto"] == "https",
    });
});

app.MapPost("/api/pair", (HttpContext ctx, PairBody body) =>
{
    var result = pairing.TryPair(body.Code ?? "", body.Name ?? "Device", out var token, out var device);
    if (result == Pairing.PairResult.Locked)
    {
        return Results.Json(new { error = "Too many wrong codes. Wait a minute and try again." }, statusCode: 429);
    }
    if (result == Pairing.PairResult.Wrong)
    {
        return Results.Json(new { error = "That code isn't right, or it has expired." }, statusCode: 400);
    }
    var secure = ctx.Request.IsHttps || ctx.Request.Headers["X-Forwarded-Proto"] == "https";
    ctx.Response.Cookies.Append(Pairing.Cookie, token, new CookieOptions
    {
        HttpOnly = true,
        Secure = secure,
        SameSite = SameSiteMode.Lax,
        Expires = DateTimeOffset.UtcNow.AddYears(5),
        Path = "/",
    });
    AppLog.Info($"web: paired {device!.Name}");
    return Results.Ok(new { device = device.Name });
});

app.MapPost("/api/pair/admin", (HttpContext ctx) =>
    ctx.Request.Headers["X-Admin-Key"] == adminKey
        ? Results.Ok(new { code = pairing.NewCode(), minutes = pairing.AnyPaired ? 15 : 0 })
        : Results.StatusCode(403));

app.MapPost("/api/pair/code", () => Results.Ok(new { code = pairing.NewCode(), minutes = 15 }));

app.MapGet("/api/devices", (HttpContext ctx) => Results.Ok(pairing.Devices.Select(d => new { d.Id, d.Name, d.Paired, d.LastSeen, current = d.Id == Dev(ctx).Id })));
app.MapPost("/api/devices/{id}/rename", (string id, NameBody body) => pairing.Rename(id, body.Name ?? "") ? Results.Ok() : Results.NotFound());
app.MapDelete("/api/devices/{id}", (string id, HttpContext ctx) =>
{
    var self = Dev(ctx).Id == id;
    var ok = pairing.Revoke(id);
    if (self)
    {
        ctx.Response.Cookies.Delete(Pairing.Cookie);
    }
    return ok ? Results.Ok() : Results.NotFound();
});

// ---------------- library ----------------

app.MapGet("/api/state", () => Results.Ok(new
{
    version = updater.Current,
    sources = host.Library.Sources.Where(s => s.Id is not (MediaLibrary.WatchlistSourceId or MediaLibrary.CollectionSourceId))
        .Select(s => new { s.Id, s.Name, s.Type, s.Status, s.Online, items = s.Items.Count }),
    plex = new { signedIn = host.Plex.Account.SignedIn, name = host.Plex.Account.Name },
    music = host.Settings.MusicTab,
    libraryVersion = host.Library.StateVersion,
}));

app.MapGet("/api/home", () => Results.Ok(host.Library.HomeRows().Select(map.Row)));

app.MapGet("/api/library/{kind}", (string kind, string? sort, bool? desc, string? filter) =>
{
    if (!Enum.TryParse<MediaKind>(kind, true, out var k))
    {
        return Results.NotFound();
    }
    var sk = Enum.TryParse<SortKey>(sort, true, out var s) ? s : SortKey.Title;
    var wf = Enum.TryParse<WatchFilter>(filter, true, out var f) ? f : WatchFilter.All;
    return Results.Ok(new
    {
        items = map.Items(host.Library.Section(k, sk, desc ?? false, wf)),
        shelves = k is MediaKind.Movie or MediaKind.Show ? host.Library.CollectionShelves(k).Select(map.Row) : [],
        sorts = Enum.GetNames<SortKey>(),
        filters = Enum.GetNames<WatchFilter>(),
    });
});

app.MapGet("/api/item", async (string id, CancellationToken ct) =>
{
    var item = host.Library.Find(id);
    if (item == null)
    {
        // A trailer or other extra: just the item, to play.
        return extras.Find(id) is { } extra ? Results.Ok(new { item = map.Item(extra) }) : Results.NotFound();
    }
    ItemDetails? details = null;
    try
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(6));
        details = item.Kind is MediaKind.Movie or MediaKind.Show ? await host.Library.DetailsAsync(item, cts.Token) : null;
    }
    catch (Exception e) when (e is OperationCanceledException or HttpRequestException or JsonException)
    {
    }
    IReadOnlyList<MediaItem> similar = [];
    try
    {
        if (host.Library.Sources.FirstOrDefault(s => s.Id == item.SourceId) is { } src && item.Kind is MediaKind.Movie or MediaKind.Show)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            similar = (await src.SimilarAsync(item, cts.Token)).Select(host.Library.Find).OfType<MediaItem>().Take(20).ToList();
        }
    }
    catch (Exception e) when (e is OperationCanceledException or HttpRequestException or JsonException)
    {
    }
    var show = item.Kind == MediaKind.Episode && item.ParentId != null ? host.Library.Find(item.ParentId) : null;
    return Results.Ok(new
    {
        item = map.Item(item),
        show = show == null ? null : map.Item(show),
        seasons = item.Kind == MediaKind.Show ? host.Library.Seasons(item).Select(map.Season) : null,
        children = item.Kind is MediaKind.Collection or MediaKind.Album or MediaKind.Artist
            ? map.Items(item.Kind == MediaKind.Collection ? host.Library.CollectionItems(item.Id) : host.Library.Children(item.Id))
            : null,
        nextEpisode = item.Kind is MediaKind.Episode && host.Library.NextAfter(item) is { } ne ? map.Item(ne) : null,
        next = item.Kind is MediaKind.Show or MediaKind.Collection or MediaKind.Album && host.Library.NextToPlay(item) is { } n ? map.Item(n) : null,
        people = details?.People.Take(30).Select(map.Person),
        extras = details?.Extras.Take(12).Select(e => map.Extra(e, _ => extras.Register(item, e).Id)),
        similar = map.Items(similar),
        series = item.Kind is MediaKind.Movie ? map.Items(host.Library.SeriesWith(item)) : null,
        markers = item.Playable ? host.Library.MarkersOf(item) : null,
        canCast = host.Library.CanCast(item),
        trivia = await TriviaFor(item, ct),
    });
});

app.MapGet("/api/search", (string q) => Results.Ok(map.Items(host.Library.Search(q))));
app.MapGet("/api/watchlist", () => Results.Ok(new { items = map.Items(host.Library.Watchlist()), offServer = map.Items(host.Library.NotInLibrary()) }));
app.MapGet("/api/collections", (string? kind) =>
    Results.Ok(map.Items(host.Library.Collections(Enum.TryParse<MediaKind>(kind, true, out var k) ? k : null))));

app.MapPost("/api/watched", (IdFlagBody b) =>
{
    if (host.Library.Find(b.Id) is not { } item)
    {
        return Results.NotFound();
    }
    if (item.Kind is MediaKind.Show && b.On)
    {
        foreach (var e in host.Library.Seasons(item).SelectMany(s => s.Episodes))
        {
            host.Library.SetWatched(e, true);
        }
    }
    host.Library.SetWatched(item, b.On);
    return Results.Ok(map.Item(item));
});

app.MapPost("/api/watchlist", (IdFlagBody b) =>
{
    if (host.Library.Find(b.Id) is not { } item)
    {
        return Results.NotFound();
    }
    host.Library.SetWatchlist(item, b.On);
    return Results.Ok(map.Item(item));
});

app.MapPost("/api/progress", (ProgressBody b, HttpContext ctx) =>
{
    if (extras.Find(b.Id) is { } extra)
    {
        // Trailers keep no progress; in the pre-show they put the lights halfway down.
        cinema.Report(Dev(ctx).Id, extra, b.Position, b.Duration, b.State ?? "playing", trailer: b.PreShow == true);
        return Results.Ok(new { hint = (string?)null, ticket = (object?)null, review = false, lights = cinema.Lights });
    }
    if (host.Library.Find(b.Id) is not { } item)
    {
        return Results.NotFound();
    }
    var state = b.State switch { "paused" => PlaybackState.Paused, "stopped" => PlaybackState.Stopped, _ => PlaybackState.Playing };
    host.Library.Report(item, b.Position, b.Duration, state);
    var r = cinema.Report(Dev(ctx).Id, item, b.Position, b.Duration, b.State ?? "playing");
    return Results.Ok(new { hint = r.Hint, ticket = r.Ticket == null ? null : TicketDto(r.Ticket), review = r.Review, lights = cinema.Lights });
});

// ---------------- cinema ----------------

// Phone remote for desktop Lightcone, through this server (Remotes).
app.MapGet("/api/remotes", () => Results.Ok(remotes.All.Select(l => new { id = l.Id, name = l.Name, address = l.Address })));
app.MapPost("/api/remotes", async (RemoteAddBody b, CancellationToken ct) =>
{
    var (link, error) = await remotes.AddAsync(b.Address ?? "", b.Pin ?? "", b.Name, ct);
    return link == null ? Results.Json(new { error }, statusCode: 400) : Results.Ok(new { id = link.Id, name = link.Name, address = link.Address });
});
app.MapDelete("/api/remotes", (string id) =>
{
    remotes.Remove(id);
    return Results.Ok();
});
app.MapGet("/api/remotes/{id}/state", async (string id, CancellationToken ct) =>
{
    if (remotes.Find(id) is not { } link)
    {
        return Results.NotFound();
    }
    var (state, error) = await remotes.StateAsync(link, ct);
    return state is { } st ? Results.Ok(st) : Results.Json(new { error }, statusCode: 502);
});
app.MapPost("/api/remotes/{id}/cmd", async (string id, RemoteCmdBody b, CancellationToken ct) =>
{
    if (remotes.Find(id) is not { } link || (b.C == null && string.IsNullOrEmpty(b.T)))
    {
        return Results.NotFound();
    }
    if (b.C != null && !Lightcone.Host.Remote.RemoteServer.Commands.Contains(b.C))
    {
        return Results.BadRequest();
    }
    return await remotes.SendAsync(link, b.C, b.T, ct) ? Results.Ok() : Results.Json(new { error = $"{link.Name} didn't answer." }, statusCode: 502);
});

// Casting (desktop CastPage): hand a film to a Plex app or Jellyfin session on the same server.
var castTargets = new ConcurrentDictionary<string, CastTarget>();
app.MapGet("/api/cast/targets", async (string id, CancellationToken ct) =>
{
    if (host.Library.Find(id) is not { } item || !host.Library.CanCast(item))
    {
        return Results.Ok(Array.Empty<object>());
    }
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    cts.CancelAfter(TimeSpan.FromSeconds(8));
    var found = await host.Library.CastTargetsAsync(item, cts.Token);
    return Results.Ok(found.Select(t =>
    {
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(t.SourceId + "\n" + t.Id)))[..16];
        castTargets[key] = t;
        return new { key, name = t.Name, product = t.Product };
    }));
});
app.MapPost("/api/cast", async (CastBody b, CancellationToken ct) =>
{
    if (host.Library.Find(b.Id) is not { } item || !castTargets.TryGetValue(b.Target, out var target))
    {
        return Results.NotFound();
    }
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    cts.CancelAfter(TimeSpan.FromSeconds(15));
    var err = await host.Library.CastAsync(target, item, Math.Max(0, b.Position), cts.Token);
    return err == null ? Results.Ok(new { name = target.Name }) : Results.Json(new { error = $"{target.Name} didn't take it: {err}" }, statusCode: 502);
});
app.MapPost("/api/cast/control", async (CastControlBody b, CancellationToken ct) =>
{
    if (!castTargets.TryGetValue(b.Target, out var target) || !Enum.TryParse<CastCommand>(b.Command, true, out var cmd))
    {
        return Results.NotFound();
    }
    return await host.Library.CastControlAsync(target, cmd, ct) ? Results.Ok() : Results.Json(new { error = $"{target.Name} didn't answer." }, statusCode: 502);
});

// Your stats (desktop StatsPage).
app.MapGet("/api/stats", () =>
{
    var st = WatchStats.Compute(host.Library);
    return Results.Ok(new
    {
        empty = st.Empty,
        moviesWatched = st.MoviesWatched,
        episodesWatched = st.EpisodesWatched,
        showsFinished = st.ShowsFinished,
        showsStarted = st.ShowsStarted,
        hoursWatched = st.HoursWatched,
        hoursThisWeek = st.HoursThisWeek,
        hoursThisMonth = st.HoursThisMonth,
        hoursInLightcone = st.HoursInLightcone,
        streak = st.Streak,
        longestStreak = st.LongestStreak,
        busiestDay = st.BusiestDay is { } d ? (int?)d : null,
        lastTwoWeeks = st.LastTwoWeeks.Select(x => new { day = x.Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), minutes = x.Minutes }),
        topShows = st.TopShows.Select(l => new { title = l.Title, hours = l.Hours, count = l.Count, itemId = l.ItemId }),
        topGenres = st.TopGenres.Select(l => new { title = l.Title, hours = l.Hours, count = l.Count }),
        recent = st.Recent.Select(r => new { item = map.Item(r.Item), at = r.At }),
    });
});

// The pre-show (desktop PreShow): trailers of unwatched films from the library, same genre first.
app.MapGet("/api/preshow", async (string id, CancellationToken ct) =>
{
    var want = Math.Clamp(host.Settings.PreShowTrailers, 0, 3);
    if (want == 0 || host.Library.Find(id) is not { Kind: MediaKind.Movie } feature)
    {
        return Results.Ok(Array.Empty<object>());
    }
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    cts.CancelAfter(TimeSpan.FromSeconds(5));
    var tasks = CinemaLogic.PreShowCandidates(host.Library, feature, Random.Shared).Select(async c =>
    {
        try
        {
            var d = await host.Library.DetailsAsync(c, cts.Token);
            return d?.Extras.FirstOrDefault(e => e.IsTrailer) is { } t ? extras.Register(c, t) : null;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException)
        {
            return null;
        }
    });
    var found = (await Task.WhenAll(tasks)).OfType<MediaItem>().Take(want).Select(map.Item).ToList();
    AppLog.Info($"web pre-show for {feature.Id}: {found.Count} trailers");
    return Results.Ok(found);
});

app.MapGet("/api/tickets", () =>
{
    if (host.Settings.TicketStubs && !host.Tickets.Backfilled)
    {
        host.Tickets.Backfill(host.Library);
    }
    return Results.Ok(host.Tickets.All.Select(TicketDto));
});

app.MapPost("/api/rate", async (RateBody b) =>
{
    var stars = Math.Clamp(b.Stars, 0, 5);
    host.Tickets.Rate(b.Id, stars);
    if (host.Library.Find(b.Id) is { } item)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await host.Library.RateAsync(item, stars * 2, cts.Token);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            AppLog.Warn($"web: rating {b.Id}: {e.Message}");
        }
    }
    return Results.Ok(host.Tickets.Of(b.Id) is { } t ? TicketDto(t) : null);
});

app.MapGet("/api/usher", (bool? another) =>
{
    if (!host.Settings.UsherPick)
    {
        return Results.NoContent();
    }
    var pick = cinema.Usher(another == true);
    return pick is not { Film: { } film, EndsAt: { } endsAt }
        ? Results.NoContent()
        : Results.Ok(new { item = map.Item(film), endsAt, minutesFree = pick.By is { } by ? (int)(by - DateTime.Now).TotalMinutes : 0, lateShow = pick.LateShow, endBy = host.Settings.UsherEndBy });
});

// Room lights: link systems once here; the server dims them for every device.
app.MapGet("/api/lights", () => Results.Ok(new
{
    any = host.Lights.Any,
    down = host.Lights.IsDown,
    error = cinema.LastError,
    providers = host.Lights.Providers.Where(p => p.Available).Select(p => new { p.Id, p.Name, p.Summary, pairing = p.Pairing.ToString().ToLowerInvariant(), p.PairHint }),
    links = host.Lights.Links.Select(l => new { key = l.Key, l.Provider, l.Address, l.Name, l.Targets, providerName = host.Lights.Provider(l.Provider)?.Name ?? l.Provider }),
}));

app.MapPost("/api/lights/discover", async (LightsProviderBody b, CancellationToken ct) =>
{
    if (host.Lights.Provider(b.Provider) is not { Available: true } p)
    {
        return Results.NotFound();
    }
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    cts.CancelAfter(TimeSpan.FromSeconds(8));
    try
    {
        return Results.Ok(await p.DiscoverAsync(cts.Token));
    }
    catch (Exception e) when (e is OperationCanceledException or HttpRequestException or System.Net.Sockets.SocketException)
    {
        return Results.Ok(Array.Empty<FoundDevice>());
    }
});

app.MapPost("/api/lights/pair", async (LightsPairBody b, CancellationToken ct) =>
{
    if (host.Lights.Provider(b.Provider) is not { Available: true } p)
    {
        return Results.NotFound();
    }
    var address = (b.Address ?? "").Trim();
    if (address.Length == 0)
    {
        return Results.Json(new { error = "Enter the address." }, statusCode: 400);
    }
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    cts.CancelAfter(TimeSpan.FromSeconds(15));
    try
    {
        LightLink link;
        if (p.Pairing == PairKind.Token)
        {
            if (string.IsNullOrWhiteSpace(b.Token))
            {
                return Results.Json(new { error = "Paste the access token." }, statusCode: 400);
            }
            link = new LightLink { Provider = p.Id, Address = address, Name = b.Name ?? p.Name, Token = b.Token.Trim() };
        }
        else
        {
            link = await p.PairAsync(new FoundDevice(p.Id, address, b.Name ?? p.Name, b.DeviceId), cts.Token);
        }
        var targets = await p.TargetsAsync(link, cts.Token);
        link = host.Lights.Save(link);
        return Results.Ok(new { status = "linked", key = link.Key, targets });
    }
    catch (PairPendingException e)
    {
        return Results.Ok(new { status = "pending", message = e.Message });
    }
    catch (Exception e) when (e is LightsException or OperationCanceledException or HttpRequestException or System.Net.Sockets.SocketException or FormatException)
    {
        return Results.Json(new { error = e is OperationCanceledException ? "No answer from that address." : e.Message }, statusCode: 422);
    }
});

app.MapGet("/api/lights/targets", async (string key, CancellationToken ct) =>
{
    if (host.Lights.Link(key) is not { } link || host.Lights.Provider(link.Provider) is not { } p)
    {
        return Results.NotFound();
    }
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    cts.CancelAfter(TimeSpan.FromSeconds(10));
    try
    {
        return Results.Ok(new { targets = await p.TargetsAsync(link, cts.Token), chosen = link.Targets });
    }
    catch (Exception e) when (e is LightsException or OperationCanceledException or HttpRequestException or System.Net.Sockets.SocketException)
    {
        return Results.Json(new { error = e is OperationCanceledException ? "No answer from the lights." : e.Message }, statusCode: 422);
    }
});

app.MapPut("/api/lights/targets", (LightsTargetsBody b) =>
{
    if (host.Lights.Link(b.Key) is not { } link)
    {
        return Results.NotFound();
    }
    host.Lights.Save(link with { Targets = b.Targets?.ToList() ?? [] });
    return Results.Ok();
});

app.MapDelete("/api/lights", (string key) =>
{
    host.Lights.Remove(key);
    return Results.Ok();
});

app.MapPost("/api/lights/test", async (LightsKeyBody b) =>
{
    if (host.Lights.Link(b.Key) is not { } link)
    {
        return Results.NotFound();
    }
    var err = await cinema.TestAsync(link);
    return err == null ? Results.Ok() : Results.Json(new { error = err }, statusCode: 422);
});

app.MapPost("/api/surprise", (SurpriseBody b) =>
    host.Library.Surprise(Random.Shared, b.Movies ?? true, b.Shows ?? true, b.MaxMinutes) is { } s ? Results.Ok(map.Item(s)) : Results.NotFound());

app.MapPost("/api/refresh", async () =>
{
    await Task.WhenAll(host.Plex.RefreshAllAsync(), host.Jellyfin.RefreshAllAsync());
    return Results.Ok();
});

app.MapGet("/api/img/{key}", async (string key, HttpContext ctx) =>
{
    var img = await images.GetAsync(key, ctx.RequestAborted);
    if (img is not { } f)
    {
        return Results.NotFound();
    }
    ctx.Response.Headers.CacheControl = "private, max-age=2592000, immutable";
    return Results.File(f.Path, f.Type, enableRangeProcessing: false);
});

// ---------------- settings ----------------

app.MapGet("/api/settings", () => Results.Ok(new { app = host.Settings, web = webSettings }));
app.MapPut("/api/settings", (SettingsBody b) =>
{
    if (b.App != null)
    {
        host.SaveSettings(b.App);
        host.ApplyDemo(b.App.DemoLibrary);
    }
    if (b.Web != null)
    {
        webSettings = b.Web;
        webSettings.Save(webSettingsFile);
    }
    return Results.Ok(new { app = host.Settings, web = webSettings });
});

// ---------------- Plex ----------------

var plexPins = new ConcurrentDictionary<long, PinState>();
app.MapPost("/api/plex/pin", async (CancellationToken ct) =>
{
    var pin = await host.Plex.Client.CreatePinAsync(ct);
    var state = new PinState();
    plexPins[pin.Id] = state;
    _ = Task.Run(async () =>
    {
        try
        {
            var token = await host.Plex.WaitForLinkAsync(pin, CancellationToken.None);
            if (token == null)
            {
                state.Status = "expired";
                return;
            }
            state.Servers = await host.Plex.SignInAsync(token);
            state.Status = "linked";
            // One server (the usual case): use it straight away.
            if (state.Servers.Count == 1)
            {
                await host.Plex.UseServersAsync(state.Servers);
                state.Status = "done";
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            state.Status = "error";
            state.Error = e.Message;
        }
    });
    return Results.Ok(new { id = pin.Id, code = pin.Code, url = "https://plex.tv/link", expires = pin.Expires });
});

app.MapGet("/api/plex/pin/{id:long}", (long id) => plexPins.TryGetValue(id, out var s)
    ? Results.Ok(new { status = s.Status, error = s.Error, servers = s.Servers.Select(x => new { x.MachineId, x.Name, x.Owned }) })
    : Results.NotFound());

app.MapGet("/api/plex/servers", async (CancellationToken ct) =>
{
    var servers = await host.Plex.ServersAsync(ct);
    var used = host.Plex.Account.Servers.Select(s => s.MachineId).ToHashSet();
    return Results.Ok(servers.Select(s => new { s.MachineId, s.Name, s.Owned, used = used.Contains(s.MachineId) }));
});

app.MapPost("/api/plex/servers", async (ServersBody b, CancellationToken ct) =>
{
    var servers = await host.Plex.ServersAsync(ct);
    await host.Plex.UseServersAsync(servers.Where(s => b.Ids.Contains(s.MachineId)), ct);
    return Results.Ok();
});

app.MapPost("/api/plex/signout", () =>
{
    host.Plex.SignOut();
    return Results.Ok();
});

// ---------------- Jellyfin ----------------

app.MapPost("/api/jellyfin/find", async (UrlBody b, CancellationToken ct) =>
{
    try
    {
        var info = await host.Jellyfin.Client.FindServerAsync(b.Url ?? "", ct);
        var qc = await host.Jellyfin.Client.QuickConnectEnabledAsync(info.Url, ct);
        return Results.Ok(new { info.Url, info.Id, info.Name, info.Version, quickConnect = qc });
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or UriFormatException or InvalidOperationException)
    {
        return Results.Json(new { error = "No Jellyfin server answered at that address." }, statusCode: 400);
    }
});

app.MapPost("/api/jellyfin/login", async (JellyfinLoginBody b, CancellationToken ct) =>
{
    try
    {
        var info = await host.Jellyfin.Client.FindServerAsync(b.Url, ct);
        var login = await host.Jellyfin.Client.AuthenticateAsync(info.Url, b.User, b.Password ?? "", ct);
        await host.Jellyfin.AddServerAsync(info, login, ct);
        return Results.Ok();
    }
    catch (JellyfinAuthException)
    {
        return Results.Json(new { error = "Wrong user name or password." }, statusCode: 400);
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
    {
        return Results.Json(new { error = e.Message }, statusCode: 400);
    }
});

var quickConnects = new ConcurrentDictionary<string, PinState>();
app.MapPost("/api/jellyfin/quickconnect", async (UrlBody b, CancellationToken ct) =>
{
    var info = await host.Jellyfin.Client.FindServerAsync(b.Url ?? "", ct);
    var code = await host.Jellyfin.Client.InitiateQuickConnectAsync(info.Url, ct);
    var state = new PinState();
    var key = Guid.NewGuid().ToString("N");
    quickConnects[key] = state;
    _ = Task.Run(async () =>
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            var login = await host.Jellyfin.WaitForQuickConnectAsync(info, code, cts.Token);
            if (login == null)
            {
                state.Status = "expired";
                return;
            }
            await host.Jellyfin.AddServerAsync(info, login);
            state.Status = "done";
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException)
        {
            state.Status = "expired";
            state.Error = e.Message;
        }
    });
    return Results.Ok(new { id = key, code = code.Code });
});
app.MapGet("/api/jellyfin/quickconnect/{id}", (string id) =>
    quickConnects.TryGetValue(id, out var s) ? Results.Ok(new { status = s.Status, error = s.Error }) : Results.NotFound());

app.MapDelete("/api/sources", (string id) =>
{
    if (host.Plex.Sources.FirstOrDefault(s => s.Id == id) is { } p)
    {
        host.Plex.RemoveServer(p.Entry.MachineId);
        return Results.Ok();
    }
    if (host.Jellyfin.Sources.FirstOrDefault(s => s.Id == id) is { } j)
    {
        host.Jellyfin.RemoveServer(j.Entry.ServerId);
        return Results.Ok();
    }
    return Results.NotFound();
});

// ---------------- playback ----------------

app.MapPost("/api/play", async (PlayRequest req, HttpContext ctx) =>
{
    var res = await streams.StartAsync(req, Dev(ctx).Id, ctx.RequestAborted);
    return res == null ? Results.Json(new { error = "This title can't be played right now." }, statusCode: 422) : Results.Ok(res);
});

app.MapDelete("/api/play/{sid}", (string sid) =>
{
    streams.Stop(sid);
    return Results.Ok();
});

// Subtitle search: through the item's server (OpenSubtitles on Plex, Jellyfin's subtitle plugins).
var subResults = new ConcurrentDictionary<string, (string ItemId, SubtitleResult Result)>();
app.MapGet("/api/subsearch", async (string id, string? lang, CancellationToken ct) =>
{
    if (host.Library.Find(id) is not { } item || host.Library.Sources.FirstOrDefault(s => s.Id == item.SourceId) is not { } src || !src.CanSearchSubtitles(item))
    {
        return Results.Json(new { error = "This title's server can't search for subtitles." }, statusCode: 400);
    }
    var language = string.IsNullOrWhiteSpace(lang) ? host.Settings.SubtitleLanguages.FirstOrDefault() ?? "en" : lang;
    try
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(20));
        var found = await src.SearchSubtitlesAsync(item, language, cts.Token);
        foreach (var r in found)
        {
            subResults[r.Id] = (item.Id, r);
        }
        return Results.Ok(found.Select(r => new { id = r.Id, title = r.Title, provider = r.Provider, language = r.Language, score = r.Score, hearingImpaired = r.HearingImpaired, downloads = r.Downloads }));
    }
    catch (SubtitleException e)
    {
        return Results.Json(new { error = e.Message }, statusCode: 502);
    }
    catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException)
    {
        return Results.Json(new { error = $"{src.Name} didn't answer the subtitle search." }, statusCode: 502);
    }
});

app.MapPost("/api/subsearch/fetch", async (SubFetchBody b, CancellationToken ct) =>
{
    if (streams.Get(b.Session) is not { } session || !subResults.TryGetValue(b.Result, out var hit) || host.Library.Find(hit.ItemId) is not { } item ||
        host.Library.Sources.FirstOrDefault(s => s.Id == item.SourceId) is not { } src)
    {
        return Results.NotFound();
    }
    try
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(30));
        var path = await src.FetchSubtitleAsync(item, hit.Result, cts.Token);
        if (path == null || await streams.AddExternalAsync(session, path, hit.Result.Language, hit.Result.Title, cts.Token) is not { } track)
        {
            return Results.Json(new { error = "That subtitle couldn't be downloaded." }, statusCode: 502);
        }
        return Results.Ok(track);
    }
    catch (SubtitleException e)
    {
        return Results.Json(new { error = e.Message }, statusCode: 502);
    }
    catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
    {
        return Results.Json(new { error = $"{src.Name} couldn't send that subtitle." }, statusCode: 502);
    }
});

app.MapGet("/api/subs/{sid}/{index:int}", async (string sid, int index, CancellationToken ct) =>
{
    if (streams.Get(sid) is not { } s || await streams.SubtitleAsync(s, index, ct) is not { } f)
    {
        return Results.NotFound();
    }
    return Results.File(f.Path, f.Type);
});

app.MapGet("/stream/{sid}/direct", async (string sid, HttpContext ctx) =>
{
    if (streams.Get(sid) is not { Mode: "direct" } s)
    {
        ctx.Response.StatusCode = 404;
        return;
    }
    await streams.ProxyDirectAsync(s, ctx);
});

app.MapGet("/stream/{sid}/p", async (string sid, string u, HttpContext ctx) =>
{
    if (streams.Get(sid) is not { Mode: "server" } s)
    {
        ctx.Response.StatusCode = 404;
        return;
    }
    await streams.ProxyHlsAsync(s, u, ctx);
});

app.MapGet("/stream/{sid}/{file}", (string sid, string file, HttpContext ctx) =>
{
    if (streams.Get(sid) is not { } s || file.Contains("..", StringComparison.Ordinal) || file.Contains('/'))
    {
        return Results.NotFound();
    }
    var path = Path.Combine(s.Dir, file);
    if (!File.Exists(path))
    {
        return Results.NotFound();
    }
    ctx.Response.Headers.CacheControl = "no-cache";
    var type = file.EndsWith(".m3u8", StringComparison.Ordinal) ? "application/vnd.apple.mpegurl" : "video/mp4";
    if (file.EndsWith(".m3u8", StringComparison.Ordinal))
    {
        // Until ffmpeg finishes, the playlist is an EVENT playlist that keeps growing.
        return Results.Text(File.ReadAllText(path), type);
    }
    return Results.File(path, type, enableRangeProcessing: true);
});

// ---------------- updates ----------------

app.MapGet("/api/update", async (bool? check) =>
{
    if (check == true || updater.CheckedAt == null)
    {
        await updater.CheckAsync();
    }
    return Results.Ok(new
    {
        current = updater.Current,
        latest = updater.Latest,
        available = updater.UpdateAvailable,
        canSelfUpdate = updater.CanSelfUpdate,
        install = opts.InstallKind,
        checkedAt = updater.CheckedAt,
        error = updater.LastError,
    });
});

app.MapPost("/api/update", async () =>
{
    var error = await updater.ApplyAsync();
    return error == null ? Results.Ok(new { restarting = true }) : Results.Json(new { error }, statusCode: 409);
});

app.MapGet("/api/log", () =>
{
    var file = AppLog.FilePath;
    if (file == null || !File.Exists(file))
    {
        return Results.Text("");
    }
    using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    using var sr = new StreamReader(fs);
    var lines = sr.ReadToEnd().Split('\n');
    return Results.Text(string.Join('\n', lines.TakeLast(400)), "text/plain");
});

// ---------------- the app ----------------

app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(EnsureDir(opts.WebRoot)) });
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(opts.WebRoot),
    OnPrepareResponse = ctx =>
    {
        var name = ctx.File.Name;
        ctx.Context.Response.Headers.CacheControl = name is "index.html" or "sw.js" or "manifest.webmanifest" ? "no-cache" : "public, max-age=31536000, immutable";
    },
});
app.MapFallback((HttpContext ctx) =>
{
    var path = ctx.Request.Path.Value ?? "";
    if (path.StartsWith("/api/", StringComparison.Ordinal) || path.StartsWith("/stream/", StringComparison.Ordinal))
    {
        return Results.NotFound();
    }
    var index = Path.Combine(opts.WebRoot, "index.html");
    ctx.Response.Headers.CacheControl = "no-cache";
    return File.Exists(index) ? Results.File(index, "text/html; charset=utf-8") : Results.Text("Lightcone Web: the app isn't built (web/app: npm run build).", "text/plain");
});

app.Lifetime.ApplicationStopping.Register(() =>
{
    streams.Dispose();
    refreshTimer.Dispose();
});

AppLog.Info($"web: Lightcone Web {updater.Current} on {opts.Bind}:{opts.Port}, data in {opts.DataDir}");
Console.WriteLine($"Lightcone Web {updater.Current} listening on http://{opts.Bind}:{opts.Port}");
await app.RunAsync();
return 0;

object TicketDto(Lightcone.Host.Cinema.Ticket t) => new
{
    t.ItemId, t.Title, t.Year, poster = t.PosterUrl == null ? null : images.Link(t.PosterUrl), t.When, t.Runtime, t.Seat, t.Number, t.Stars, t.Genre, t.Director,
};

async Task<TriviaFact?> TriviaFor(MediaItem item, CancellationToken ct)
{
    if (!host.Settings.Trivia || !Trivia.Applies(item))
    {
        return null;
    }
    try
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(host.Trivia.IsCached(item) ? 2 : 4));
        return await host.Trivia.GetAsync(item, cts.Token);
    }
    catch (Exception e) when (e is OperationCanceledException or HttpRequestException or JsonException)
    {
        return null;
    }
}

static string EnsureDir(string dir)
{
    Directory.CreateDirectory(dir);
    return dir;
}

internal sealed class PinState
{
    public volatile string Status = "waiting";
    public string? Error;
    public IReadOnlyList<PlexServer> Servers = [];
}

internal sealed record PairBody(string? Code, string? Name);
internal sealed record NameBody(string? Name);
internal sealed record IdFlagBody(string Id, bool On);
internal sealed record RemoteAddBody(string? Address, string? Pin, string? Name);
internal sealed record RemoteCmdBody(string? C, string? T);
internal sealed record CastBody(string Id, string Target, double Position);
internal sealed record CastControlBody(string Target, string Command);
internal sealed record SubFetchBody(string Session, string Result);
internal sealed record ProgressBody(string Id, double Position, double? Duration, string? State, bool? PreShow = null);
internal sealed record RateBody(string Id, int Stars);
internal sealed record LightsProviderBody(string Provider);
internal sealed record LightsPairBody(string Provider, string? Address, string? Name, string? DeviceId, string? Token);
internal sealed record LightsTargetsBody(string Key, string[]? Targets);
internal sealed record LightsKeyBody(string Key);
internal sealed record SurpriseBody(bool? Movies, bool? Shows, int? MaxMinutes);
internal sealed record SettingsBody(AppSettings? App, WebSettings? Web);
internal sealed record ServersBody(List<string> Ids);
internal sealed record UrlBody(string? Url);
internal sealed record JellyfinLoginBody(string Url, string User, string? Password);

internal static class Cli
{
    public static async Task<int> PairAsync(WebOptions opts, string keyFile)
    {
        if (!File.Exists(keyFile))
        {
            Console.Error.WriteLine($"No admin key at {keyFile}. Is Lightcone Web running with this data folder (LIGHTCONE_DATA)?");
            return 1;
        }
        using var http = new HttpClient();
        using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{opts.Port}/api/pair/admin");
        req.Headers.Add("X-Admin-Key", File.ReadAllText(keyFile).Trim());
        try
        {
            using var res = await http.SendAsync(req);
            if (!res.IsSuccessStatusCode)
            {
                Console.Error.WriteLine($"The server said {(int)res.StatusCode}.");
                return 1;
            }
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var code = doc.RootElement.GetProperty("code").GetString();
            var minutes = doc.RootElement.GetProperty("minutes").GetInt32();
            Console.WriteLine($"Pairing code: {code}" + (minutes > 0 ? $"  (valid {minutes} minutes)" : ""));
            return 0;
        }
        catch (HttpRequestException e)
        {
            Console.Error.WriteLine($"Lightcone Web isn't answering on port {opts.Port}: {e.Message}");
            return 1;
        }
    }
}
