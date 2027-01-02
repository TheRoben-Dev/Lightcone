using System.Collections.Concurrent;
using System.Text.Json;
using Lightcone.Host;
using Lightcone.Host.Jellyfin;
using Lightcone.Host.Cinema;
using Lightcone.Host.Library;
using Lightcone.Host.Lights;
using Lightcone.Host.Plex;
using Lightcone.Web;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http.Json;

var opts = WebOptions.FromEnvironment();
Directory.CreateDirectory(opts.DataDir);
var adminKeyFile = Path.Combine(opts.DataDir, "admin.key");

// `lightcone-server pair` asks the running server for a pairing code (with the admin key).
if (args is ["pair", ..])
{
    return await Cli.PairAsync(opts, adminKeyFile);
}
if (args is ["reset-password", var resetUser, ..])
{
    return await Cli.ResetPasswordAsync(opts, adminKeyFile, resetUser);
}
if (args is ["version", ..] or ["--version", ..])
{
    var info = typeof(WebOptions).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion;
    Console.WriteLine((info ?? "0.1.0").Split('+')[0]);
    return 0;
}

AppLog.Echo = Console.WriteLine;   // docker logs lightcone-server
AppLog.Open(opts.LogsDir);
var http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AutomaticDecompression = System.Net.DecompressionMethods.All })
{
    Timeout = TimeSpan.FromMinutes(5),
};
http.DefaultRequestHeaders.UserAgent.ParseAdd("lightcone-server");
// A thread that waits for a NAS is a thread less for everyone else, and .NET adds new ones slowly.
ThreadPool.GetMinThreads(out _, out var ioThreads);
ThreadPool.SetMinThreads(128, ioThreads);
Drives.Watch();
var webSettingsFile = Path.Combine(opts.DataDir, "web.json");
var webSettings = WebSettings.Load(webSettingsFile);
var pairing = new Pairing(Path.Combine(opts.DataDir, "devices.json"));
var accounts = new AccountStore(Path.Combine(opts.DataDir, "accounts.json"));
var images = new Images(opts.CacheDir, http);
var updater = new WebUpdater(http, opts, () => webSettings);
var adminKey = Pairing.AdminKey(adminKeyFile);
var server = ServerOptions.FromEnvironment();
var jellyfin = new JellyfinAdmin(server.JellyfinUrl, opts.DataDir, http);
var onlineSubtitles = new OnlineSubtitles(jellyfin);
var households = new Households(opts, images, http, jellyfin);
var hostHelper = new HostHelper(server.HelperSocket);
var ingest = new Ingest(server, jellyfin, households, Path.Combine(opts.DataDir, "inbox.json"));
var monitorTokens = new MonitorTokens(Path.Combine(opts.DataDir, "monitor-tokens.json"));
var tmdb = new Tmdb(http, opts.DataDir, opts.CacheDir, server.MetadataLanguage, server.MetadataCountry,
    Environment.GetEnvironmentVariable("LIGHTCONE_TMDB_API"), Environment.GetEnvironmentVariable("LIGHTCONE_TMDB_IMAGES"));
var push = new WebPush(http, opts.DataDir);
var notices = new Notices(Path.Combine(opts.DataDir, "notices.json"));
var messages = new Messages(Path.Combine(opts.DataDir, "messages"));
notices.MoveSent((to, n) =>
{
    if (n.People is [var from, ..] && accounts.Get(from) != null && accounts.Get(to) != null)
    {
        messages.Import(to, from, n);
    }
});
var discover = new Discover(tmdb, new Requests(Path.Combine(opts.DataDir, "requests.json")), push, accounts, pairing, households, notices);
var animeLists = new AnimeLists(http, opts.DataDir, opts.CacheDir, Environment.GetEnvironmentVariable("LIGHTCONE_ANIME_LISTS"));
var anime = new Anime(animeLists, tmdb, discover, opts.CacheDir);
households.Opened = anime.Attach;
animeLists.Changed += () =>
{
    foreach (var h in households.Loaded)
    {
        h.Host.Library.NotifyChanged();
    }
};
var clips = new Clips(opts.DataDir, ingest.Own, ingest.OwnDir);
var clipKeys = new ClipKeys(Path.Combine(opts.DataDir, "clip-keys.json"));
var social = new Social(opts.DataDir);
clips.Start();
ServerContext? ctxs = null;
var googleCast = new GoogleCast(opts, hostHelper, http)
{
    Settle = discover.SettleAsync,
    Heard = (account, device, item, position, duration, state) => WatchingApi.Heard(ctxs!, account, device, item, position, duration, state, cast: true),
};
ctxs = new ServerContext(opts, server, accounts, pairing, households, jellyfin, hostHelper, ingest, images, webSettings, http, monitorTokens, clips, clipKeys, social, push, notices, messages, new Guesses(Path.Combine(opts.DataDir, "guesses.json")), new Parties(), new Swipes(), new Live(), new Watching(), discover,
    new Polls(Path.Combine(opts.DataDir, "polls.json")), new Reports(Path.Combine(opts.DataDir, "reports.json")), new Space(jellyfin, accounts),
    new Awards(Path.Combine(opts.DataDir, "awards.json")), new Episodes(Path.Combine(opts.DataDir, "episode-talk.json")), new Marks(Path.Combine(opts.DataDir, "film-marks.json")), new SharedLists(Path.Combine(opts.DataDir, "shared-lists.json")), new Scenes(opts.DataDir),
    new Shrinker(Path.Combine(opts.DataDir, "shrink.json"), server.HwAccel, new ShrinkWorld(() => ctxs!)),
    new CheckUp(Path.Combine(opts.DataDir, "checkup.json"), new CheckWorld(() => ctxs!, tmdb)),
    new Intros(Path.Combine(opts.DataDir, "intros.json"), new IntroWorld(() => ctxs!, new CheckWorld(() => ctxs!, tmdb))),
    new Mover(Path.Combine(opts.DataDir, "moves.json"), new MoveWorld(() => ctxs!)) { Beat = TimeSpan.FromSeconds(int.TryParse(Environment.GetEnvironmentVariable("LIGHTCONE_MOVE_BEAT"), out var beat) && beat > 0 ? beat : 5) }, animeLists);
households.Moved = ctxs.Mover.Now;
households.Made = h => IntrosApi.Attach(ctxs, h.Host.Library, h.Streams.ProbeOf);

MessagesApi.TidyScenes(ctxs);

if (!accounts.Any)
{
    var code = pairing.CurrentCode ?? pairing.NewCode();
    Console.WriteLine();
    Console.WriteLine($"  Lightcone Server is starting. Open http://<this-server>:{opts.Port} in a browser to set it up.");
    Console.WriteLine($"  Your setup code: {code}");
    Console.WriteLine();
    AppLog.Info($"server: not set up yet; setup code {code}");
}

var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.UseUrls($"http://{opts.Bind}:{opts.Port}");
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 256L * 1024 * 1024);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.Configure<JsonOptions>(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
});
// A library of a few thousand titles is megabytes of JSON, and phones often reach this over a slow
// link. Lists and the app's own files go out compressed; pictures, video and Jellyfin's answers don't.
builder.Services.AddResponseCompression(o => o.MimeTypes =
    ["application/json", "text/html", "text/css", "text/javascript", "application/javascript", "image/svg+xml", "font/ttf", "application/x-font-ttf"]);
var app = builder.Build();

jellyfin.BecameReady += () =>
{
    _ = Task.Run(async () =>
    {
        await EnsureDefaultLibrariesAsync();
        await households.EnsureAllSignedInAsync();
        foreach (var a in accounts.All.Where(a => a.JellyfinUserId.Length > 0))
        {
            try
            {
                await jellyfin.AllowSubtitlesAsync(a.JellyfinUserId, CancellationToken.None);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException)
            {
                AppLog.Warn($"server: couldn't let {a.Username} search for subtitles: {e.Message}");
            }
        }
    });
    ingest.Start();
};

