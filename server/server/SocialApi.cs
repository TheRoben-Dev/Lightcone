using Lightcone.Host.Cinema;
using Lightcone.Host.Library;

namespace Lightcone.Web;

public sealed record FollowBody(bool On);
public sealed record AnswerBody(bool Accept);
/// <summary>Only what is sent changes.</summary>
public sealed record PageBody(string? Bio, bool? Private, bool? HideDates, List<string>? Favorites, bool? Savefile);
/// <param name="Stars">Whole stars, from a page that was open since before half stars.</param>
/// <param name="Points">The rating out of ten.</param>
/// <param name="Season">For one season of a show.</param>
public sealed record ReviewBody(string ItemId, int? Number, int Stars, string? Text, bool Share, bool Spoiler = false, int? Points = null, int? Season = null);
/// <param name="About">"review:…", "scene:…" or "clip:…".</param>
public sealed record PinBody(string About, bool On);
public sealed record SendBody(List<string>? To, string ItemId, string? Note, Dictionary<string, int>? Guesses = null);

/// <summary>The Social tab: the feed, people and their pages, follow requests, and reviews with their tickets.</summary>
public static class SocialApi
{
    private const int Part = 20;
    private const int MaxPicture = 6 * 1024 * 1024;

    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);
    private static string? Art(string? file) => file == null ? null : "/api/social/img/" + file;

    /// <summary>Who did something, as shown next to it. For a removed account only the name is left.</summary>
    internal static object By(ServerContext s, string id, string name = "")
    {
        var a = s.Accounts.Get(id);
        return new { id, name = a?.Name ?? name, username = a?.Username, color = a?.Color ?? 7, picture = a == null ? null : Art(s.Social.Of(id).Picture) };
    }

    private static object PersonDto(ServerContext s, HttpContext ctx, Account a)
    {
        var me = Me(ctx).Id;
        return new
        {
            a.Id, name = a.Name, a.Username, a.Color, picture = Art(s.Social.Of(a.Id).Picture), @private = s.Social.Of(a.Id).Private,
            me = a.Id == me, follows = Word(s.Social.Follows(me, a.Id)), followsYou = s.Social.Follows(a.Id, me) == true,
        };
    }

    private static string Word(bool? follows) => follows switch { true => "yes", false => "asked", null => "no" };

    private static object ReviewDto(ServerContext s, HttpContext ctx, Review r)
    {
        var me = Me(ctx).Id;
        var mine = r.AccountId == me;
        var hide = !mine && s.Social.Of(r.AccountId).HideDates;
        var item = Here(r.ItemId, r.Kind, r.Title, r.Year);
        var spoiler = r.Spoiler && !string.IsNullOrEmpty(r.Text);
        return new
        {
            r.Id, r.Kind, r.Title, r.Year, r.Stars, points = r.Score, r.Season, r.SeasonTitle, r.Text, r.Shared, r.Genre, added = r.Added, edited = r.Edited, mine, spoiler, cover = spoiler && !mine && !Seen(r, item),
            by = By(s, r.AccountId),
            poster = Poster(s, r.PosterUrl),
            ticket = r.Kind != "movie" ? null : new
            {
                r.ItemId, r.Title, r.Year, poster = Poster(s, r.PosterUrl), when = hide ? null : r.When, r.Runtime, seat = hide ? "" : r.Seat, number = hide ? 0 : r.Number, r.Stars, points = r.Score, r.Genre, r.Marked, hidden = hide,
                inLibrary = item != null,
            },
            // The title in the viewer's own library, or the movie database's page for it.
            item = item == null ? null : Cur.Map.Item(item),
            page = item?.Id ?? (Discover.IsDatabaseId(r.ItemId) ? r.ItemId : null),
            likes = r.Likes.Count,
            liked = r.Likes.Contains(me),
            likers = r.Likes.Where(x => x != me).Reverse().Select(x => s.Accounts.Get(x)?.Name).OfType<string>().Take(2).ToList(),
            comments = r.Comments.Count,
            lately = r.Comments.TakeLast(2).Select(x => Talk.CommentDto(s, ctx, r.AccountId, "review:" + r.Id, x)).ToList(),
            awards = Talk.AwardsDto(s, "review:" + r.Id, me),
            pinned = mine && s.Social.Of(me).Shelf.Contains("review:" + r.Id),
        };
    }

    internal static string? Poster(ServerContext s, string? url) => url != null && url.StartsWith("/api/", StringComparison.Ordinal) ? url : s.Images.Link(url);

    /// <summary>The same title in the library of the person looking, who may have it from another server.</summary>
    internal static MediaItem? Here(string id, string kind, string title, int? year)
    {
        var lib = Cur.Host.Library;
        var want = kind == "show" ? MediaKind.Show : MediaKind.Movie;
        var number = Discover.Number(id);
        return lib.Find(id) is { Kind: MediaKind.Movie or MediaKind.Show } i ? i
            : number != null && lib.All.FirstOrDefault(x => x.Kind == want && x.TmdbId == number) is { } m ? m
            : lib.All.FirstOrDefault(x => x.Kind == want && x.Year == year && string.Equals(x.Title, title, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether the person looking has watched it, here or somewhere else.</summary>
    private static bool Seen(Review r, MediaItem? item) =>
        item != null && (r.Season is { } n && item.Kind == MediaKind.Show
            ? Cur.Host.Library.Children(item.Id).Where(e => e.Playable && e.Season == n).ToList() is { Count: > 0 } eps && eps.All(Cur.Host.Library.IsWatched)
            : Cur.Host.Library.Seen(item)) || r.Kind == "movie" && (Cur.Host.Tickets.Of(r.ItemId) ?? (item == null ? null : Cur.Host.Tickets.Of(item.Id))) != null;

    /// <summary>A spoiler, and they haven't watched the title.</summary>
    internal static bool Covered(Review r) => r.Spoiler && !Seen(r, Here(r.ItemId, r.Kind, r.Title, r.Year));

    private static bool MaySee(ServerContext s, HttpContext ctx, Review r) => r.AccountId == Me(ctx).Id || r.Shared && s.Social.MaySee(Me(ctx).Id, r.AccountId);

    private static IResult Guard(Func<IResult> f)
    {
        try
        {
            return f();
        }
        catch (ClipException e)
        {
            return Error(e.Message, e.Status);
        }
    }

    /// <summary>Who sees whom online goes by who follows whom.</summary>
    private static void FriendsChanged(ServerContext s, string a, string b)
    {
        s.Live.Send(a, "online", _ => new { });
        s.Live.Send(b, "online", _ => new { });
    }

    public static void Map(WebApplication app, ServerContext s)
    {
        ServerApi.Picture = id => Art(s.Social.Of(id).Picture);
        MapFeed(app, s);
        MapPeople(app, s);
        MapMine(app, s);
        MapReviews(app, s);
        MapTitles(app, s);
    }

    /// <summary>Puts it under the person's notifications, and on their devices when there is a message with it.</summary>
    internal static void Tell(ServerContext s, string to, string kind, string about, string? who, PushMessage? m, bool once = false)
    {
        if (s.Notices.Add(to, kind, about, who, once: once) && m != null)
        {
            Push(s, to, m);
        }
    }

    internal static void Push(ServerContext s, string to, PushMessage m) =>
        _ = Task.Run(() => s.Push.SendAsync([to], m, d => s.Pairing.Devices.Any(x => x.Id == d && x.AccountId == to)));

    /// <summary>A like on someone's clip or review. Likes stay quiet: they wait under Notifications.</summary>
    internal static void Liked(ServerContext s, Account me, string owner, string about)
    {
        if (owner != me.Id)
        {
            Tell(s, owner, "like", about, me.Id, null, once: true);
        }
    }

    // ------------------------------------------------------------------ the feed

    private static void MapFeed(WebApplication app, ServerContext s)
    {
        // ?kind=clips|screenshots|scenes|reviews, ?who=<account> for one person's page, ?before=<cursor> for the next part. Newest first.
        app.MapGet("/api/social/feed", (HttpContext ctx, string? kind, string? who, string? before) =>
        {
            var me = Me(ctx).Id;
            if (who != null && !s.Social.MaySee(me, who))
            {
                return Error("This page is private.", 403);
            }
            var people = who != null ? new HashSet<string> { who } : [me, .. s.Social.Following(me)];
            var posts = new List<(string Key, Func<object> Dto)>();
            if (kind is not ("reviews" or "scenes") && s.Clips.Enabled)
            {
                // What was shared: your own private clips stay on the Clips page. Screenshots have no page like that, so
                // the private ones are on your own page, where nobody else sees them.
                posts.AddRange(s.Clips.All.Where(c => c.Deleted == null && (!c.Private || c.IsShot && who == me) && (kind is not ("clips" or "screenshots") || c.IsShot == (kind == "screenshots")) && (who != null ? c.IsOn(who) : people.Contains(c.AccountId)) && ClipsApi.MaySee(s, ctx, c))
                    .Select(c => (Key(c.Added, c.Id), (Func<object>)(() => new { type = "clip", clip = ClipsApi.Dto(s, ctx, c) }))));
            }
            if (kind is not ("clips" or "screenshots" or "reviews"))
            {
                posts.AddRange(s.Scenes.All.Where(x => people.Contains(x.AccountId) && ScenesApi.Posted(s, Me(ctx), x))
                    .Select(x => (Key(x.Added, x.Id), (Func<object>)(() => new { type = "scene", scene = ScenesApi.Dto(s, ctx, x) }))));
            }
            if (kind is not ("clips" or "screenshots" or "scenes"))
            {
                posts.AddRange(s.Social.Reviews.Where(r => people.Contains(r.AccountId) && MaySee(s, ctx, r) && (r.Shared || who == me))
                    .Select(r => (Key(r.Added, r.Id), (Func<object>)(() => new { type = "review", review = ReviewDto(s, ctx, r) }))));
            }
            var page = posts.Where(p => before == null || string.CompareOrdinal(p.Key, before) < 0).OrderByDescending(p => p.Key, StringComparer.Ordinal).Take(Part + 1).ToList();
            return Results.Ok(new { posts = page.Take(Part).Select(p => p.Dto()).ToList(), next = page.Count > Part ? page[Part - 1].Key : null });
        });

        // Beside the feed, and the number on the tab.
        app.MapGet("/api/social", (HttpContext ctx) =>
        {
            var me = Me(ctx).Id;
            var following = s.Social.Following(me).ToHashSet();
            return Results.Ok(new
            {
                requests = s.Social.Requests(me).Select(s.Accounts.Get).OfType<Account>().Select(a => PersonDto(s, ctx, a)),
                loved = s.Social.Reviews.Where(r => r.Score >= 9 && following.Contains(r.AccountId) && MaySee(s, ctx, r)).OrderByDescending(r => r.Added)
                    .DistinctBy(r => (r.Kind, r.Title.ToLowerInvariant(), r.Year, r.Season)).Take(4).Select(r => ReviewDto(s, ctx, r)),
                following = following.Count,
                shots = s.Clips.Enabled && s.Clips.All.Any(c => c.IsShot && !c.Private && c.Deleted == null && (c.AccountId == me || following.Contains(c.AccountId) && ClipsApi.MaySee(s, ctx, c))),
                scenes = s.Scenes.All.Any(x => (x.AccountId == me || following.Contains(x.AccountId)) && ScenesApi.Posted(s, Me(ctx), x)),
                savefile = s.Clips.Enabled && !s.Social.Of(me).NoSavefile,
            });
        });

        static string Key(DateTime at, string id) => at.ToUniversalTime().ToString("yyyyMMddHHmmssfffffff", System.Globalization.CultureInfo.InvariantCulture) + "-" + id;
    }

    // ------------------------------------------------------------------ people

    private static void MapPeople(WebApplication app, ServerContext s)
    {
        // Nobody is suggested: people are found by typing at least two letters of their name.
        app.MapGet("/api/social/people", (HttpContext ctx, string? q) =>
        {
            var words = Fold(q ?? "").TrimStart('@');
            if (words.Length < 2)
            {
                return Results.Ok(Array.Empty<object>());
            }
            return Results.Ok(s.Accounts.All.Where(a => a.Id != Me(ctx).Id)
                .Select(a => (Account: a, At: Math.Min(At(a.Username, words), At(Fold(a.Name), words)))).Where(x => x.At < 2)
                .OrderBy(x => x.At).ThenBy(x => x.Account.Name, StringComparer.CurrentCultureIgnoreCase).Take(20).Select(x => PersonDto(s, ctx, x.Account)));

            // The name or one of its words has to start with what was typed.
            static int At(string name, string q) => name.StartsWith(q, StringComparison.Ordinal) ? 0 : name.Split(' ', '.', '-', '_').Any(w => w.StartsWith(q, StringComparison.Ordinal)) ? 1 : 2;
        });

        app.MapGet("/api/social/people/{username}", (HttpContext ctx, string username) =>
        {
            if (s.Accounts.ByName(username) is not { } a)
            {
                return Error("There is nobody here by that name.", 404);
            }
            var p = s.Social.Of(a.Id);
            var open = s.Social.MaySee(Me(ctx).Id, a.Id);
            return Results.Ok(new
            {
                person = PersonDto(s, ctx, a),
                p.Bio,
                banner = Art(p.Banner),
                open,
                followers = s.Social.Followers(a.Id).Count,
                following = s.Social.Following(a.Id).Count,
                clips = open ? s.Clips.Enabled ? s.Clips.All.Count(c => !c.IsShot && c.IsOn(a.Id) && c.Deleted == null && ClipsApi.MaySee(s, ctx, c) && !c.Private) : 0 : (int?)null,
                shots = open ? s.Clips.Enabled ? s.Clips.All.Count(c => c.IsShot && c.IsOn(a.Id) && c.Deleted == null && ClipsApi.MaySee(s, ctx, c) && (!c.Private || a.Id == Me(ctx).Id)) : 0 : (int?)null,
                reviews = open ? s.Social.Reviews.Count(r => r.AccountId == a.Id && r.Shared) : (int?)null,
                scenes = open ? s.Scenes.All.Count(x => x.AccountId == a.Id && ScenesApi.Posted(s, Me(ctx), x)) : (int?)null,
                favorites = open ? p.Favorites.Select(f => FavoriteDto(s, f)) : null,
                shelf = open ? Shelf(s, ctx, a.Id, p) : null,
                awards = open ? s.Awards.All.Where(x => x.To == a.Id).GroupBy(x => x.Kind).OrderByDescending(g => g.Count()).Select(g => new { kind = g.Key, count = g.Count() }) : null,
                guesses = open ? GuessesApi.OnPage(s, a.Id, a.Id == Me(ctx).Id) : null,
                taste = open && s.Social.Follows(Me(ctx).Id, a.Id) == true ? TasteOf(s, ctx, a.Id) : null,
            });
        });

        app.MapPost("/api/social/people/{id}/follow", (HttpContext ctx, string id, FollowBody b) =>
        {
            var me = Me(ctx);
            if (s.Accounts.Get(id) is not { } a || a.Id == me.Id)
            {
                return Error("There is nobody here by that name.", 404);
            }
            var before = s.Social.Follows(me.Id, id);
            var now = s.Social.Follow(me.Id, id, b.On);
            FriendsChanged(s, me.Id, id);
            if (before == null && now != null)
            {
                if (now == true)
                {
                    Tell(s, id, "follow", me.Id, me.Id, new PushMessage("New follower", $"{me.Name} follows you now.", "/u/" + me.Username, "follow:" + me.Id), once: true);
                }
                else
                {
                    // Waits for an answer on top of their notifications (Social.Requests), not as a line of its own.
                    Push(s, id, new PushMessage("Follow request", $"{me.Name} wants to follow you.", "/notifications", "follow:" + me.Id));
                }
            }
            return Results.Ok(PersonDto(s, ctx, a));
        });

        // Your answer to someone who asked to follow you.
        app.MapPost("/api/social/requests/{id}", (HttpContext ctx, string id, AnswerBody b) =>
        {
            var me = Me(ctx);
            if (!s.Social.Answer(me.Id, id, b.Accept) || s.Accounts.Get(id) is not { } a)
            {
                return Error("That request was taken back.", 404);
            }
            FriendsChanged(s, me.Id, id);
            if (b.Accept)
            {
                Tell(s, id, "accepted", me.Id, me.Id, new PushMessage("Request accepted", $"You follow {me.Name} now.", "/u/" + me.Username, "follow:" + me.Id));
            }
            return Results.Ok(PersonDto(s, ctx, a));
        });

        app.MapDelete("/api/social/followers/{id}", (HttpContext ctx, string id) =>
        {
            s.Social.Follow(id, Me(ctx).Id, false);
            FriendsChanged(s, Me(ctx).Id, id);
            return Results.Ok();
        });

        // Your own lists. Other people's only show as numbers.
        app.MapGet("/api/social/follows", (HttpContext ctx) =>
        {
            var me = Me(ctx).Id;
            IEnumerable<object> List(IEnumerable<string> ids) => ids.Select(s.Accounts.Get).OfType<Account>().OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Select(a => PersonDto(s, ctx, a));
            return Results.Ok(new { following = List(s.Social.Following(me)), followers = List(s.Social.Followers(me)), asked = List(s.Social.Asked(me)),
                // People you follow who can't see your page: it is private and they don't follow you. Nothing on it can include them.
                outside = s.Social.Following(me).Where(x => !s.Social.MaySee(x, me)).ToList() });
        });

        app.MapGet("/api/social/img/{name}", (HttpContext ctx, string name) =>
        {
            var file = Path.Combine(s.Social.Folder, name);
            if (!Social.IsPictureName(name) || !File.Exists(file))
            {
                return Results.NotFound();
            }
            ctx.Response.Headers.CacheControl = "private, max-age=2592000, immutable";
            return Results.File(file, Path.GetExtension(name) switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" });
        });
    }

    /// <summary>The pins that are still there, and that the person looking can see.</summary>
    private static List<object> Shelf(ServerContext s, HttpContext ctx, string owner, SocialProfile p) => p.Shelf.Select(x => x.Split(':')).Select(x =>
        x[0] == "review" ? s.Social.Review(x[1]) is { Shared: true } r && r.AccountId == owner ? new { type = "review", review = ReviewDto(s, ctx, r) } : (object?)null
        : x[0] == "scene" ? s.Scenes.Get(x[1]) is { } scene && scene.AccountId == owner && ScenesApi.Posted(s, Me(ctx), scene) ? new { type = "scene", scene = ScenesApi.Dto(s, ctx, scene) } : null
        : s.Clips.Enabled && s.Clips.Get(x[1]) is { Deleted: null, Private: false } c && c.IsOn(owner) && ClipsApi.MaySee(s, ctx, c) ? new { type = "clip", clip = ClipsApi.Dto(s, ctx, c) } : null).OfType<object>().ToList();

    /// <summary>How your stars line up with theirs. Only what they shared counts; your own ratings count shared or not.</summary>
    private static object TasteOf(ServerContext s, HttpContext ctx, string other)
    {
        var mine = s.Social.Reviews.Where(r => r.AccountId == Me(ctx).Id && r.Season == null).OrderBy(r => r.Added).Select(r => new Rated(r.Kind, r.Title, r.Year, r.Score, r.ItemId, r.PosterUrl))
            .Concat(Cur.Host.Tickets.All.Reverse().Select(t => new Rated("movie", t.Title, t.Year, t.Score, t.ItemId, t.PosterUrl)));
        var theirs = s.Social.Reviews.Where(r => r.AccountId == other && r.Shared && r.Season == null).OrderBy(r => r.Added).Select(r => new Rated(r.Kind, r.Title, r.Year, r.Score, r.ItemId, r.PosterUrl));
        var t = Taste.Match(mine, theirs);
        object Dto(Taste.Both b) => new { b.Mine.Title, b.Mine.Year, poster = Poster(s, b.Mine.Poster ?? b.Theirs.Poster), mine = b.Mine.Points / 2.0, theirs = b.Theirs.Points / 2.0, page = Here(b.Mine.ItemId, b.Mine.Kind, b.Mine.Title, b.Mine.Year)?.Id ?? (Discover.IsDatabaseId(b.Mine.ItemId) ? b.Mine.ItemId : null) };
        return new { t.Common, need = Math.Max(0, Taste.Least - t.Common), t.Percent, apart = t.Apart.Select(Dto), loved = t.Loved.Select(Dto) };
    }

    private static object FavoriteDto(ServerContext s, Favorite f) => new { f.ItemId, f.Title, f.Year, poster = Poster(s, f.Poster), page = Here(f.ItemId, "movie", f.Title, f.Year)?.Id ?? Here(f.ItemId, "show", f.Title, f.Year)?.Id ?? (Discover.IsDatabaseId(f.ItemId) ? f.ItemId : null) };

    private static string Fold(string s) =>
        string.Concat(s.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD).Where(ch => char.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark));

    // ------------------------------------------------------------------ your own page

    private static void MapMine(WebApplication app, ServerContext s)
    {
        object Mine(HttpContext ctx)
        {
            var p = s.Social.Of(Me(ctx).Id);
            return new { p.Bio, p.Private, p.HideDates, picture = Art(p.Picture), banner = Art(p.Banner), favorites = p.Favorites.Select(f => FavoriteDto(s, f)), savefile = !p.NoSavefile };
        }

        app.MapGet("/api/social/me", (HttpContext ctx) => Results.Ok(Mine(ctx)));

        app.MapPut("/api/social/me", (HttpContext ctx, PageBody b) =>
        {
            s.Social.Change(Me(ctx).Id, p => p with
            {
                Bio = b.Bio == null ? p.Bio : Clips.Clean(b.Bio.ReplaceLineEndings(" "), Social.MaxBio) ?? "",
                Private = b.Private ?? p.Private,
                HideDates = b.HideDates ?? p.HideDates,
                NoSavefile = b.Savefile is { } show ? !show : p.NoSavefile,
                Favorites = b.Favorites == null ? p.Favorites : b.Favorites.Distinct().Take(Social.MaxFavorites).Select(id => Pick(id, p)).OfType<Favorite>().ToList(),
            });
            return Results.Ok(Mine(ctx));

            static Favorite? Pick(string id, SocialProfile p) =>
                Cur.Host.Library.Find(id) is { Kind: MediaKind.Movie or MediaKind.Show } i ? new Favorite(i.Id, i.Title, i.Year, i.PosterUrl)
                : p.Favorites.FirstOrDefault(f => f.ItemId == id)
                ?? (Cur.Host.Tickets.Of(id) is { } t ? new Favorite(t.ItemId, t.Title, t.Year, t.PosterUrl) : null);
        });

        // A review or clip on top of your page, or off it again.
        app.MapPost("/api/social/shelf", (HttpContext ctx, PinBody b) =>
        {
            var me = Me(ctx).Id;
            var id = b.About[(b.About.IndexOf(':') + 1)..];
            if (b.On && !(b.About.StartsWith("review:", StringComparison.Ordinal) ? s.Social.Review(id) is { Shared: true } r && r.AccountId == me
                : b.About.StartsWith("scene:", StringComparison.Ordinal) ? s.Scenes.Get(id) is { Shared: true, Ready: true } scene && scene.AccountId == me
                : b.About.StartsWith("clip:", StringComparison.Ordinal) && s.Clips.Get(id) is { Deleted: null, Private: false } c && c.IsOn(me)))
            {
                return Error("Only what you share on your page can be pinned there.");
            }
            // What is gone or hidden by now doesn't take up a place.
            var there = Shelf(s, ctx, me, s.Social.Of(me)).Count;
            if (b.On && there >= Social.MaxShelf && !s.Social.Of(me).Shelf.Contains(b.About))
            {
                return Error($"Your top shelf holds {Social.MaxShelf}. Take something off it first.");
            }
            s.Social.Change(me, p => p with { Shelf = b.On ? [b.About, .. p.Shelf.Where(x => x != b.About).Take(50)] : p.Shelf.Where(x => x != b.About).ToList() });
            return Results.Ok(new { pinned = b.On });
        });

        foreach (var (path, banner) in new[] { ("/api/social/me/picture", false), ("/api/social/me/banner", true) })
        {
            app.MapPut(path, async (HttpContext ctx) =>
            {
                using var ms = new MemoryStream();
                var buf = new byte[81920];
                int n;
                while ((n = await ctx.Request.Body.ReadAsync(buf, ctx.RequestAborted)) > 0)
                {
                    if (ms.Length + n > MaxPicture)
                    {
                        return Error("That picture is too big.", 413);
                    }
                    ms.Write(buf, 0, n);
                }
                return Guard(() =>
                {
                    var file = s.Social.SavePicture(ms.ToArray());
                    s.Social.Change(Me(ctx).Id, p => banner ? p with { Banner = file } : p with { Picture = file });
                    return Results.Ok(Mine(ctx));
                });
            });
            app.MapDelete(path, (HttpContext ctx) =>
            {
                s.Social.Change(Me(ctx).Id, p => banner ? p with { Banner = null } : p with { Picture = null });
                return Results.Ok(Mine(ctx));
            });
        }
    }

    // ------------------------------------------------------------------ reviews

    /// <summary>Stars for a show, for yourself until it's shared.</summary>
    internal static Review OfShow(string accountId, MediaItem show, int points, Cinema.SeasonOf? season = null) => new Review
    {
        Id = Social.NewId(), AccountId = accountId, ItemId = show.Id, Kind = "show", Title = show.Title, Year = show.Year, PosterUrl = season?.Poster ?? show.PosterUrl, Genre = show.Genres.FirstOrDefault(), Season = season?.Number, SeasonTitle = season?.Title, Shared = false,
    }.Rated(points);

    /// <summary>Someone's rating of every season the library has (0: none yet). Specials aren't a season here.</summary>
    internal static List<(int Number, int Points)> SeasonScores(Social social, MediaLibrary library, string accountId, MediaItem show) =>
        Cinema.SeasonOf.All(library, show).Select(x => (x.Number, social.ReviewOf(accountId, show.Id, 0, x.Number)?.Score ?? 0)).ToList();

    /// <summary>What to suggest for the whole show: the median, once every season has its rating.</summary>
    internal static int? Suggested(IReadOnlyList<(int Number, int Points)> seasons) =>
        seasons.Count > 1 && seasons.All(x => x.Points > 0) ? Rating.Median(seasons.Select(x => x.Points)) : null;

    private static void MapReviews(WebApplication app, ServerContext s)
    {
        object TicketDto(Ticket t) => new { t.ItemId, t.Title, t.Year, poster = Poster(s, t.PosterUrl), t.When, t.Runtime, t.Seat, t.Number, t.Stars, points = t.Score, t.Genre, t.Director, t.Note, t.Marked, inLibrary = Cur.Host.Library.Find(t.ItemId) != null };

        // What the rating screen opens with: the ticket, and what was written before.
        app.MapGet("/api/social/review", (HttpContext ctx, string id, int? number, int? season) =>
        {
            var ticket = TicketOf(id, number);
            var review = s.Social.ReviewOf(Me(ctx).Id, id, ticket?.Number ?? 0, season);
            // For a whole show: how its seasons were rated, and what that comes to.
            var seasons = season == null && Cur.Host.Library.Find(id) is { Kind: MediaKind.Show } show ? SeasonScores(s.Social, Cur.Host.Library, Me(ctx).Id, show) : null;
            return Results.Ok(new { ticket = ticket == null ? null : TicketDto(ticket), review = review == null ? null : ReviewDto(s, ctx, review), seasons = seasons?.Count(x => x.Points > 0), suggest = seasons == null ? null : Suggested(seasons) });
        });

        app.MapPost("/api/social/reviews", async (HttpContext ctx, ReviewBody b) =>
        {
            var me = Me(ctx);
            var item = Cur.Host.Library.Find(b.ItemId);
            var points = Rating.Of(b.Points, b.Stars);
            var text = Clips.Clean(b.Text, Social.MaxText);
            if (points == 0 && text == null)
            {
                return Error("Give it some stars, or write something.");
            }
            if (item?.Kind == MediaKind.Show)
            {
                var season = b.Season is { } n ? Cinema.SeasonOf.Find(Cur.Host.Library, item, n) : null;
                if (b.Season != null && season == null)
                {
                    return Error("That season isn't here any more.", 404);
                }
                if (season == null)
                {
                    await RateAsync(item, points);
                }
                var r = s.Social.Put(OfShow(me.Id, item, points, season) with { Text = text, Shared = b.Share, Spoiler = b.Spoiler });
                if (season == null)
                {
                    GuessesApi.Rated(s, me, item.Id, "show", item.Title, item.Year, points);
                }
                return Results.Ok(new { ticket = (object?)null, review = ReviewDto(s, ctx, r) });
            }
            var ticket = TicketOf(b.ItemId, b.Number);
            if (ticket == null && item is { Kind: MediaKind.Movie })
            {
                // Reviewing a movie says it was seen: it gets its ticket.
                if (!Cur.Host.Library.IsWatched(item))
                {
                    Cur.Cinema.Mark(item, true);
                }
                ticket = Cur.Host.Tickets.Of(item.Id) ?? Cur.Host.Tickets.Add(item, DateTime.Now, marked: true);
            }
            if (ticket == null)
            {
                return Error("Only movies and shows can be reviewed.", 404);
            }
            var latest = Cur.Host.Tickets.Of(ticket.ItemId)?.Number == ticket.Number;
            var had = s.Social.ReviewOf(me.Id, ticket.ItemId, ticket.Number);
            // Kept to yourself, the words go on your ticket in the Scrapbook. A note already there is never shown to anyone.
            ticket = Cur.Host.Tickets.Edit(ticket.ItemId, ticket.Number, note: b.Share ? null : text is { Length: > TicketBox.MaxNote } ? text[..TicketBox.MaxNote] : text, points: points) ?? ticket;
            if (item != null && latest)
            {
                await RateAsync(item, points);
            }
            if (latest)
            {
                GuessesApi.Rated(s, me, ticket.ItemId, "movie", ticket.Title, ticket.Year, points);
            }
            if (!b.Share)
            {
                if (had != null)
                {
                    s.Social.Remove(had.Id);
                }
                return Results.Ok(new { ticket = TicketDto(ticket), review = (object?)null });
            }
            var shared = s.Social.Put(new Review
            {
                Id = Social.NewId(), AccountId = me.Id, ItemId = ticket.ItemId, Kind = "movie", Title = ticket.Title, Year = ticket.Year, PosterUrl = ticket.PosterUrl, Genre = ticket.Genre,
                Text = text, Number = ticket.Number, Seat = ticket.Seat, When = ticket.When, Runtime = ticket.Runtime, Marked = ticket.Marked, Spoiler = b.Spoiler,
            }.Rated(points));
            return Results.Ok(new { ticket = TicketDto(ticket), review = (object?)ReviewDto(s, ctx, shared) });
        });

        app.MapDelete("/api/social/reviews/{id}", (HttpContext ctx, string id) =>
        {
            if (s.Social.Review(id) is not { } r || !MaySee(s, ctx, r))
            {
                return Results.Ok();
            }
            if (r.AccountId != Me(ctx).Id && !Me(ctx).IsAdmin)
            {
                return Error("Only the person who wrote a review, or an admin, can delete it.", 403);
            }
            s.Social.Remove(id);
            return Results.Ok();
        });

        IResult On(HttpContext ctx, string id, Func<Review, IResult> f) => Guard(() =>
            s.Social.Review(id) is { } r && MaySee(s, ctx, r) ? f(r) : Error("That review isn't here any more.", 404));
        IResult Now(HttpContext ctx, Review? r) => r == null ? Error("That review isn't here any more.", 404) : Results.Ok(ReviewDto(s, ctx, r));

        app.MapGet("/api/social/reviews/{id}", (HttpContext ctx, string id) => On(ctx, id, r => Results.Ok(ReviewDto(s, ctx, r))));
        app.MapPost("/api/social/reviews/{id}/like", (HttpContext ctx, string id, ClipLikeBody b) => On(ctx, id, r =>
        {
            var now = s.Social.Like(id, Me(ctx).Id, b.On);
            if (b.On && now != null)
            {
                Liked(s, Me(ctx), r.AccountId, "review:" + id);
            }
            return Now(ctx, now);
        }));
        app.MapGet("/api/social/reviews/{id}/comments", (HttpContext ctx, string id) =>
            On(ctx, id, r => Results.Ok(r.Comments.AsEnumerable().Reverse().Select(x => Talk.CommentDto(s, ctx, r.AccountId, "review:" + id, x)))));
        app.MapPost("/api/social/reviews/{id}/comments", (HttpContext ctx, string id, ClipCommentBody b) => On(ctx, id, r =>
        {
            var now = s.Social.Comment(id, Me(ctx), b.Text, b.To);
            if (now != null)
            {
                Talk.Said(s, Me(ctx), "review:" + id, r.AccountId, "/social/review/" + id, now.Comments, now.Comments[^1], r.Spoiler);
            }
            return Now(ctx, now);
        }));
        app.MapDelete("/api/social/reviews/{id}/comments/{cid}", (HttpContext ctx, string id, string cid) => On(ctx, id, r =>
            r.Comments.FirstOrDefault(x => x.Id == cid) is { } x && !ClipsApi.MayUncomment(ctx, r.AccountId, x)
                ? Error("You can only delete your own comments.", 403)
                : Now(ctx, s.Social.Uncomment(id, cid))));
    }

    // ------------------------------------------------------------------ on a title's page

    private const int MaxNote = 300;

    private static void MapTitles(WebApplication app, ServerContext s)
    {
        // What the people you follow made of a title. Someone who saw it twice shows with their latest.
        app.MapGet("/api/social/about", (HttpContext ctx, string id, string kind, string title, int? year) =>
        {
            var me = Me(ctx).Id;
            var following = s.Social.Following(me).ToHashSet();
            var ids = new HashSet<string> { id };
            if (Cur.Host.Library.Find(id) is { TmdbId: { } n })
            {
                ids.Add($"tmdb:{(kind == "show" ? "tv" : "movie")}:{n}");
            }
            var reviews = s.Social.Reviews.Where(r => r.Shared && r.Kind == kind && following.Contains(r.AccountId)
                    && (ids.Contains(r.ItemId) || r.Year == year && string.Equals(r.Title, title, StringComparison.OrdinalIgnoreCase)) && MaySee(s, ctx, r))
                .OrderByDescending(r => r.Added).DistinctBy(r => (r.AccountId, r.Season)).ToList();
            // The stars are for the title as a whole. Seasons show theirs on their own cards.
            var rated = reviews.Where(r => r.Score > 0 && r.Season == null).ToList();
            return Results.Ok(new { stars = rated.Count == 0 ? (double?)null : Math.Round(rated.Average(r => r.Score) / 2.0, 1), rated = rated.Count, reviews = reviews.Select(r => ReviewDto(s, ctx, r)) });
        });

        // A title for friends: people you follow, or who follow you. It is a message, also for those who can't write back yet.
        app.MapPost("/api/social/send", async (HttpContext ctx, SendBody b) =>
        {
            var me = Me(ctx);
            var to = (b.To ?? []).Distinct().Where(x => x != me.Id).ToList();
            if (to.Count is 0 or > 20 || to.Any(x => Messages.IsGroup(x) ? !MessagesApi.MaySend(s, me.Id, x) : s.Accounts.Get(x) == null || s.Social.Follows(me.Id, x) != true && s.Social.Follows(x, me.Id) != true))
            {
                return Error("Pick who to send it to.");
            }
            if (await MessagesApi.TitleAsync(s, b.ItemId, ctx.RequestAborted) is not { } title)
            {
                return Error("Only movies and shows can be sent.", 404);
            }
            var note = Clips.Clean(b.Note, MaxNote);
            var sent = to.Count(x => MessagesApi.Send(s, me, x, note, title, guess: b.Guesses != null && b.Guesses.TryGetValue(x, out var p) ? p : null) != null);
            return sent == 0 ? MessagesApi.Full() : Results.Ok(new { sent });
        });
    }

    private static Ticket? TicketOf(string id, int? number) =>
        number is { } n && n > 0 ? Cur.Host.Tickets.All.FirstOrDefault(t => t.ItemId == id && t.Number == n) : Cur.Host.Tickets.Of(id);

    /// <summary>The same stars on the media server, which may not answer.</summary>
    private static async Task RateAsync(MediaItem item, int points)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await Cur.Host.Library.RateAsync(item, points, cts.Token);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            Lightcone.Host.AppLog.Warn($"web: rating {item.Id}: {e.Message}");
        }
    }
}
