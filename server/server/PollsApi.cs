using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

public sealed record PollBody(List<string>? Ids, string? Message, int? Days);
public sealed record MoreTimeBody(int Days);
public sealed record VoteBody(List<string>? Ids);

/// <summary>Admins ask what can go to make room; everyone else votes. Deleting stays a step an admin takes on the title's page.</summary>
public static class PollsApi
{
    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    /// <summary>Kids accounts aren't asked: the titles may not be for them.</summary>
    private static List<Account> Voters(ServerContext s) => s.Accounts.All.Where(a => a.Role != Role.Kids).ToList();

    /// <summary>Polls this person hasn't answered yet.</summary>
    internal static int Waiting(ServerContext s, Account me) => me.Role == Role.Kids ? 0 : s.Polls.All.Count(p => p.IsOpen && !p.Votes.ContainsKey(me.Id));

    public static void Map(WebApplication app, ServerContext s)
    {
        // Everything on this server with its size and views, for picking what to ask about.
        app.MapGet("/api/admin/space", async (HttpContext ctx, CancellationToken ct) =>
        {
            if (!s.Jellyfin.Ready)
            {
                return Error("The server is still starting. Try again in a moment.", 503);
            }
            try
            {
                IReadOnlyDictionary<string, SpaceTitle> titles;
                try
                {
                    titles = await Drives.AnswerAsync(s.Space.TitlesAsync, ct);
                }
                catch (TimeoutException e)
                {
                    if (s.Space.Known is not { } known)
                    {
                        return Error(e.Message, 503);
                    }
                    titles = known;   // as it was before the NAS went quiet
                }
                var here = Library();
                return Results.Ok(new { scanning = await s.Space.ScanningAsync(ct), titles = titles.Values.Where(t => t.Size > 0 || t.Folders != null).OrderByDescending(t => t.Size).Select(t => TitleDto(s, here, t)), disks = await StorageApi.DisksAsync(s, ct) });
            }
            catch (HttpRequestException e)
            {
                AppLog.Warn($"space: {e.Message}");
                return Error("Jellyfin didn’t answer. Try again in a moment.", 502);
            }
        });

        app.MapGet("/api/polls", (HttpContext ctx) =>
        {
            var me = Me(ctx);
            if (me.Role == Role.Kids)
            {
                return Results.Ok(Array.Empty<object>());
            }
            var here = Library();
            return Results.Ok(s.Polls.All.Where(p => p.IsOpen || (p.Closed ?? p.Ends) > DateTime.UtcNow.AddDays(-14)).Select(p => Dto(s, me, here, p)));
        });

        app.MapPost("/api/admin/polls", async (HttpContext ctx, PollBody b, CancellationToken ct) =>
        {
            var ids = (b.Ids ?? []).Distinct().ToList();
            if (ids.Count is 0 or > Polls.MostOptions)
            {
                return Error($"Pick between 1 and {Polls.MostOptions} titles.");
            }
            IReadOnlyDictionary<string, SpaceTitle> all;
            try
            {
                all = await s.Space.TitlesAsync(ct);
            }
            catch (HttpRequestException)
            {
                return Error("Jellyfin didn’t answer. Try again in a moment.", 502);
            }
            var options = ids.Select(i => all.GetValueOrDefault(i)).OfType<SpaceTitle>().OrderByDescending(t => t.Size).ToList();
            if (options.Count < ids.Count)
            {
                return Error("One of those titles isn’t on the server any more.");
            }
            var me = Me(ctx);
            var message = b.Message?.Trim() is { Length: > 0 } m ? m[..Math.Min(m.Length, 300)] : null;
            if (s.Polls.Ask(me.Id, message, DateTime.UtcNow.AddDays(b.Days is > 0 and <= 60 ? b.Days.Value : Polls.UsualDays), options) is not { } poll)
            {
                return Error("There is a poll open already. Close it before asking again.", 409);
            }
            AppLog.Info($"polls: {me.Username} asked about {options.Count} titles");
            var text = options.Count == 1 ? $"Can “{options[0].Title}” go, to make room?" : $"{options.Count} titles could go to make room. Pick the ones you can do without.";
            foreach (var a in Voters(s).Where(a => a.Id != me.Id))
            {
                SocialApi.Tell(s, a.Id, "pollnew", poll.Id, me.Id, new PushMessage("Vote on what to remove", message ?? text, "/ballot", "poll:" + poll.Id));
            }
            return Results.Ok(Dto(s, me, Library(), poll));
        });

        app.MapPost("/api/polls/{id}/vote", (HttpContext ctx, string id, VoteBody b) =>
            Me(ctx).Role != Role.Kids && s.Polls.Vote(id, Me(ctx).Id, b.Ids ?? []) is { } p ? Results.Ok(Dto(s, Me(ctx), Library(), p)) : Error("This poll is closed.", 409));

        app.MapPost("/api/admin/polls/{id}/close", (HttpContext ctx, string id) =>
            s.Polls.Close(id) is { } p ? Results.Ok(Dto(s, Me(ctx), Library(), p)) : Error("This poll is closed.", 409));

        app.MapPost("/api/admin/polls/{id}/extend", (HttpContext ctx, string id, MoreTimeBody b) =>
            b.Days is not (> 0 and <= 30) ? Error("Add between 1 and 30 days.")
            : s.Polls.Extend(id, b.Days) is { } p ? Results.Ok(Dto(s, Me(ctx), Library(), p)) : Error("This poll is closed.", 409));

        app.MapDelete("/api/admin/polls/{id}", (string id) => s.Polls.Drop(id) ? Results.Ok() : Results.NotFound());
    }