// First start: Movies and Shows libraries on the folders the installer made (once; removing them later sticks).
async Task EnsureDefaultLibrariesAsync()
{
    var marker = Path.Combine(opts.DataDir, "libraries.created");
    if (File.Exists(marker))
    {
        return;
    }
    try
    {
        var existing = await jellyfin.LibrariesAsync(CancellationToken.None);
        if (existing.GetArrayLength() == 0)
        {
            foreach (var (name, type, folder) in new[] { ("Movies", "movies", "Movies"), ("Shows", "tvshows", "Shows") })
            {
                var dir = Path.Combine(server.MediaDir, folder);
                Directory.CreateDirectory(dir);
                await jellyfin.AddLibraryAsync(name, type, [dir], CancellationToken.None);
            }
            AppLog.Info("server: made the Movies and Shows libraries");
        }
        File.WriteAllText(marker, DateTime.UtcNow.ToString("O"));
    }
    catch (Exception e)
    {
        AppLog.Warn($"server: couldn't make the default libraries: {e.GetType().Name}: {e.Message}");
    }
}
_ = Task.Run(() => jellyfin.RunAsync(server.MetadataLanguage, server.MetadataCountry, server.HwAccel, CancellationToken.None));
if (hostHelper.Available)
{
    // Docker installs: the host helper pulls the new images and recreates the stack (it outlives this container).
    updater.External = async (version, channel) =>
    {
        try
        {
            await hostHelper.CallAsync("update", new { version, channel }, TimeSpan.FromMinutes(10));
            return null;
        }
        catch (HostHelperException e)
        {
            return e.Message;
        }
    };
}
_ = Task.Run(() => updater.LoopAsync(() => clips.Busy || ctxs.Scenes.Busy || households.Loaded.Any(h => h.Streams.Busy), CancellationToken.None));

app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/stream") && !ctx.Request.Path.StartsWithSegments("/jellyfin"), b => b.UseResponseCompression());

// ---------------- security ----------------

// Which build of the app the server has now, on every answer: a page of an older one loads itself again (renew.ts).
var appBuild = File.Exists(Path.Combine(opts.WebRoot, "index.html"))
    ? System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(opts.WebRoot, "index.html")), @"/assets/(index-[\w-]+\.js)").Groups[1].Value
    : "";

var jellyfinProxy = new JellyfinProxy(jellyfin, pairing, accounts, http);
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path.Value ?? "";
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    // The native app talks to Jellyfin through here, with the Jellyfin token it was given at pairing.
    if (path.StartsWith("/jellyfin/", StringComparison.Ordinal) || path == "/jellyfin")
    {
        await jellyfinProxy.HandleAsync(ctx);
        return;
    }
    var api = path.StartsWith("/api/", StringComparison.Ordinal) || path.StartsWith("/stream/", StringComparison.Ordinal);
    if (api && appBuild.Length > 0)
    {
        ctx.Response.Headers["X-Lightcone-App"] = appBuild;
    }
    if (!api || ServerContext.IsOpen(path))
    {
        await next();
        return;
    }
    // Monitor tokens (read-only keys for dashboards) open the GET stats endpoints and nothing else.
    if (BearerOf(ctx) is { } bearer && bearer.StartsWith(MonitorTokens.TokenPrefix, StringComparison.Ordinal))
    {
        if (!Stats.IsStatsPath(path) || !HttpMethods.IsGet(ctx.Request.Method))
        {
            ctx.Response.StatusCode = 403;
            await ctx.Response.WriteAsJsonAsync(new { error = "A monitor token only reads /api/stats." });
            return;
        }
        if (monitorTokens.Check(bearer, ctx.Connection.RemoteIpAddress?.ToString()) is not { } monitor)
        {
            ctx.Response.StatusCode = 401;
            await ctx.Response.WriteAsJsonAsync(new { error = "bad-token" });
            return;
        }
        ctx.Items["monitor"] = monitor;
        ctx.Response.Headers.CacheControl = "no-store";
        await next();
        return;
    }
    // Clip keys (Savefile) send clips for the person who made them, and open nothing else.
    if (BearerOf(ctx) is { } clipBearer && clipBearer.StartsWith(ClipKeys.TokenPrefix, StringComparison.Ordinal))
    {
        ctx.Response.Headers.CacheControl = "no-store";
        if (clipKeys.Check(clipBearer) is not { } clipKey || accounts.Get(clipKey.AccountId) is not { } sender)
        {
            ctx.Response.StatusCode = 401;
            await ctx.Response.WriteAsJsonAsync(new { error = "This app isn't connected any more. Make a new code in Lightcone under Settings › Game clips." });
            return;
        }
        if (!ClipKeys.Allows(ctx.Request.Method, path))
        {
            ctx.Response.StatusCode = 403;
            await ctx.Response.WriteAsJsonAsync(new { error = "This key only sends game clips." });
            return;
        }
        ctx.Items["clipKey"] = clipKey;
        ctx.Items["account"] = sender;
        await next();
        return;
    }
    var device = pairing.Check(ctx.Request.Cookies[Pairing.Cookie]) ?? pairing.Check(BearerOf(ctx));
    if (device == null)
    {
        ctx.Response.StatusCode = 401;
        await ctx.Response.WriteAsJsonAsync(new { error = "not-paired" });
        return;
    }
    ctx.Items["device"] = device;
    var account = accounts.Get(device.AccountId);
    if (account == null)
    {
        if (!ServerContext.IsSignedOutPath(path))
        {
            ctx.Response.StatusCode = 401;
            await ctx.Response.WriteAsJsonAsync(new { error = "no-account" });
            return;
        }
        await next();
        return;
    }
    if (account.NeedsPassword && !ServerContext.IsPasswordPath(path))
    {
        ctx.Response.StatusCode = 403;
        await ctx.Response.WriteAsJsonAsync(new { error = "set-password" });
        return;
    }
    if (ServerContext.IsAdminPath(path, ctx.Request.Method) && !account.IsAdmin)
    {
        ctx.Response.StatusCode = 403;
        await ctx.Response.WriteAsJsonAsync(new { error = "Only the server's owner or an admin can do that." });
        return;
    }
    ctx.Items["account"] = account;
    Cur.Value = households.Get(account);
    try
    {
        await next();
    }
    catch (Exception e) when (e is HttpRequestException or HostHelperException or TmdbException && !ctx.Response.HasStarted)
    {
        // Jellyfin or the host helper said no: tell the page why instead of a bare 500.
        AppLog.Warn($"server: {ctx.Request.Method} {path}: {e.Message}");
        ctx.Response.StatusCode = 502;
        await ctx.Response.WriteAsJsonAsync(new { error = e.Message });
    }
});

static string? BearerOf(HttpContext ctx) =>
    ctx.Request.Headers.Authorization.ToString() is { } h && h.StartsWith("Bearer ", StringComparison.Ordinal) ? h[7..].Trim() : null;

static PairedDevice Dev(HttpContext ctx) => (PairedDevice)ctx.Items["device"]!;

// Pairing, accounts, devices, setup and the admin API: ServerApi.cs.

// ---------------- library ----------------

app.MapGet("/api/state", () => Results.Ok(new
{
    version = updater.Current,
    jellyfin = new { state = jellyfin.State, error = jellyfin.Error },
    sources = Cur.Host.Library.Sources.Where(s => s.Id is not (MediaLibrary.WatchlistSourceId or MediaLibrary.CollectionSourceId))
        .Select(s => new { s.Id, s.Name, s.Type, s.Status, s.Online, items = s.Items.Count }),
    plex = new { signedIn = Cur.Host.Plex.Account.SignedIn, name = Cur.Host.Plex.Account.Name },
    libraryVersion = Cur.Host.Library.StateVersion,
}));

