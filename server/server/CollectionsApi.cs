using System.Text.Json;
using System.Text.Json.Nodes;
using Lightcone.Host;
using Lightcone.Host.Jellyfin;
using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <summary>How a collection is sorted: release, title or custom, and then by Jellyfin's ids of its titles.</summary>
public sealed record ArrangedSet(string Id, string Order, List<string> Titles);

/// <summary>Jellyfin can't sort a collection by hand, and forgets another order when a title comes in, so Lightcone keeps it (collection-orders.json).</summary>
public sealed class Arranged(string file) : Shelf<ArrangedSet>(file)
{
    public ArrangedSet? Of(string id)
    {
        lock (Gate)
        {
            return Rows.FirstOrDefault(r => r.Id == id);
        }
    }

    /// <summary>The same, the way a library asks for it.</summary>
    public (CollectionOrder Order, IReadOnlyList<string> Titles)? For(string id) =>
        Of(id) is { } a ? (a.Order switch { "custom" => CollectionOrder.Custom, "title" => CollectionOrder.Title, _ => CollectionOrder.Release }, a.Titles) : null;

    public void Set(string id, string order, IReadOnlyList<string> titles)
    {
        lock (Gate)
        {
            Put([.. Rows.Where(r => r.Id != id), new ArrangedSet(id, order, order == "custom" ? [.. titles] : [])]);
        }
    }

    public void Forget(string id)
    {
        lock (Gate)
        {
            if (Rows.Any(r => r.Id == id))
            {
                Put([.. Rows.Where(r => r.Id != id)]);
            }
        }
    }
}

/// <param name="Order">release, title or custom (the order of <paramref name="Titles"/>).</param>
/// <param name="Titles">Everything in it from now on; left out, that stays as it is.</param>
public sealed record SharedSetBody(string? Name, string? About, string? Order, List<string>? Titles);

public sealed record CollectionTitleBody(string? Id, bool On);

/// <summary>Collections everyone sees, made and sorted by admins. They live in Jellyfin; a person's own ones don't (see ListsApi).</summary>
public static class CollectionsApi
{
    private const int MostTitles = 500;

    private static IResult Error(string text, int status = 400) => Results.Json(new { error = text }, statusCode: status);

    private static string Who(HttpContext ctx) => ((Account)ctx.Items["account"]!).Username;

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>A title's id at Jellyfin, from the site's.</summary>
    private static string Bare(string id) => id[(id.LastIndexOf(':') + 1)..];

    private static List<string>? Bare(List<string>? ids) => ids?.Select(Bare).Where(i => i.Length == 32 && i.All(char.IsAsciiHexDigit)).Distinct().ToList();

    private static string Key(string name) => MediaLibrary.ServerCollectionId(name.Trim());

    private static bool Known(string? order) => order is null or "release" or "title" or "custom";