    /// <summary>Closes polls whose time is up and tells whoever asked. A day before the end everyone hears about it, once.</summary>
    public static async Task RunAsync(ServerContext s, CancellationToken ct)
    {
        try
        {
            for (var n = 0; ; n++)
            {
                await Task.Delay(TimeSpan.FromMinutes(1), ct);
                if (n % 15 == 0 && s.Jellyfin.Ready && s.Polls.All.Any(p => p.IsOpen))
                {
                    try
                    {
                        await s.Space.TitlesAsync(ct);
                    }
                    catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || e is TaskCanceledException && !ct.IsCancellationRequested)
                    {
                        AppLog.Warn($"space: {e.Message}");
                    }
                }
                if (s.Polls.LastDay(DateTime.UtcNow) is { } last)
                {
                    foreach (var a in Voters(s))
                    {
                        SocialApi.Tell(s, a.Id, "pollsoon", last.Id, null, new PushMessage("The poll ends within a day",
                            last.Votes.ContainsKey(a.Id) ? "You’ve voted on what to remove, and can still change it." : "You haven’t voted on what to remove yet.", "/ballot", "poll:" + last.Id));
                    }
                }
                foreach (var p in s.Polls.All.Where(p => p.Closed == null && !p.IsOpen))
                {
                    if (s.Polls.Close(p.Id) != null && s.Accounts.Get(p.By) is { IsAdmin: true })
                    {
                        SocialApi.Tell(s, p.By, "poll", p.Id, null, new PushMessage("The vote is in", "See what people can do without.", "/ballot", "poll:" + p.Id));
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>The titles of the person looking, by Jellyfin's id: their page and poster.</summary>
    private static Dictionary<string, MediaItem> Library()
    {
        var d = new Dictionary<string, MediaItem>();
        foreach (var i in Cur.Host.Library.All.Where(i => i.Kind is MediaKind.Movie or MediaKind.Show))
        {
            if (Stats.JellyfinKey(i.Id) is { } key)
            {
                d.TryAdd(key, i);
            }
        }
        return d;
    }

    private static object TitleDto(ServerContext s, Dictionary<string, MediaItem> here, SpaceTitle t, int? votes = null)
    {
        var i = here.GetValueOrDefault(t.Id);
        return new { t.Id, t.Title, t.Year, t.Kind, t.Size, t.Episodes, t.People, t.Midway, t.Plays, t.Last, t.Added, t.Removed, t.Folders, votes, itemId = i?.Id, poster = SocialApi.Poster(s, i?.PosterUrl) };
    }

    private static object Dto(ServerContext s, Account me, Dictionary<string, MediaItem> here, Poll p)
    {
        var voters = Voters(s).Select(a => a.Id).ToHashSet();
        var votes = p.Votes.Where(v => voters.Contains(v.Key)).ToList();
        var mine = p.Votes.GetValueOrDefault(me.Id);
        // Others see how it stands once they've answered, so the first votes don't steer the rest.
        var shown = !p.IsOpen || mine != null || me.IsAdmin;
        // While it is open the numbers follow what people watch; after that they stay as they were.
        var now = p.IsOpen ? s.Space.Known : null;
        return new
        {
            p.Id, p.Message, p.Asked, p.Ends, p.Closed, open = p.IsOpen, by = SocialApi.By(s, p.By), mine,
            voted = votes.Count, voters = voters.Count,
            options = p.Options.Select(o => TitleDto(s, here, !o.Removed && now?.GetValueOrDefault(o.Id) is { } t ? t : o, shown ? votes.Count(v => v.Value.Contains(o.Id)) : null)),
        };
    }
}