// No Ticket box row here: the site keeps the tickets on its Scrapbook page (the native app still shows it).
app.MapGet("/api/home", () => Results.Ok(Cur.Host.Library.HomeRows(Cur.Host.Settings.HomeOrder, Cur.Host.Settings.HomeHidden)
    .Where(r => r.Id != "tickets").Select(Cur.Map.Row)));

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
        // Anime has a page of its own.
        items = Cur.Map.Items(Cur.Host.Library.Section(k, sk, desc ?? false, wf).Where(i => !Cur.Host.Library.IsAnime(i))),
        shelves = k is MediaKind.Movie or MediaKind.Show ? Cur.Host.Library.CollectionShelves(k).Select(Cur.Map.Row) : [],
        sorts = Enum.GetNames<SortKey>(),
        filters = Enum.GetNames<WatchFilter>(),
    });
});

app.MapGet("/api/item", async (string id, CancellationToken ct) =>
{
    if (Discover.IsDatabaseId(id))
    {
        return await discover.PageAsync(id, ct);
    }
    var item = Cur.Host.Library.Find(id);
    if (item is { IsMusic: true })
    {
        return Results.NotFound();
    }
    if (item == null)
    {
        // A trailer or other extra: just the item, to play.
        return Cur.H.Extras.Find(id) is { } extra ? Results.Ok(new { item = Cur.Map.Item(extra) }) : Results.NotFound();
    }
    ItemDetails? details = null;
    try
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(6));
        details = item.Kind is MediaKind.Movie or MediaKind.Show ? await Cur.Host.Library.DetailsAsync(item, cts.Token) : null;
    }
    catch (Exception e) when (e is OperationCanceledException or HttpRequestException or JsonException)
    {
    }
    IReadOnlyList<MediaItem> similar = [];
    try
    {
        if (Cur.Host.Library.Sources.FirstOrDefault(s => s.Id == item.SourceId) is { } src && item.Kind is MediaKind.Movie or MediaKind.Show)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            similar = (await src.SimilarAsync(item, cts.Token)).Select(Cur.Host.Library.Find).OfType<MediaItem>().Take(20).ToList();
        }
    }
    catch (Exception e) when (e is OperationCanceledException or HttpRequestException or JsonException)
    {
    }
    var show = item.Kind == MediaKind.Episode && item.ParentId != null ? Cur.Host.Library.Find(item.ParentId) : null;
    return Results.Ok(new
    {
        item = Cur.Map.Item(item),
        show = show == null ? null : Cur.Map.Item(show),
        seasons = item.Kind == MediaKind.Show ? Cur.Host.Library.Seasons(item).Select(Cur.Map.Season) : null,
        children = item.Kind is MediaKind.Collection ? Cur.Map.Items(Cur.Host.Library.CollectionItems(item.Id)) : null,
        nextEpisode = item.Kind is MediaKind.Episode && Cur.Host.Library.NextAfter(item) is { } ne ? Cur.Map.Item(ne) : null,
        next = item.Kind is MediaKind.Show or MediaKind.Collection && Cur.Host.Library.NextToPlay(item) is { } n ? Cur.Map.Item(n) : null,
        people = details?.People.Take(30).Select(Cur.Map.Person),
        extras = details?.Extras.Take(12).Select(e => Cur.Map.Extra(e, _ => Cur.H.Extras.Register(item, e).Id)),
        similar = Cur.Map.Items(similar),
        series = item.Kind is MediaKind.Movie ? Cur.Map.Items(Cur.Host.Library.SeriesWith(item)) : null,
        markers = item.Playable ? Cur.Host.Library.MarkersOf(item) : null,
        canCast = Cur.Host.Library.CanCast(item) || item is { Playable: true, Kind: MediaKind.Movie or MediaKind.Episode },
        recap = RecapFor(item),
        trivia = await TriviaFor(item, ct),
    });
});

app.MapGet("/api/search", (string q) => Results.Ok(Cur.Map.Items(Cur.Host.Library.Search(q))));
app.MapGet("/api/watchlist", async (CancellationToken ct) =>
{
    // First: a saved title that has landed in the library moves over to its library entry.
    var saved = await discover.WatchlistAsync(ct);
    var items = Cur.Map.Items(Cur.Host.Library.Watchlist());
    return Results.Ok(new
    {
        items,
        offServer = Cur.Map.Items(Cur.Host.Library.NotInLibrary()),
        saved,
        // Why a title is there, by its id: the day it was saved, who sent it, how many people asked for it.
        about = WatchlistNotes.For(items.Concat(saved).ToList(), id => Cur.Host.Library.Lists.AddedToWatchlist(id), discover.VotesFor,
            MessagesApi.SentTo(ctxs!, Cur.Account), who => SocialApi.By(ctxs!, who)),
    });
});
app.MapGet("/api/collections", (string? kind) =>
    Results.Ok(Cur.Map.Items(Cur.Host.Library.Collections(Enum.TryParse<MediaKind>(kind, true, out var k) ? k : null))));
// Personal watch stats (this account). /api/stats is the server-wide stats API (Stats.cs).
app.MapGet("/api/me/stats", () => Results.Ok(WatchStats.Compute(Cur.Host.Library, elsewhere: Elsewhere())));

app.MapPost("/api/watched", async (WatchedBody b, CancellationToken ct) =>
{
    var when = b.When?.LocalDateTime;
    if (BadDay(when))
    {
        return Results.BadRequest(new { error = "Pick a day that has already been." });
    }
    if (Discover.IsDatabaseId(b.Id))
    {
        // A film Lightcone doesn't have. Taking it back is removing its ticket (DELETE /api/memories).
        return b.On && await discover.SeenAsync(b.Id, when ?? DateTime.Now, ct) is { } seen
            ? Results.Ok(new { item = seen.Item, ticket = seen.Ticket == null ? null : TicketDto(seen.Ticket), review = seen.Review })
            : Results.NotFound();
    }
    if (Cur.Host.Library.Find(b.Id) is not { } item)
    {
        return Results.NotFound();
    }
    if (b.Season is { } key && (item.Kind != MediaKind.Show || Cur.Host.Library.Seasons(item).All(x => x.Key != key)))
    {
        return Results.NotFound();
    }
    var r = Cur.Cinema.Mark(item, b.On, b.Season);
    if (item.Kind == MediaKind.Episode || b.Season != null)
    {
        r = await discover.SettleAsync(Cur.Host.Library, r);
    }
    return Results.Ok(new { item = Cur.Map.Item(item), ticket = r.Ticket == null ? null : TicketDto(r.Ticket), review = r.Review, show = r.Show == null ? null : Cur.Map.Item(r.Show), season = r.Season, whole = r.Whole });
});

// Back to not started. Tickets, stars and notes stay.
app.MapPost("/api/progress/reset", (ResetBody b) =>
{
    if (Cur.Host.Library.Find(b.Id) is not { } item || b.Season is { } key && (item.Kind != MediaKind.Show || Cur.Host.Library.Seasons(item).All(x => x.Key != key)))
    {
        return Results.NotFound();
    }
    Cur.Cinema.Reset(item, b.Season);
    return Results.Ok(Cur.Map.Item(item));
});

// Out of Continue watching, or back in. What was watched, and how far, stays as it is.
app.MapPost("/api/continue", (IdFlagBody b) =>
{
    if (Cur.Host.Library.Find(b.Id) is not { } item)
    {
        return Results.NotFound();
    }
    Cur.Host.Library.SetContinue(item, b.On);
    return Results.Ok(Cur.Map.Item(item));
});

