using Lightcone.Host.Library;

namespace Lightcone.Web;

public sealed record IntroSetBody(bool? Enabled);
/// <param name="Show">Jellyfin's id of the show.</param>
/// <param name="Off">No skipping in this show.</param>
/// <param name="Again">Forget what was found and listen again.</param>
public sealed record IntroShowBody(string? Show, bool? Off, bool Again = false);

/// <summary>Intros and credits for admins: how far the server is, and what it found in each show.</summary>
public static class IntrosApi
{
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    public static void Map(WebApplication app, ServerContext s)
    {
        app.MapGet("/api/admin/intros", () => Results.Ok(State(s)));
        app.MapPost("/api/admin/intros", (IntroSetBody b) =>
        {
            if (b.Enabled is { } on)
            {
                s.Intros.Set(on);
            }
            return Results.Ok(State(s));
        });
        app.MapPost("/api/admin/intros/look", () =>
        {
            s.Intros.Look();
            return Results.Ok(State(s));
        });
        app.MapPost("/api/admin/intros/show", (IntroShowBody b) =>
        {
            if (b.Show is not { Length: > 0 } show || s.Intros.Files?.Any(f => f.TitleId == show) != true)
            {
                return Error("Pick a show.");
            }
            if (b.Off is { } off)
            {
                s.Intros.TurnOff(show, off);
            }
            if (b.Again)
            {
                s.Intros.Look(show);
            }
            return Results.Ok(State(s));
        });
    }

    /// <summary>Gives a library the times found here, for what its own server says nothing about.</summary>
    public static void Attach(ServerContext s, MediaLibrary library, Func<string, ProbeInfo?> probe) => library.MoreMarkers = item =>
    {
        if (item.Kind is not (MediaKind.Movie or MediaKind.Episode) || Extras.Is(item.Id))
        {
            return [];
        }
        var seen = probe(item.Id);
        var length = seen?.Duration is > 0 ? seen.Duration : item.Duration;
        if (item.Kind == MediaKind.Episode && Stats.JellyfinKey(item.Id) is { } key)
        {
            var show = item.ParentId is { } p ? Stats.JellyfinKey(p) : null;
            if (show != null && s.Intros.IsOff(show))
            {
                return [];
            }
            if (s.Intros.Markers(key, show, length) is { Count: > 0 } found)
            {
                return found;
            }
            if (show != null)
            {
                s.Intros.Soon(show);
            }
        }
        // Not listened to, as with movies: the chapters may say it.
        return seen is { Chapters.Count: > 0, Duration: > 0 } && Intros.FromChapters(seen.Chapters, seen.Duration, item.Kind == MediaKind.Movie) is var (intro, credits)
            ? Intros.Markers(intro, credits, seen.Duration) : [];
    };

    private static object State(ServerContext s)
    {
        var c = s.Intros;
        var files = c.Files;
        var here = new Dictionary<string, MediaItem>();
        foreach (var i in Cur.Host.Library.All.Where(i => i.Kind == MediaKind.Show))
        {
            if (Stats.JellyfinKey(i.Id) is { } key)
            {
                here.TryAdd(key, i);
            }
        }
        var rows = (files ?? []).GroupBy(f => f.TitleId).Select(g =>
        {
            var page = here.GetValueOrDefault(g.Key);
            var seen = g.Select(c.Of).OfType<IntroResult>().ToList();
            return new
            {
                id = g.Key, g.First().Title, g.First().Year, itemId = page?.Id, poster = SocialApi.Poster(s, page?.PosterUrl), off = c.IsOff(g.Key),
                files = g.Count(), seen = seen.Count, intros = seen.Count(r => r.Intro != null), credits = seen.Count(r => r.Credits != null),
            };
        }).OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        return new
        {
            c.Enabled, ready = files != null, total = rows.Sum(r => r.files), seen = rows.Sum(r => r.seen), c.Waiting,
            now = c.Now is { } n ? new { n.Title, n.Part } : null, rows,
        };
    }
}

/// <summary>The same view of the server as the check-up has, and it also waits for the check-up and for moves: one reader at a time on a slow NAS.</summary>
public sealed class IntroWorld(Func<ServerContext> server, CheckWorld world) : IIntroWorld
{
    public async Task<bool> BusyAsync(CancellationToken ct) => server() is var s && (s.CheckUp.Now != null || s.Mover.Current != null) || await world.BusyAsync(ct);
    public Task<List<CheckFile>> ListAsync(string? titleId, CancellationToken ct) => world.ListAsync(titleId, ct);
}