    public static void Map(WebApplication app, ServerContext s)
    {
        string Prefix() => JellyfinSource.SourceIdFor(s.Jellyfin.ServerId) + ":";

        string Order(JsonElement set) => s.Arranged.Of(Str(set, "Id")!)?.Order ?? (Str(set, "DisplayOrder") == "SortName" ? "title" : "release");

        async Task<List<JsonElement>> InsideAsync(JsonElement set, CancellationToken ct)
        {
            var inside = await s.Jellyfin.InCollectionAsync(Str(set, "Id")!, ct);
            return Sorted(inside, Order(set), s.Arranged.Of(Str(set, "Id")!)?.Titles);
        }

        object Public(JsonElement set, List<JsonElement> inside, bool whole, string? item)
        {
            var titles = inside.Select(t => Cur.Host.Library.Find(Prefix() + Str(t, "Id")) is { } i ? Cur.Map.Item(i) : null).ToList();
            return new
            {
                id = Str(set, "Id"),
                name = Str(set, "Name"),
                about = Str(set, "Overview"),
                order = Order(set),
                count = inside.Count,
                open = inside.Count > 1 ? MediaLibrary.ServerCollectionId(Str(set, "Name") ?? "") : null,
                covers = titles.Select(t => t?.Poster).OfType<string>().Take(3),
                has = item != null && inside.Any(t => Str(t, "Id") == item),
                titles = !whole ? null : inside.Select((t, n) => new
                {
                    id = Prefix() + Str(t, "Id"),
                    title = titles[n]?.Title ?? Str(t, "Name"),
                    year = titles[n]?.Year ?? (t.TryGetProperty("ProductionYear", out var y) && y.ValueKind == JsonValueKind.Number ? y.GetInt32() : (int?)null),
                    kind = Str(t, "Type") == "Series" ? "show" : "movie",
                    poster = titles[n]?.Poster,
                }),
            };
        }

        // Only ever a collection: the same call at Jellyfin deletes a film's files when it gets a film's id.
        async Task<JsonElement?> FindAsync(string id, CancellationToken ct) =>
            (await s.Jellyfin.CollectionsAsync(ct)).Where(c => Str(c, "Id") == id).Select(c => (JsonElement?)c).FirstOrDefault();

        // The one who changed it sees it right away, as long as that doesn't take long; the rest follows.
        async Task ChangedAsync()
        {
            s.Households.RefreshAll();
            await Task.WhenAny(Cur.Host.Jellyfin.RefreshAllAsync(), Task.Delay(TimeSpan.FromSeconds(6)));
        }

        async Task<string?> WrongNameAsync(string name, string? own, CancellationToken ct)
        {
            if (name.Length is 0 or > 80)
            {
                return "Give the collection a name of up to 80 characters.";
            }
            var at = MediaLibrary.ServerCollectionId(name);
            return (await s.Jellyfin.CollectionsAsync(ct)).Any(c => Str(c, "Id") != own && MediaLibrary.ServerCollectionId(Str(c, "Name") ?? "") == at) ? "There is a collection with that name already." : null;
        }

        app.MapGet("/api/admin/collections", async (string? item, CancellationToken ct) =>
        {
            using var few = new SemaphoreSlim(6);
            return Results.Ok(await Task.WhenAll((await s.Jellyfin.CollectionsAsync(ct)).Select(async set =>
            {
                await few.WaitAsync(ct);
                try
                {
                    return Public(set, await InsideAsync(set, ct), whole: false, item == null ? null : Bare(item));
                }
                finally
                {
                    few.Release();
                }
            })));
        });

        app.MapGet("/api/admin/collections/{id}", async (string id, CancellationToken ct) =>
            await FindAsync(id, ct) is { } set ? Results.Ok(Public(set, await InsideAsync(set, ct), whole: true, null)) : Error("That collection isn’t there any more.", 404));

        app.MapPost("/api/admin/collections", async (HttpContext ctx, SharedSetBody b, CancellationToken ct) =>
        {
            var name = (b.Name ?? "").Trim();
            if (await WrongNameAsync(name, null, ct) is { } wrong)
            {
                return Error(wrong, 409);
            }
            var titles = Bare(b.Titles) ?? [];
            if (!Known(b.Order))
            {
                return Error("That order isn’t known.");
            }
            if (titles.Count > MostTitles)
            {
                return Error($"A collection holds up to {MostTitles} titles.");
            }
            // Jellyfin keeps a collection in a folder with its first name, also when it is called something else by now.
            // Making another one with that name would take over the old one.
            var folders = (await s.Jellyfin.CollectionsAsync(ct)).Select(c => Key(Path.GetFileName(Str(c, "Path") ?? "").Replace("[boxset]", "", StringComparison.OrdinalIgnoreCase))).ToHashSet();
            var first = name;
            for (var n = 2; folders.Contains(Key(first)); n++)
            {
                first = $"{name} {n}";
            }
            var id = await s.Jellyfin.CreateCollectionAsync(first, titles, ct);
            await DescribeAsync(s, id, first == name ? null : name, b.About, ct);
            s.Arranged.Set(id, b.Order ?? "release", titles);
            // The first collection makes Jellyfin's library for them, which someone with a limit doesn't have yet.
            foreach (var a in s.Accounts.All.Where(a => a.Libraries != null))
            {
                await ServerApi.PolicyAsync(s, a, ct);
            }
            AppLog.Info($"server: {Who(ctx)} made the collection {name}");
            await ChangedAsync();
            return Results.Ok(new { id });
        });

        app.MapPut("/api/admin/collections/{id}", async (HttpContext ctx, string id, SharedSetBody b, CancellationToken ct) =>
        {
            if (await FindAsync(id, ct) is not { } set)
            {
                return Error("That collection isn’t there any more.", 404);
            }
            var name = b.Name?.Trim();
            if (name != null && name != Str(set, "Name") && await WrongNameAsync(name, id, ct) is { } wrong)
            {
                return Error(wrong, 409);
            }
            var titles = Bare(b.Titles);
            if (!Known(b.Order))
            {
                return Error("That order isn’t known.");
            }
            if (titles?.Count > MostTitles)
            {
                return Error($"A collection holds up to {MostTitles} titles.");
            }
            var had = (await InsideAsync(set, ct)).Select(t => Str(t, "Id")!).ToList();
            if (titles != null)
            {
                if (titles.Except(had).ToList() is { Count: > 0 } more)
                {
                    await s.Jellyfin.AddToCollectionAsync(id, more, ct);
                }
                if (had.Except(titles).ToList() is { Count: > 0 } less)
                {
                    await s.Jellyfin.RemoveFromCollectionAsync(id, less, ct);
                }
            }
            await DescribeAsync(s, id, name == Str(set, "Name") ? null : name, b.About == (Str(set, "Overview") ?? "") ? null : b.About, ct);
            s.Arranged.Set(id, b.Order ?? Order(set), titles ?? had);
            AppLog.Info($"server: {Who(ctx)} changed the collection {name ?? Str(set, "Name")}");
            await ChangedAsync();
            return Results.Ok();
        });

        // One title, from its own page.
        app.MapPost("/api/admin/collections/{id}/titles", async (HttpContext ctx, string id, CollectionTitleBody b, CancellationToken ct) =>
        {
            if (Bare([b.Id ?? ""]) is not [var title])
            {
                return Error("Only movies and shows in the library go in a collection.");
            }
            if (await FindAsync(id, ct) is not { } set)
            {
                return Error("That collection isn’t there any more.", 404);
            }
            if (b.On)
            {
                await s.Jellyfin.AddToCollectionAsync(id, [title], ct);
                if (s.Arranged.Of(id) is { Order: "custom" } own)
                {
                    s.Arranged.Set(id, own.Order, [.. own.Titles.Where(t => t != title), title]);
                }
            }
            else
            {
                await s.Jellyfin.RemoveFromCollectionAsync(id, [title], ct);
            }
            AppLog.Info($"server: {Who(ctx)} {(b.On ? "added a title to" : "took a title out of")} the collection {Str(set, "Name")}");
            await ChangedAsync();
            return Results.Ok();
        });

        app.MapDelete("/api/admin/collections/{id}", async (HttpContext ctx, string id, CancellationToken ct) =>
        {
            if (await FindAsync(id, ct) is not { } set)
            {
                return Error("That collection isn’t there any more.", 404);
            }
            await s.Jellyfin.DeleteItemAsync(id, ct);
            s.Arranged.Forget(id);
            AppLog.Info($"server: {Who(ctx)} deleted the collection {Str(set, "Name")}");
            await ChangedAsync();
            return Results.Ok();
        });
    }