app.MapPost("/api/watchlist", async (IdFlagBody b, CancellationToken ct) =>
{
    if (Discover.IsDatabaseId(b.Id))
    {
        return await discover.SetWatchlistAsync(b.Id, b.On, ct);
    }
    if (Cur.Host.Library.Find(b.Id) is not { } item)
    {
        return Results.NotFound();
    }
    Cur.Host.Library.SetWatchlist(item, b.On);
    return Results.Ok(Cur.Map.Item(item));
});

app.MapPost("/api/progress", async (ProgressBody b, HttpContext ctx) =>
{
    if (Cur.H.Extras.Find(b.Id) is { } extra)
    {
        // Trailers keep no progress; in the pre-show they put the lights halfway down.
        Cur.Streams.Report(Dev(ctx).Id, extra.Id, b.Position, b.State);
        Cur.Cinema.Report(Dev(ctx).Id, extra, b.Position, b.Duration, b.State ?? "playing", trailer: b.PreShow == true);
        return Results.Ok(new { hint = (string?)null, ticket = (object?)null, review = false, lights = Cur.Cinema.Lights });
    }
    if (Cur.Host.Library.Find(b.Id) is not { } item)
    {
        return Results.NotFound();
    }
    Cur.Streams.Report(Dev(ctx).Id, item.Id, b.Position, b.State);
    WatchingApi.Heard(ctxs!, Cur.Account.Id, Dev(ctx).Id, item, b.Position, b.Duration ?? item.Duration ?? 0, b.State ?? "playing");
    var r = await discover.SettleAsync(Cur.Host.Library, Cur.Cinema.Watch(Dev(ctx).Id, item, b.Position, b.Duration, b.State ?? "playing"));
    return Results.Ok(new { hint = r.Hint, ticket = r.Ticket == null ? null : TicketDto(r.Ticket), review = r.Review, show = r.Show == null ? null : Cur.Map.Item(r.Show), season = r.Season, whole = r.Whole, lights = Cur.Cinema.Lights });
});

// ---------------- cinema ----------------

// Casting (desktop CastPage): hand a film to a Plex app or Jellyfin session on the same server.
app.MapGet("/api/cast/targets", async (string id, CancellationToken ct) =>
{
    if (Cur.Host.Library.Find(id) is not { } item || !Cur.Host.Library.CanCast(item))
    {
        return Results.Ok(Array.Empty<object>());
    }
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    cts.CancelAfter(TimeSpan.FromSeconds(8));
    var found = await Cur.Host.Library.CastTargetsAsync(item, cts.Token);
    return Results.Ok(found.Select(t =>
    {
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(t.SourceId + "\n" + t.Id)))[..16];
        Cur.H.CastTargets[key] = t;
        return new { key, name = t.Name, product = t.Product };
    }));
});
app.MapPost("/api/cast", async (CastBody b, CancellationToken ct) =>
{
    if (Cur.Host.Library.Find(b.Id) is not { } item || !Cur.H.CastTargets.TryGetValue(b.Target, out var target))
    {
        return Results.NotFound();
    }
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    cts.CancelAfter(TimeSpan.FromSeconds(15));
    var err = await Cur.Host.Library.CastAsync(target, item, Math.Max(0, b.Position), cts.Token);
    return err == null ? Results.Ok(new { name = target.Name }) : Results.Json(new { error = $"{target.Name} didn't take it: {err}" }, statusCode: 502);
});
app.MapPost("/api/cast/control", async (CastControlBody b, CancellationToken ct) =>
{
    if (!Cur.H.CastTargets.TryGetValue(b.Target, out var target) || !Enum.TryParse<CastCommand>(b.Command, true, out var cmd))
    {
        return Results.NotFound();
    }
    return await Cur.Host.Library.CastControlAsync(target, cmd, ct) ? Results.Ok() : Results.Json(new { error = $"{target.Name} didn't answer." }, statusCode: 502);
});

// Google Cast (GoogleCast.cs): the server finds the screens and plays on them; the page is the remote.
app.MapGet("/api/gcast/devices", async (HttpContext ctx, CancellationToken ct) =>
{
    googleCast.Saw(ctx.Request);
    return Results.Ok((await googleCast.DevicesAsync(ct)).Select(d => new { key = d.Id, name = d.Name, product = d.Model, d.Address, d.Manual }));
});
app.MapGet("/api/gcast", () => Results.Ok(googleCast.PlaysOf(Cur.Account.Id).Select(CastDto).ToList()));
app.MapPost("/api/gcast/play", async (CastRequest b, HttpContext ctx) =>
{
    googleCast.Saw(ctx.Request);
    // Not tied to the page: a phone that locks right after the tap shouldn't call it off.
    return await googleCast.PlayAsync(Cur.H, b, CancellationToken.None) is { } error
        ? Results.Json(new { error }, statusCode: 502)
        : Results.Ok(googleCast.PlayOf(Cur.Account.Id, b.Target) is { } p ? CastDto(p) : null);
});
app.MapPost("/api/gcast/control", async (CastCommandBody b) =>
{
    if (googleCast.PlayOf(Cur.Account.Id, b.Target) is not { } p)
    {
        return Results.Json(new { error = "Nothing is playing there any more." }, statusCode: 404);
    }
    return await p.ControlAsync(b.Command, b.Value, CancellationToken.None) is { } error ? Results.Json(new { error }, statusCode: 502) : Results.Ok(CastDto(p));
});
app.MapPost("/api/admin/gcast/devices", async (CastAddressBody b, CancellationToken ct) =>
{
    var (d, error) = await googleCast.AddAsync(b.Address ?? "", ct);
    return d == null ? Results.Json(new { error }, statusCode: 400) : Results.Ok(new { key = d.Id, name = d.Name, product = d.Model, d.Address, d.Manual });
});
app.MapDelete("/api/admin/gcast/devices/{id}", (string id) => googleCast.Forget(id) ? Results.Ok() : Results.NotFound());

object CastDto(CastPlay p)
{
    var ending = p.Ending;
    p.Ending = null;
    return new
    {
        key = p.Device.Id,
        name = p.Device.Name,
        item = p.Item == null ? null : Cur.Map.Item(p.Item),
        next = p.Next == null ? null : Cur.Map.Item(p.Next),
        state = p.State,
        position = p.Position,
        duration = p.Duration,
        volume = p.Volume,
        muted = p.Muted,
        audio = p.Stream?.Audio,
        audioTracks = p.Stream?.AudioTracks ?? [],
        subtitle = p.Subtitle,
        subtitles = p.Stream?.Subtitles.Where(t => !t.Image) ?? [],
        markers = p.Stream?.Markers ?? [],
        reason = p.Stream?.Reason,
        stillWatching = p.StillWatching,
        error = p.Error,
        ending = ending == null || p.EndingItem == null ? null : new { item = Cur.Map.Item(ending.Show ?? p.EndingItem), ticket = ending.Ticket == null ? null : TicketDto(ending.Ticket), review = ending.Review, season = ending.Season, whole = ending.Whole },
    };
}

// The pre-show (desktop PreShow): trailers of unwatched films from the library, same genre first.
app.MapGet("/api/preshow", async (string id, CancellationToken ct) =>
{
    var want = Math.Clamp(Cur.Host.Settings.PreShowTrailers, 0, 3);
    if (want == 0 || Cur.Host.Library.Find(id) is not { Kind: MediaKind.Movie } feature)
    {
        return Results.Ok(Array.Empty<object>());
    }
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    cts.CancelAfter(TimeSpan.FromSeconds(5));
    var extras = Cur.H.Extras;
    var tasks = CinemaLogic.PreShowCandidates(Cur.Host.Library, feature, Random.Shared).Select(async c =>
    {
        try
        {
            var d = await Cur.Host.Library.DetailsAsync(c, cts.Token);
            return d?.Extras.FirstOrDefault(e => e.IsTrailer) is { } t ? extras.Register(c, t) : null;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException)
        {
            return null;
        }
    });
    var found = (await Task.WhenAll(tasks)).OfType<MediaItem>().Take(want).Select(Cur.Map.Item).ToList();
    AppLog.Info($"web pre-show for {feature.Id}: {found.Count} trailers");
    return Results.Ok(found);
});

