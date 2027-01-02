using Lightcone.Host.Cinema;
using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <summary>Suggestions for a watch party, from what everyone in it liked (<see cref="GroupPicks"/>).</summary>
public static class GroupPicksApi
{
    public static void Map(WebApplication app, ServerContext s)
    {
        app.MapGet("/api/parties/picks", async (HttpContext ctx, string? with) =>
        {
            var me = (Account)ctx.Items["account"]!;
            var ids = (with ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
            // The same people a party can be started with.
            if (ids.Count >= Parties.Most || ids.Any(x => x == me.Id || s.Accounts.Get(x) == null || !MessagesApi.MayWrite(s, me.Id, x)))
            {
                return Results.Json(new { error = "You can invite people once you follow each other." }, statusCode: 403);
            }
            var (items, people, got) = await For(s, me, ids, ctx.RequestAborted);
            object Dto(GroupPick p) => new
            {
                item = Cur.Map.Item(items[p.Title.Id]),
                why = p.Why == null ? null : new { p.Why.Kind, who = p.Why.Who.Select(x => x == me.Id ? null : s.Accounts.Get(x)?.Name), me = p.Why.Who.Contains(me.Id), p.Why.Titles },
            };
            return Results.Ok(new { people = ids.Prepend(me.Id).Select(x => SocialApi.By(s, x)), picks = got.Picks.Select(Dto), again = got.Again.Select(Dto), few = people[0].Ratings.Count < 5 });
        });
    }

    /// <summary>Picks for the one who asks, whose request this is, and the people with these ids.</summary>
    internal static async Task<(Dictionary<string, MediaItem> Items, List<PickPerson> People, GroupPicks.Result Got)> For(ServerContext s, Account me, List<string> ids, CancellationToken ct, int max = 19, IReadOnlySet<string>? skip = null)
    {
        var others = ids.Select(x => s.Accounts.Get(x)!).ToList();
        var homes = others.Select(s.Households.Get).ToList();
        // Somebody who hasn't been here since the server started: their library takes a moment.
        for (var i = 0; i < 20 && homes.Any(h => !h.Host.Library.All.Any()); i++)
        {
            await Task.Delay(150, ct);
        }
        var mine = Cur.Host.Library;
        // Only what everyone can play, as with an age limit. An adult's library that isn't there yet doesn't count against anything.
        var theirs = others.Zip(homes).Select(x => (Kid: x.First.Role == Role.Kids, Ids: x.Second.Host.Library.All.Where(Counts).Select(i => i.Id).ToHashSet())).Where(x => x.Kid || x.Ids.Count > 0).ToList();
        var playable = mine.All.Where(i => i.Kind == MediaKind.Episode && i.Playable && i.ParentId != null).Select(i => i.ParentId!).ToHashSet();
        var items = mine.All.Where(i => Counts(i) && (i.Kind == MediaKind.Show ? playable.Contains(i.Id) : i.Playable) && theirs.All(t => t.Ids.Contains(i.Id))).DistinctBy(i => i.Id).ToDictionary(i => i.Id);
        var find = new Finder(items.Values);
        var people = new List<PickPerson> { Person(s, me, mine, Cur.Host.Tickets, find, true) };
        people.AddRange(others.Zip(homes).Select(x => Person(s, x.First, x.Second.Host.Library, x.Second.Host.Tickets, find, false)));

        return (items, people, GroupPicks.For(items.Values.Select(i => new PickTitle(i.Id, i.Kind == MediaKind.Show, i.Title, i.Year, i.Genres, i.Directors, i.Collections, mine.IsAnime(i), i.Rating)).ToList(), people, max, skip));
    }

    private static bool Counts(MediaItem i) => i.Kind is MediaKind.Movie or MediaKind.Show && !i.NotInLibrary;

    /// <param name="asks">The one who asks: their own ratings can be mentioned to them, shared or not.</param>
    private static PickPerson Person(ServerContext s, Account a, MediaLibrary lib, TicketBox tickets, Finder find, bool asks)
    {
        var p = new PickPerson(a.Id);
        void Rate(string? id, int points, bool open)
        {
            if (id == null || points <= 0)
            {
                return;
            }
            p.Ratings[id] = points;
            if (open || asks)
            {
                p.Open.Add(id);
            }
            else
            {
                p.Open.Remove(id);
            }
        }
        foreach (var t in tickets.All.Reverse())
        {
            if (find.Of(t.ItemId, false, t.Title, t.Year) is { } id)
            {
                p.Seen.Add(id);
                Rate(id, t.Score, false);
            }
        }
        var reviews = s.Social.Reviews.Where(r => r.AccountId == a.Id).OrderBy(r => r.Added).ToList();
        // Seasons stand in for a show that has no rating of its own.
        foreach (var show in reviews.Where(r => r.Season != null && r.Score > 0).GroupBy(r => find.Of(r.ItemId, true, r.Title, r.Year)))
        {
            Rate(show.Key, Rating.Median(show.Select(r => r.Score)) ?? 0, show.All(r => r.Shared));
        }
        foreach (var r in reviews.Where(r => r.Season == null))
        {
            Rate(find.Of(r.ItemId, r.Kind == "show", r.Title, r.Year), r.Score, r.Shared);
        }
        foreach (var f in s.Social.Of(a.Id).Favorites)
        {
            if ((find.Of(f.ItemId, false, f.Title, f.Year) ?? find.Of(f.ItemId, true, f.Title, f.Year)) is { } id && !p.Ratings.ContainsKey(id))
            {
                // Favorites stand on their page, for everyone who may see it.
                Rate(id, 9, true);
            }
        }
        // In one go: asking each show for its episodes would walk the library for every one of them.
        HashSet<string> more = [], some = [];
        foreach (var i in lib.All)
        {
            if (i.Kind == MediaKind.Movie && find.Has(i.Id))
            {
                if (lib.IsWatched(i))
                {
                    p.Seen.Add(i.Id);
                }
            }
            else if (i.Kind == MediaKind.Episode && i.Playable && i.Season != 0 && i.ParentId is { } show && find.Has(show))
            {
                var watched = lib.IsWatched(i);
                if (watched || lib.PositionOf(i) != null)
                {
                    some.Add(show);
                }
                if (!watched && lib.Wanted(i))
                {
                    more.Add(show);
                }
            }
        }
        p.Seen.UnionWith(some.Where(x => !more.Contains(x)));
        p.Begun.UnionWith(some.Where(more.Contains));
        foreach (var id in find.Ids)
        {
            if (lib.Find(id) is { } i && lib.OnWatchlist(i))
            {
                p.Listed.Add(id);
            }
        }
        return p;
    }

    /// <summary>Reviews and tickets know a title by the id it had then: the library's, or the movie database's.</summary>
    private sealed class Finder
    {
        private readonly Dictionary<string, string> _keys = [];
        public IReadOnlyList<string> Ids { get; }

        public Finder(IReadOnlyCollection<MediaItem> items)
        {
            Ids = items.Select(i => i.Id).ToList();
            foreach (var i in items)
            {
                var show = i.Kind == MediaKind.Show;
                _keys.TryAdd(i.Id, i.Id);
                _keys.TryAdd(Name(show, i.Title, i.Year), i.Id);
                if (i.TmdbId != null)
                {
                    _keys.TryAdd($"{show}#{i.TmdbId}", i.Id);
                }
            }
        }

        private static string Name(bool show, string title, int? year) => $"{show}|{title.ToLowerInvariant()}|{year}";
        public bool Has(string id) => _keys.GetValueOrDefault(id) == id;
        public string? Of(string id, bool show, string title, int? year) =>
            _keys.GetValueOrDefault(id) ?? (Discover.Number(id) is { } n ? _keys.GetValueOrDefault($"{show}#{n}") : null) ?? _keys.GetValueOrDefault(Name(show, title, year));
    }
}