    internal static List<JsonElement> Sorted(List<JsonElement> titles, string order, IReadOnlyList<string>? arranged)
    {
        string Name(JsonElement t) => Str(t, "SortName") ?? Str(t, "Name") ?? "";
        int Year(JsonElement t) => t.TryGetProperty("ProductionYear", out var y) && y.ValueKind == JsonValueKind.Number ? y.GetInt32() : int.MaxValue;
        var released = titles.OrderBy(Year).ThenBy(Name, StringComparer.CurrentCultureIgnoreCase);
        return order switch
        {
            "title" => titles.OrderBy(Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
            "custom" when arranged != null => released.OrderBy(t => arranged.ToList().IndexOf(Str(t, "Id")!) is >= 0 and var i ? i : int.MaxValue).ToList(),
            _ => released.ToList(),
        };
    }

    private static async Task DescribeAsync(ServerContext s, string id, string? name, string? about, CancellationToken ct)
    {
        var changes = new Dictionary<string, JsonNode?>();
        if (name != null)
        {
            changes["Name"] = name;
        }
        if (about != null)
        {
            changes["Overview"] = about.Trim() is var text && text.Length > 2000 ? text[..2000] : text;
        }
        if (changes.Count == 0)
        {
            return;
        }
        await s.Jellyfin.UpdateItemAsync(id, changes, ct);
        // Jellyfin looks a collection over by itself after it was made or filled, and can put back what it was called before.
        var turn = Turns.AddOrUpdate(id, 1, (_, n) => n + 1);
        _ = Task.Run(async () =>
        {
            try
            {
                for (var n = 0; n < 6; n++)
                {
                    await Task.Delay(TimeSpan.FromSeconds(4));
                    if (Turns.GetValueOrDefault(id) != turn || (await s.Jellyfin.CollectionsAsync(CancellationToken.None)).Where(c => Str(c, "Id") == id).Select(c => (JsonElement?)c).FirstOrDefault() is not { } now)
                    {
                        return;
                    }
                    if (changes.Any(c => (Str(now, c.Key) ?? "") != c.Value!.GetValue<string>()))
                    {
                        AppLog.Info($"server: Jellyfin undid a change to the collection {Str(now, "Name")}; making it again");
                        await s.Jellyfin.UpdateItemAsync(id, changes, CancellationToken.None);
                        s.Households.RefreshAll();
                    }
                }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException or JsonException)
            {
                AppLog.Warn($"server: looking after a collection: {e.Message}");
            }
        });
    }

    /// <summary>The latest change per collection: only that one is looked after.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> Turns = new();
}