app.MapGet("/api/tickets", () =>
{
    if (Cur.Host.Settings.TicketStubs)
    {
        Cur.Host.Tickets.CatchUp(Cur.Host.Library);
    }
    return Results.Ok(Cur.Host.Tickets.All.Select(TicketDto));
});

// The Scrapbook page (Memories before): every movie watched (a ticket each), and the year in numbers.
app.MapGet("/api/memories", () =>
{
    var lib = Cur.Host.Library;
    Cur.Host.Tickets.CatchUp(lib);
    var all = Cur.Host.Tickets.All;
    var have = all.Select(t => t.ItemId).ToHashSet();
    var films = all.Select(t => (t.Title.ToLowerInvariant(), t.Year)).ToHashSet();
    var stats = WatchStats.Compute(lib, elsewhere: Elsewhere());
    return Results.Ok(new
    {
        tickets = all.Select(TicketDto),
        // Watched, but no server says when.
        undated = Cur.Map.Items(lib.All.Where(i => i.Kind == MediaKind.Movie && lib.IsWatched(i) && !have.Contains(i.Id) && !films.Contains((i.Title.ToLowerInvariant(), i.Year)))
            .DistinctBy(i => i.Id).OrderBy(i => MediaLibrary.SortTitle(i.Title), StringComparer.CurrentCultureIgnoreCase).ToList()),
        shows = new { episodes = stats.EpisodesWatched, finished = stats.ShowsFinished, top = stats.TopShows.Select(s => new { s.Title, s.Hours, s.Count, s.ItemId }) },
        week = new { hours = stats.HoursThisWeek, streak = stats.Streak, longestStreak = stats.LongestStreak },
    });
});

app.MapPut("/api/memories", async (MemoryBody b) =>
{
    var when = b.When?.LocalDateTime;
    if (BadDay(when))
    {
        return Results.BadRequest(new { error = "Pick a day that has already been." });
    }
    var latest = Cur.Host.Tickets.Of(b.Id)?.Number == b.Number;
    if (Cur.Host.Tickets.Edit(b.Id, b.Number, note: b.Note, when: when, points: b.Points ?? b.Stars * 2) is not { } t)
    {
        return Results.NotFound();
    }
    // The servers keep one rating per film: the latest time it was seen.
    if ((b.Points ?? b.Stars * 2) is { } points && latest)
    {
        await RateOnServer(b.Id, Lightcone.Host.Cinema.Rating.Clamp(points));
        GuessesApi.Rated(ctxs, Cur.Account, t.ItemId, "movie", t.Title, t.Year, t.Score);
    }
    social.Follow(Cur.Account.Id, t);
    return Results.Ok(TicketDto(t));
});

// Only films Lightcone doesn't have: the library would print the others again.
app.MapDelete("/api/memories", (string id, int number) =>
    Discover.IsDatabaseId(id) && Cur.Host.Tickets.Remove(id, number) ? Results.Ok() : Results.NotFound());

app.MapPost("/api/rate", async (RateBody b) =>
{
    var points = Lightcone.Host.Cinema.Rating.Of(b.Points, b.Stars);
    var show = Cur.Host.Library.Find(b.Id) is { Kind: MediaKind.Show } found ? found : null;
    var season = show != null && b.Season is { } n ? Cinema.SeasonOf.Find(Cur.Host.Library, show, n) : null;
    if (b.Season != null && season == null)
    {
        return Results.NotFound();
    }
    if (season == null)
    {
        if (Cur.Host.Tickets.Of(b.Id) is { } latest)
        {
            Cur.Host.Tickets.Edit(b.Id, latest.Number, points: points);
        }
        await RateOnServer(b.Id, points);
    }
    if (points > 0 && show != null)
    {
        // A show has no ticket to keep the stars on. What was written about it, and who sees that, stays.
        var had = social.ReviewOf(Cur.Account.Id, show.Id, 0, season?.Number);
        social.Put(had != null ? had.Rated(points) : SocialApi.OfShow(Cur.Account.Id, show, points, season));
    }
    if (Cur.Host.Tickets.Of(b.Id) is { } rated)
    {
        social.Follow(Cur.Account.Id, rated);
        GuessesApi.Rated(ctxs, Cur.Account, rated.ItemId, "movie", rated.Title, rated.Year, points);
    }
    else if (season == null && Cur.Host.Library.Find(b.Id) is { Kind: MediaKind.Movie or MediaKind.Show } plain)
    {
        GuessesApi.Rated(ctxs, Cur.Account, plain.Id, plain.Kind == MediaKind.Show ? "show" : "movie", plain.Title, plain.Year, points);
    }
    return Results.Ok(Cur.Host.Tickets.Of(b.Id) is { } t ? TicketDto(t) : null);
});

// "by" is the instant the film has to be over, "any" for no limit, or missing for the usual.
// "offset" is the viewer's UTC offset in minutes: their clock counts, not the container's.
app.MapGet("/api/usher", (bool? another, bool? anotherLineup, string? by, int? offset) =>
{
    if (!Cur.Host.Settings.UsherPick)
    {
        return Results.NoContent();
    }
    var zone = offset is { } o && Math.Abs(o) <= 14 * 60 ? TimeSpan.FromMinutes(o) : DateTimeOffset.Now.Offset;
    var choice = by == "any" ? UsherChoice.AnyLength
        : DateTimeOffset.TryParse(by, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? new UsherChoice(t.ToOffset(zone).DateTime)
        : UsherChoice.Usual;
    var found = Cur.Cinema.Usher(DateTimeOffset.UtcNow.ToOffset(zone).DateTime, choice, another == true, anotherLineup == true);
    DateTimeOffset? At(DateTime? d) => d is { } v ? new DateTimeOffset(DateTime.SpecifyKind(v, DateTimeKind.Unspecified), zone) : null;
    return found is not var (card, lineup) ? Results.NoContent() : Results.Ok(new
    {
        item = card.Film is { } f ? Cur.Map.Item(f) : null,
        endsAt = At(card.EndsAt),
        by = At(card.By),
        lateShow = card.LateShow,
        evening = card.Evening,
        times = card.Times.Select(x => At(x)),
        shortestEndsAt = At(card.ShortestEndsAt),
        lineup = lineup == null ? null : new
        {
            id = MediaLibrary.LineupId(lineup.Slots.Select(x => x.Film)),
            lineup.Title,
            lineup.Why,
            endsAt = At(lineup.EndsAt),
            films = lineup.Slots.Select(x => new { item = Cur.Map.Item(x.Film), startsAt = At(x.StartsAt), endsAt = At(x.EndsAt) }),
        },
    });
});

// Room lights: link systems once here; the server dims them for every device.
app.MapGet("/api/lights", () => Results.Ok(new
{
    any = Cur.Host.Lights.Any,
    down = Cur.Host.Lights.IsDown,
    error = Cur.Cinema.LastError,
    providers = Cur.Host.Lights.Providers.Where(p => p.Available).Select(p => new { p.Id, p.Name, p.Summary, pairing = p.Pairing.ToString().ToLowerInvariant(), p.PairHint }),
    links = Cur.Host.Lights.Links.Select(l => new { key = l.Key, l.Provider, l.Address, l.Name, l.Targets, providerName = Cur.Host.Lights.Provider(l.Provider)?.Name ?? l.Provider }),
}));

app.MapPost("/api/lights/discover", async (LightsProviderBody b, CancellationToken ct) =>
{
    if (Cur.Host.Lights.Provider(b.Provider) is not { Available: true } p)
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
    if (Cur.Host.Lights.Provider(b.Provider) is not { Available: true } p)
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
        link = Cur.Host.Lights.Save(link);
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
    if (Cur.Host.Lights.Link(key) is not { } link || Cur.Host.Lights.Provider(link.Provider) is not { } p)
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
    if (Cur.Host.Lights.Link(b.Key) is not { } link)
    {
        return Results.NotFound();
    }
    Cur.Host.Lights.Save(link with { Targets = b.Targets?.ToList() ?? [] });
    return Results.Ok();
});

app.MapDelete("/api/lights", (string key) =>
{
    Cur.Host.Lights.Remove(key);
    return Results.Ok();
});

app.MapPost("/api/lights/test", async (LightsKeyBody b) =>
{
    if (Cur.Host.Lights.Link(b.Key) is not { } link)
    {
        return Results.NotFound();
    }
    var err = await Cur.Cinema.TestAsync(link);
    return err == null ? Results.Ok() : Results.Json(new { error = err }, statusCode: 422);
});

app.MapPost("/api/surprise", (SurpriseBody b) =>
    Cur.Host.Library.Surprise(Random.Shared, b.Movies ?? true, b.Shows ?? true, b.MaxMinutes) is { } s ? Results.Ok(Cur.Map.Item(s)) : Results.NotFound());

app.MapPost("/api/refresh", async () =>
{
    await Task.WhenAll(Cur.Host.Plex.RefreshAllAsync(), Cur.Host.Jellyfin.RefreshAllAsync());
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

app.MapGet("/api/settings", () => Results.Ok(new { app = Cur.Host.Settings, web = webSettings }));
app.MapPut("/api/settings", (SettingsBody b) =>
{
    if (b.App != null)
    {
        Cur.Host.SaveSettings(b.App with { MusicTab = false });
        Cur.Host.ApplyDemo(b.App.DemoLibrary);
    }
    if (b.Web != null && Cur.Account.IsAdmin)
    {
        webSettings = b.Web;
        webSettings.Save(webSettingsFile);
    }
    return Results.Ok(new { app = Cur.Host.Settings, web = webSettings });
});

// ---------------- Plex ----------------

var plexPins = new ConcurrentDictionary<long, PinState>();
app.MapPost("/api/plex/pin", async (CancellationToken ct) =>
{
    var pin = await Cur.Host.Plex.Client.CreatePinAsync(ct);
    var state = new PinState();
    plexPins[pin.Id] = state;
    _ = Task.Run(async () =>
    {
        try
        {
            var token = await Cur.Host.Plex.WaitForLinkAsync(pin, CancellationToken.None);
            if (token == null)
            {
                state.Status = "expired";
                return;
            }
            state.Servers = await Cur.Host.Plex.SignInAsync(token);
            state.Status = "linked";
            // One server (the usual case): use it straight away.
            if (state.Servers.Count == 1)
            {
                await Cur.Host.Plex.UseServersAsync(state.Servers);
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
    var servers = await Cur.Host.Plex.ServersAsync(ct);
    var used = Cur.Host.Plex.Account.Servers.Select(s => s.MachineId).ToHashSet();
    return Results.Ok(servers.Select(s => new { s.MachineId, s.Name, s.Owned, used = used.Contains(s.MachineId) }));
});

app.MapPost("/api/plex/servers", async (ServersBody b, CancellationToken ct) =>
{
    var servers = await Cur.Host.Plex.ServersAsync(ct);
    await Cur.Host.Plex.UseServersAsync(servers.Where(s => b.Ids.Contains(s.MachineId)), ct);
    return Results.Ok();
});

app.MapPost("/api/plex/signout", () =>
{
    Cur.Host.Plex.SignOut();
    return Results.Ok();
});

// ---------------- Jellyfin ----------------

app.MapPost("/api/jellyfin/find", async (UrlBody b, CancellationToken ct) =>
{
    try
    {
        var info = await Cur.Host.Jellyfin.Client.FindServerAsync(b.Url ?? "", ct);
        var qc = await Cur.Host.Jellyfin.Client.QuickConnectEnabledAsync(info.Url, ct);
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
        var info = await Cur.Host.Jellyfin.Client.FindServerAsync(b.Url, ct);
        var login = await Cur.Host.Jellyfin.Client.AuthenticateAsync(info.Url, b.User, b.Password ?? "", ct);
        await Cur.Host.Jellyfin.AddServerAsync(info, login, ct);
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
    var info = await Cur.Host.Jellyfin.Client.FindServerAsync(b.Url ?? "", ct);
    var code = await Cur.Host.Jellyfin.Client.InitiateQuickConnectAsync(info.Url, ct);
    var state = new PinState();
    var key = Guid.NewGuid().ToString("N");
    quickConnects[key] = state;
    _ = Task.Run(async () =>
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            var login = await Cur.Host.Jellyfin.WaitForQuickConnectAsync(info, code, cts.Token);
            if (login == null)
            {
                state.Status = "expired";
                return;
            }
            await Cur.Host.Jellyfin.AddServerAsync(info, login);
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
    if (Cur.Host.Plex.Sources.FirstOrDefault(s => s.Id == id) is { } p)
    {
        Cur.Host.Plex.RemoveServer(p.Entry.MachineId);
        return Results.Ok();
    }
    if (Cur.Host.Jellyfin.Sources.FirstOrDefault(s => s.Id == id) is { } j)
    {
        Cur.Host.Jellyfin.RemoveServer(j.Entry.ServerId);
        return Results.Ok();
    }
    return Results.NotFound();
});

// ---------------- playback ----------------

app.MapPost("/api/play", async (PlayRequest req, HttpContext ctx) =>
{
    var res = await Cur.Streams.StartAsync(req, Dev(ctx).Id, ctx.RequestAborted);
    return res == null ? Results.Json(new { error = "This title can't be played right now." }, statusCode: 422) : Results.Ok(res);
});

app.MapDelete("/api/play/{sid}", (string sid) =>
{
    Cur.Streams.Stop(sid);
    return Results.Ok();
});

// The OpenSubtitles account behind subtitle search in the server's own library.
app.MapGet("/api/admin/subtitles", async (CancellationToken ct) => Results.Ok(await onlineSubtitles.StatusAsync(ct)));
app.MapPost("/api/admin/subtitles", (SubtitleAccountBody b) =>
{
    if (string.IsNullOrWhiteSpace(b.Username) || string.IsNullOrEmpty(b.Password))
    {
        return Results.Json(new { error = "Type your OpenSubtitles user name and password." }, statusCode: 400);
    }
    onlineSubtitles.Start(b.Username.Trim(), b.Password);
    return Results.Ok();
});
app.MapDelete("/api/admin/subtitles", async (CancellationToken ct) =>
{
    await onlineSubtitles.DisconnectAsync(ct);
    return Results.Ok(await onlineSubtitles.StatusAsync(ct));
});

// Subtitle search: through the item's server (OpenSubtitles on Plex, Jellyfin's subtitle plugins).
var subResults = new ConcurrentDictionary<string, (string ItemId, SubtitleResult Result)>();
app.MapGet("/api/subsearch", async (string id, string? lang, CancellationToken ct) =>
{
    if (Cur.Host.Library.Find(id) is not { } item || Cur.Host.Library.Sources.FirstOrDefault(s => s.Id == item.SourceId) is not { } src || !src.CanSearchSubtitles(item))
    {
        return Results.Json(new { error = "This title's server can't search for subtitles." }, statusCode: 400);
    }
    var language = string.IsNullOrWhiteSpace(lang) ? Cur.Host.Settings.SubtitleLanguages.FirstOrDefault() ?? "en" : lang;
    try
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(20));
        if (jellyfin.ServerId.Length > 0 && src.Id.Contains(jellyfin.ServerId, StringComparison.Ordinal) && !await onlineSubtitles.ReadyAsync(cts.Token))
        {
            return Results.Json(new { error = "Subtitle search needs an OpenSubtitles account. An admin connects it once in Settings › Server.", setup = true }, statusCode: 409);
        }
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
    if (Cur.Streams.Get(b.Session) is not { } session || !subResults.TryGetValue(b.Result, out var hit) || Cur.Host.Library.Find(hit.ItemId) is not { } item ||
        Cur.Host.Library.Sources.FirstOrDefault(s => s.Id == item.SourceId) is not { } src)
    {
        return Results.NotFound();
    }
    try
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(30));
        var path = await src.FetchSubtitleAsync(item, hit.Result, cts.Token);
        if (path == null || await Cur.Streams.AddExternalAsync(session, path, hit.Result.Language, hit.Result.Title, cts.Token) is not { } track)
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

app.MapGet("/api/subs/{sid}/{index:int}", async (string sid, int index, double? shift, CancellationToken ct) =>
{
    if (Cur.Streams.Get(sid) is not { } s)
    {
        return Results.NotFound();
    }
    if (s.Subtitles.FirstOrDefault(t => t.Index == index) is { Image: false } track)
    {
        // shift: for players that can't move subtitles themselves (TV shells).
        var styled = track.Index < 1000 && track.Codec is "ass" or "ssa";
        return await Cur.Streams.SubtitleTextAsync(s, index, ct) is { } text
            ? Results.Text(SubtitleStyling.Apply(text, Cur.Host.Settings, styled, shift ?? 0), "text/plain; charset=utf-8")
            : Results.NotFound();
    }
    return await Cur.Streams.SubtitleAsync(s, index, ct) is { } f ? Results.File(f.Path, f.Type) : Results.NotFound();
});

// Lines a subtitle up with the film's sound (Reset: back to the file's own times).
app.MapPost("/api/subsync", async (SubSyncBody b, CancellationToken ct) =>
{
    if (Cur.Streams.Get(b.Session) is not { } s)
    {
        return Results.NotFound();
    }
    if (b.Reset)
    {
        return Cur.Streams.SetSync(s, b.Index, null) is { } plain ? Results.Ok(plain) : Results.NotFound();
    }
    try
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(3));
        return await Cur.Streams.SyncSubtitleAsync(s, b.Index, cts.Token) is { } track
            ? Results.Ok(track)
            : Results.Json(new { error = "Couldn't match these subtitles to the sound. They may be for another cut of the film." }, statusCode: 422);
    }
    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
    {
        return Results.Json(new { error = "Reading the film's sound took too long. Try again later." }, statusCode: 504);
    }
});

app.MapGet("/stream/{sid}/direct", async (string sid, HttpContext ctx) =>
{
    if (Cur.Streams.Get(sid) is not { Mode: "direct" } s)
    {
        ctx.Response.StatusCode = 404;
        return;
    }
    await Cur.Streams.ProxyDirectAsync(s, ctx);
});

app.MapGet("/stream/{sid}/p", async (string sid, string u, HttpContext ctx) =>
{
    if (Cur.Streams.Get(sid) is not { Mode: "server" } s)
    {
        ctx.Response.StatusCode = 404;
        return;
    }
    await Cur.Streams.ProxyHlsAsync(s, u, ctx);
});

app.MapGet("/stream/{sid}/{file}", (string sid, string file, HttpContext ctx) =>
    Cur.Streams.Get(sid) is { } s ? StreamFile(s, file, ctx) : Results.NotFound());

static IResult StreamFile(Streams.Session s, string file, HttpContext ctx)
{
    if (file.Contains("..", StringComparison.Ordinal) || file.Contains('/'))
    {
        return Results.NotFound();
    }
    var path = Path.Combine(s.Dir, file);
    if (!File.Exists(path))
    {
        return Results.NotFound();
    }
    ctx.Response.Headers.CacheControl = "no-cache";
    if (file.EndsWith(".m3u8", StringComparison.Ordinal))
    {
        // Until ffmpeg finishes, the playlist is an EVENT playlist that keeps growing.
        return Results.Text(File.ReadAllText(path), "application/vnd.apple.mpegurl");
    }
    return Results.File(path, "video/mp4", enableRangeProcessing: true);
}

// The same streams for a TV that fetches them itself (AirPlay, Google Cast). It has no sign-in, so the
// address carries the stream's own random key: it opens this one stream, for as long as it runs.
app.MapMethods("/tv/{key}/{file}", ["GET", "HEAD", "OPTIONS"], async (string key, string file, string? u, int? sub, double? shift, HttpContext ctx) =>
{
    var headers = ctx.Response.Headers;
    headers.AccessControlAllowOrigin = "*";
    headers.AccessControlAllowHeaders = "Content-Type, Accept-Encoding, Range";
    headers.AccessControlExposeHeaders = "Content-Length, Content-Range, Accept-Ranges";
    if (HttpMethods.IsOptions(ctx.Request.Method))
    {
        return Results.NoContent();
    }
    if (households.Loaded.Select(h => (House: h, Session: h.Streams.ByKey(key))).FirstOrDefault(x => x.Session != null) is not { Session: { } s } hit)
    {
        return Results.NotFound();
    }
    Cur.Value = hit.House;
    switch (file)
    {
        case "direct" when s.Mode == "direct":
            await hit.House.Streams.ProxyDirectAsync(s, ctx);
            return Results.Empty;
        case "p" when s.Mode == "server" && u != null:
            await hit.House.Streams.ProxyHlsAsync(s, u, ctx, "/tv/" + key);
            return Results.Empty;
        case "poster":
            return hit.House.Host.Library.Find(s.ItemId) is { } item && Cur.Map.Item(item).Poster is { } link && await images.GetAsync(link[(link.LastIndexOf('/') + 1)..], ctx.RequestAborted) is { } img
                ? Results.File(img.Path, img.Type) : Results.NotFound();
        case "master.m3u8" when s.Subtitles.FirstOrDefault(t => t.Index == sub) is { Image: false } track:
            return Results.Text(TvPlaylist.Master(track, shift ?? 0), "application/vnd.apple.mpegurl");
    }
    if (file.StartsWith("sub-", StringComparison.Ordinal) && int.TryParse(Path.GetFileNameWithoutExtension(file)[4..], out var index) && s.Subtitles.Any(t => t.Index == index && !t.Image))
    {
        if (file.EndsWith(".m3u8", StringComparison.Ordinal))
        {
            return Results.Text(TvPlaylist.Subtitle(index, shift ?? 0, hit.House.Streams.ProbeOf(s.ItemId)?.Duration ?? 36000), "application/vnd.apple.mpegurl");
        }
        return await hit.House.Streams.SubtitleTextAsync(s, index, ctx.RequestAborted) is { } lines
            ? Results.Text(SubtitleStyling.ToVtt(lines, hit.House.Host.Settings, shift ?? 0, ctx.Request.Query.ContainsKey("hls")), "text/vtt; charset=utf-8")
            : Results.NotFound();
    }
    if (file == "index.m3u8" && File.Exists(Path.Combine(s.Dir, file)))
    {
        // It grows while the film plays, and a player may take that for live TV and start at its end.
        headers.CacheControl = "no-cache";
        var list = await File.ReadAllTextAsync(Path.Combine(s.Dir, file), ctx.RequestAborted);
        return Results.Text(list.Replace("#EXTM3U\n", "#EXTM3U\n#EXT-X-START:TIME-OFFSET=0,PRECISE=YES\n", StringComparison.Ordinal), "application/vnd.apple.mpegurl");
    }
    return StreamFile(s, file, ctx);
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
        retryAt = updater.RetryAt,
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

LibraryApi.Map(app);
ServerApi.Map(app, ctxs);
new Stats(ctxs, updater).Map(app);
new Gifs(opts.DataDir).Map(app);
discover.Map(app);
anime.Map(app);
_ = Task.Run(() => animeLists.RunAsync(app.Lifetime.ApplicationStopping));
_ = Task.Run(() => discover.RunAsync(app.Lifetime.ApplicationStopping));
_ = Task.Run(() => PollsApi.RunAsync(ctxs, app.Lifetime.ApplicationStopping));
clips.StandBack = () => households.Loaded.Any(h => h.Streams.Busy);
ctxs.Space.Replaced = path => ctxs.Shrinker.SizeNow(path);
_ = Task.Run(() => ctxs.Shrinker.RunAsync(app.Lifetime.ApplicationStopping));
_ = Task.Run(() => ctxs.Mover.RunAsync(app.Lifetime.ApplicationStopping));
_ = Task.Run(() => ctxs.CheckUp.RunAsync(app.Lifetime.ApplicationStopping));
_ = Task.Run(() => ctxs.Intros.RunAsync(app.Lifetime.ApplicationStopping));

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
IResult Page(HttpContext ctx)
{
    var path = ctx.Request.Path.Value ?? "";
    if (path.StartsWith("/api/", StringComparison.Ordinal) || path.StartsWith("/stream/", StringComparison.Ordinal))
    {
        return Results.NotFound();
    }
    var index = Path.Combine(opts.WebRoot, "index.html");
    ctx.Response.Headers.CacheControl = "no-cache";
    return File.Exists(index) ? Results.File(index, "text/html; charset=utf-8") : Results.Text("Lightcone Server: the app isn't built (server/app: npm run build).", "text/plain");
}
app.MapFallback(Page);
// The fallback skips paths that look like a file, but an item's id can hold a file name.
foreach (var page in new[] { "item", "play", "cast", "u" })
{
    app.MapGet($"/{page}/{{**id}}", Page);
}

app.Lifetime.ApplicationStopping.Register(() =>
{
    googleCast.Dispose();
    foreach (var h in households.Loaded)
    {
        h.Dispose();
    }
});

AppLog.Info($"server: Lightcone Server {updater.Current} on {opts.Bind}:{opts.Port}, data in {opts.DataDir}");
Console.WriteLine($"Lightcone Server {updater.Current} listening on http://{opts.Bind}:{opts.Port}");
await app.RunAsync();
return 0;

async Task RateOnServer(string id, int points)
{
    if (Cur.Host.Library.Find(id) is not { } item)
    {
        return;
    }
    try
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await Cur.Host.Library.RateAsync(item, points, cts.Token);
    }
    catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
    {
        AppLog.Warn($"web: rating {id}: {e.Message}");
    }
}

static bool BadDay(DateTime? when) => when > DateTime.Now.AddDays(1) || when < new DateTime(1900, 1, 1);

IEnumerable<Lightcone.Host.Cinema.Ticket> Elsewhere() => Cur.Host.Tickets.All.Where(t => Discover.IsDatabaseId(t.ItemId));

object TicketDto(Lightcone.Host.Cinema.Ticket t) => new
{
    t.ItemId, t.Title, t.Year, poster = t.PosterUrl is { } p && p.StartsWith("/api/", StringComparison.Ordinal) ? p : images.Link(t.PosterUrl), t.When, t.Runtime, t.Seat, t.Number, t.Stars, points = t.Score, t.Genre, t.Director, t.Note, t.Marked,
    inLibrary = Cur.Host.Library.Find(t.ItemId) != null,
};

// "Previously" (desktop RecapPage): the episode before this one, when the show rested for a while.
object? RecapFor(MediaItem episode)
{
    var lib = Cur.Host.Library;
    var after = Cur.Host.Settings.RecapAfterDays;
    if (after < 0 || episode.Kind != MediaKind.Episode || episode.ParentId == null || lib.PositionOf(episode) != null ||
        lib.PreviousEpisode(episode) is not { } prev || !lib.IsWatched(prev))
    {
        return null;
    }
    var last = lib.Find(episode.ParentId) is { } show ? lib.ShowLastViewed(show) : lib.LastViewed(prev);
    return last == null || after == 0 || DateTime.UtcNow - last.Value.ToUniversalTime() >= TimeSpan.FromDays(after)
        ? new { episode = Cur.Map.Item(prev), last = last?.ToUniversalTime() }
        : null;
}

async Task<TriviaFact?> TriviaFor(MediaItem item, CancellationToken ct)
{
    if (!Cur.Host.Settings.Trivia || !Trivia.Applies(item))
    {
        return null;
    }
    try
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(Cur.Host.Trivia.IsCached(item) ? 2 : 4));
        return await Cur.Host.Trivia.GetAsync(item, cts.Token);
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
internal sealed record WatchedBody(string Id, bool On, DateTimeOffset? When, int? Season = null);
internal sealed record CastBody(string Id, string Target, double Position);
internal sealed record CastAddressBody(string? Address);
internal sealed record CastControlBody(string Target, string Command);
internal sealed record SubSyncBody(string Session, int Index, bool Reset = false);

internal sealed record SubtitleAccountBody(string? Username, string? Password);
internal sealed record SubFetchBody(string Session, string Result);
internal sealed record ProgressBody(string Id, double Position, double? Duration, string? State, bool? PreShow = null);
internal sealed record ResetBody(string Id, int? Season = null);
internal sealed record RateBody(string Id, int Stars, int? Points = null, int? Season = null);
internal sealed record MemoryBody(string Id, int Number, int? Stars, string? Note, DateTimeOffset? When, int? Points = null);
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
            Console.Error.WriteLine($"No admin key at {keyFile}. Is Lightcone Server running with this data folder (LIGHTCONE_DATA)?");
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
            var setup = doc.RootElement.TryGetProperty("setup", out var su) && su.GetBoolean();
            Console.WriteLine(setup
                ? $"Setup code: {code}  (enter it on the setup page to create the owner account)"
                : $"Pairing code: {code}" + (minutes > 0 ? $"  (valid {minutes} minutes)" : ""));
            return 0;
        }
        catch (HttpRequestException e)
        {
            Console.Error.WriteLine($"Lightcone Server isn't answering on port {opts.Port}: {e.Message}");
            return 1;
        }
    }

    public static async Task<int> ResetPasswordAsync(WebOptions opts, string keyFile, string username)
    {
        if (!File.Exists(keyFile))
        {
            Console.Error.WriteLine($"No admin key at {keyFile}.");
            return 1;
        }
        using var http = new HttpClient();
        using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{opts.Port}/api/reset/admin")
        {
            Content = JsonContent.Create(new { username }),
        };
        req.Headers.Add("X-Admin-Key", File.ReadAllText(keyFile).Trim());
        try
        {
            using var res = await http.SendAsync(req);
            var text = await res.Content.ReadAsStringAsync();
            if (!res.IsSuccessStatusCode)
            {
                Console.Error.WriteLine(res.StatusCode == System.Net.HttpStatusCode.NotFound ? $"No account called {username}." : $"The server said {(int)res.StatusCode}.");
                return 1;
            }
            using var doc = JsonDocument.Parse(text);
            Console.WriteLine($"New password for {username}: {doc.RootElement.GetProperty("password").GetString()}");
            Console.WriteLine("Sign in with it; the site then asks for a new one.");
            return 0;
        }
        catch (HttpRequestException e)
        {
            Console.Error.WriteLine($"Lightcone Server isn't answering on port {opts.Port}: {e.Message}");
            return 1;
        }
    }
}
