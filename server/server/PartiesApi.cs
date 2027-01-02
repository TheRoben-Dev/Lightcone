using System.Collections.Concurrent;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

public sealed record PartyBody(string? ItemId, List<string>? People, double? Position, string? Group = null);
public sealed record PartyReportBody(bool Ready, int Jump, double Position, bool? Ended, bool? Apart, int? Since, string? Notes);
public sealed record PartyDoBody(string? What, double? Position, string? ItemId, int? From, bool? ByItself, bool? HostOnly);
public sealed record PartySayBody(string? Text, Gif? Gif);
public sealed record PartyMarkBody(int Seq, string? Kind, bool On);
public sealed record PartyThrowBody(string? Kind, uint? Seed);

/// <summary>Watch parties (<see cref="Parties"/>): starting one, asking people, and what the players say and hear.</summary>
public static class PartiesApi
{
    private const string Over = "This watch party is over.";

    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static string Device(HttpContext ctx) => ((PairedDevice)ctx.Items["device"]!).Id;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    /// <summary>Milliseconds since 1970, the clock the players set theirs by.</summary>
    private static double Ms(DateTime at) => (at - DateTime.UnixEpoch).TotalMilliseconds;

    public static void Map(WebApplication app, ServerContext s)
    {
        // Who is asked and who is here, as last told: the cards outside the player only show that.
        var told = new ConcurrentDictionary<string, string>();
        s.Parties.Changed += p =>
        {
            var (people, members, sign) = s.Parties.Peek(p.Id, x => (x.Invited.ToList(), x.Members.Select(m => m.Id).ToList(), $"{x.Title.Id} {string.Join(',', x.Invited)} {string.Join(',', x.Members.Select(m => m.Id))}"));
            if (people == null)
            {
                // Over, for everyone who was asked.
                told.TryRemove(p.Id, out _);
                foreach (var a in p.Invited.ToList())
                {
                    s.Live.Send(a, "party", _ => new { p.Id, over = true });
                    s.Live.Send(a, "parties", _ => new { });
                }
                return;
            }
            foreach (var m in members!)
            {
                s.Live.Send(m, "party", me => State(s, me, p.Id, -20));
            }
            if (!told.TryGetValue(p.Id, out var had) || had != sign)
            {
                told[p.Id] = sign!;
                foreach (var a in people)
                {
                    s.Live.Send(a, "parties", _ => new { });
                }
            }
        };

        // The player asks a few times and keeps the quickest answer: that tells how far its clock is off.
        app.MapGet("/api/parties/clock", () => Results.Ok(new { now = Ms(s.Parties.Now) }));

        // Parties you're in or asked to, for the card that leads to them.
        app.MapGet("/api/parties", (HttpContext ctx) =>
        {
            var me = Me(ctx);
            return Results.Ok(s.Parties.Mine(me.Id, p => p).Select(p => Card(s, me, p)).OfType<object>());
        });

        app.MapPost("/api/parties", (HttpContext ctx, PartyBody b) =>
        {
            var me = Me(ctx);
            var lib = Cur.Host.Library;
            if (lib.Find(b.ItemId ?? "") is not { } item || Playable(lib, item) is not { } play)
            {
                return Error("Only movies and shows in the library can be watched together.", 404);
            }
            // From a group everyone in it is asked, with one card there.
            var group = b.Group == null ? null : s.Messages.Group(me.Id, b.Group);
            if (b.Group != null && group == null)
            {
                return Error("You aren’t in this group any more.", 404);
            }
            if (group == null && Unknown(s, me, b.People) is { } no)
            {
                return no;
            }
            var people = group?.Others(me.Id).ToList() ?? b.People?.Distinct().ToList() ?? [];
            if (people.Count >= Parties.Most)
            {
                return Full();
            }
            var id = s.Parties.Start(me.Id, Title(play), b.Position ?? 0);
            if (group == null)
            {
                Ask(s, me, id, play, people);
            }
            else if (s.Parties.Invite(id, me.Id, people) != null)
            {
                Tell(s, me, id, play, [group.Id!]);
            }
            AppLog.Info($"party {id}: {me.Username} starts {play.Id} with {people.Count} asked");
            return Results.Ok(new { id, item = play.Id });
        });

        app.MapGet("/api/parties/{id}", (HttpContext ctx, string id) => State(s, Me(ctx), id, 0) is { } p ? Results.Ok(p) : Error(Over, 404));

        app.MapPost("/api/parties/{id}/join", (HttpContext ctx, string id) =>
        {
            var me = Me(ctx);
            if (s.Parties.Read(id, me.Id, p => p.Title) is not { } title)
            {
                return Error(Over, 404);
            }
            if (Find(Cur.Host.Library, title) == null)
            {
                return Error("This title isn’t in your library, so you can’t join.", 409);
            }
            return s.Parties.Join(id, me.Id, Device(ctx)) ? Results.Ok(State(s, me, id, 0)) : Error(Over, 404);
        });

        app.MapPost("/api/parties/{id}/people", (HttpContext ctx, string id, PartyBody b) =>
        {
            var me = Me(ctx);
            if (Unknown(s, me, b.People) is { } no)
            {
                return no;
            }
            if (s.Parties.Read(id, me.Id, p => p.Title) is not { } title)
            {
                return Error(Over, 404);
            }
            if (s.Parties.Invite(id, me.Id, b.People ?? []) is not { } added)
            {
                return Full();
            }
            if (Find(Cur.Host.Library, title) is { } item)
            {
                Tell(s, me, id, item, added);
            }
            return Results.Ok(State(s, me, id, 0));
        });

        // Every few seconds from each player, and at once when its picture stops or goes on.
        app.MapPost("/api/parties/{id}/report", (HttpContext ctx, string id, PartyReportBody b) =>
        {
            var me = Me(ctx);
            if (!s.Parties.Report(id, me.Id, Device(ctx), new(b.Ready, b.Jump, b.Position, b.Ended == true, b.Apart == true, Clips.Clean(b.Notes, 120))))
            {
                var there = s.Parties.Read(id, me.Id, p => p.Member(me.Id) == null ? "out" : "moved");
                return there == "moved" ? Error("You’re watching this party on another device now.", 409) : Error(Over, there == null ? 404 : 410);
            }
            return Results.Ok(State(s, me, id, b.Since ?? 0));
        });

        app.MapPost("/api/parties/{id}/do", (HttpContext ctx, string id, PartyDoBody b) =>
        {
            var me = Me(ctx);
            var lib = Cur.Host.Library;
            Parties.Done done;
            switch (b.What)
            {
                case "play" or "pause" or "seek":
                    done = s.Parties.Do(id, me.Id, b.What, b.Position ?? 0);
                    break;
                case "next":
                    if (lib.Find(b.ItemId ?? "") is not { } item || Playable(lib, item) is not { } play)
                    {
                        return Error("This title can't be played right now.", 404);
                    }
                    done = s.Parties.Next(id, me.Id, b.From ?? -1, Title(play), b.ByItself == true);
                    break;
                case "stay":
                    s.Parties.Stay(id, me.Id);
                    done = Parties.Done.Ok;
                    break;
                case "control":
                    s.Parties.SetHostOnly(id, me.Id, b.HostOnly == true);
                    done = Parties.Done.Ok;
                    break;
                default:
                    return Error("Unknown.");
            }
            return done switch
            {
                Parties.Done.HostOnly => Error("Only the host controls this party.", 403),
                Parties.Done.NotHere => Error(Over, 410),
                _ => State(s, me, id, 0) is { } p ? Results.Ok(p) : Error(Over, 404),
            };
        });

        app.MapPost("/api/parties/{id}/say", (HttpContext ctx, string id, PartySayBody b) =>
        {
            var text = b.Text?.Trim();
            var gif = Gifs.Check(b.Gif);
            if (string.IsNullOrEmpty(text) && gif == null || text?.Length > Parties.MaxText)
            {
                return Error(string.IsNullOrEmpty(text) ? "Write something first." : $"Keep it under {Parties.MaxText} characters.");
            }
            return s.Parties.Say(id, Me(ctx).Id, string.IsNullOrEmpty(text) ? null : text, gif) ? Results.Ok(State(s, Me(ctx), id, 0)) : Error(Over, 410);
        });

        app.MapPost("/api/parties/{id}/mark", (HttpContext ctx, string id, PartyMarkBody b) =>
        {
            s.Parties.Mark(id, Me(ctx).Id, b.Seq, b.Kind ?? "", b.On);
            return State(s, Me(ctx), id, 0) is { } p ? Results.Ok(p) : Error(Over, 410);
        });

        // Goes straight to the others' pictures, and is kept nowhere. Too many at once are let go without a word.
        app.MapPost("/api/parties/{id}/throw", (HttpContext ctx, string id, PartyThrowBody b) =>
        {
            var me = Me(ctx);
            if (s.Parties.Throw(id, me.Id, b.Kind ?? "") is { } t)
            {
                foreach (var to in t.To)
                {
                    s.Live.Send(to, "throw", _ => new { id, kind = b.Kind, who = me.Id, name = me.Name, seed = b.Seed ?? 0, house = t.House });
                }
            }
            return Results.Ok();
        });

        // Also sent by a page that is closing, which can only POST.
        app.MapPost("/api/parties/{id}/leave", (HttpContext ctx, string id) =>
        {
            s.Parties.Leave(id, Me(ctx).Id, Device(ctx));
            return Results.Ok();
        });

        app.MapDelete("/api/parties/{id}", (HttpContext ctx, string id) => s.Parties.Finish(id, Me(ctx).Id) ? Results.Ok() : Error("Only the host can end the party.", 403));
    }

    /// <summary>A party for people who just chose its title together (<see cref="SwipesApi"/>): nobody needs a message.</summary>
    internal static (string Party, string Item)? StartFor(ServerContext s, Account me, string itemId, List<string> people)
    {
        var lib = Cur.Host.Library;
        if (lib.Find(itemId) is not { } item || Playable(lib, item) is not { } play)
        {
            return null;
        }
        var id = s.Parties.Start(me.Id, Title(play));
        s.Parties.Invite(id, me.Id, people.Where(p => p != me.Id));
        AppLog.Info($"party {id}: {me.Username} starts {play.Id} after swiping");
        return (id, play.Id);
    }

    /// <summary>The party someone is watching in right now.</summary>
    internal static string? In(ServerContext s, string accountId) =>
        s.Parties.Mine(accountId, p => p.Member(accountId) is { } m && p.IsHere(m, s.Parties.Now) ? p.Id : null).OfType<string>().FirstOrDefault();

    /// <summary>
    /// Someone asked to join what this person watches (<see cref="WatchingApi"/>): into the party they are in, or a new one
    /// from where the film is. Null when that one is full.
    /// </summary>
    internal static string? LetIn(ServerContext s, Account me, Account guest, MediaItem item, double position)
    {
        var id = In(s, me.Id);
        if (id == null)
        {
            id = s.Parties.Start(me.Id, Title(item), position);
            AppLog.Info($"party {id}: {me.Username} lets {guest.Username} in on {item.Id}");
        }
        if (s.Parties.Invite(id, me.Id, [guest.Id]) == null)
        {
            return null;
        }
        // The page that asked goes there by itself. Whoever put the phone away gets the ordinary invitation.
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(8));
            if (s.Parties.Peek(id, p => p.Member(guest.Id) == null))
            {
                SocialApi.Push(s, guest.Id, new PushMessage($"{me.Name} lets you in", "Join the watch party in Lightcone.", "/party/" + id, "party:" + id));
            }
        });
        return id;
    }

    internal static IResult Full() => Error($"A watch party holds {Parties.Most} people.", 409);

    /// <summary>You can ask the people you can write to.</summary>
    private static IResult? Unknown(ServerContext s, Account me, List<string>? people) =>
        people?.Any(p => p == me.Id || s.Accounts.Get(p) == null || !MessagesApi.MayWrite(s, me.Id, p)) == true ? Error("You can invite people once you follow each other.", 403) : null;

    private static void Ask(ServerContext s, Account me, string id, MediaItem item, List<string> people)
    {
        if (s.Parties.Invite(id, me.Id, people) is { Count: > 0 } added)
        {
            Tell(s, me, id, item, added);
        }
    }

    /// <summary>The invitation: a card in the chat, and a notification on their devices.</summary>
    private static void Tell(ServerContext s, Account me, string id, MediaItem item, List<string> people)
    {
        var about = item.Kind == MediaKind.Episode && item.ParentId != null && Cur.Host.Library.Find(item.ParentId) is { } show ? show : item;
        var sent = new MessagesApi.TitleToSend(new(about.Id, about.Kind == MediaKind.Show ? "show" : "movie", about.Year), about.Title, about.PosterUrl);
        foreach (var to in people)
        {
            MessagesApi.Send(s, me, to, null, sent, party: id);
        }
    }

    // ------------------------------------------------------------------ titles

    /// <summary>What to play of it: a movie or an episode itself, a show's next episode.</summary>
    private static MediaItem? Playable(MediaLibrary lib, MediaItem i) =>
        i.Kind is MediaKind.Movie or MediaKind.Episode && i.Playable ? i : i.Kind == MediaKind.Show && lib.NextToPlay(i) is { Playable: true } n ? n : null;

    private static PartyTitle Title(MediaItem i) =>
        new(i.Id, i.Kind == MediaKind.Episode ? i.ParentTitle ?? i.Title : i.Title, i.Duration ?? 0);

    /// <summary>It in someone's library. Null when they can't play it, as with an age limit.</summary>
    private static MediaItem? Find(MediaLibrary lib, PartyTitle t) => lib.Find(t.Id) is { Playable: true } i ? i : null;

    // ------------------------------------------------------------------ what people see

    /// <summary>A party for the card that leads to it. Null when this person can't watch its title.</summary>
    private static object? Card(ServerContext s, Account me, Party p)
    {
        var (title, host, here, member) = s.Parties.Read(p.Id, me.Id, x => (x.Title, x.Host, x.Members.Select(m => m.Id).ToList(), x.Member(me.Id) != null));
        if (title == null || Find(s.Households.Get(me).Host.Library, title) is not { } item)
        {
            return null;
        }
        return new { p.Id, host = SocialApi.By(s, host), mine = host == me.Id, member, here = here.Select(x => SocialApi.By(s, x)), item = s.Households.Get(me).Map.Item(item) };
    }

    /// <summary>The whole party as this person sees it, with what was said after <paramref name="since"/>, or below 0 that many of the latest lines.</summary>
    internal static object? State(ServerContext s, Account me, string id, int since)
    {
        // (Names, pictures and the library are looked up after the lock is let go.)
        var got = s.Parties.Read(id, me.Id, p =>
        {
            var now = s.Parties.Now;
            var waiting = p.Playing && !p.Running ? p.Waiting(now).Select(m => m.Id).ToList() : [];
            return new
            {
                p.Title, p.Host, Invited = p.Invited.Where(x => p.Member(x) == null).ToList(),
                Members = p.Members.Select(m => (m.Id, Here: p.IsHere(m, now), Ready: p.IsReady(m))).ToList(),
                Lines = since < 0 ? p.Lines.TakeLast(-since).ToList() : p.Lines.Where(l => l.Seq > since).ToList(),
                Marks = p.Marks.ToList(), p.Last, p.HostOnly, p.Rev, p.Jump, p.Playing, p.Running, p.Started, p.Ended, p.Stay, p.Position, p.At, Waiting = waiting, Now = now,
            };
        });
        if (got == null)
        {
            return null;
        }
        var h = s.Households.Get(me);
        var item = Find(h.Host.Library, got.Title);
        var kid = me.Role == Role.Kids && item == null;
        return new
        {
            id, host = got.Host, mine = got.Host == me.Id, me = me.Id, hostOnly = got.HostOnly, rev = got.Rev, jump = got.Jump,
            playing = got.Playing, running = got.Running, started = got.Started, ended = got.Ended, stay = got.Stay,
            position = got.Position, at = Ms(got.At), now = Ms(got.Now), waiting = got.Waiting,
            title = kid ? "" : got.Title.Name,
            item = item == null ? null : h.Map.Item(item),
            members = got.Members.Select(m => new { who = SocialApi.By(s, m.Id), here = m.Here, ready = m.Ready }),
            invited = got.Invited.Select(x => SocialApi.By(s, x)),
            last = got.Last == null ? null : new { got.Last.No, who = SocialApi.By(s, got.Last.Who), got.Last.What, got.Last.Position },
            lines = got.Lines.Select(l => new { l.Seq, who = SocialApi.By(s, l.Who), mine = l.Who == me.Id, l.Text, l.Gif, @event = l.Event, at = l.At }),
            // All of them every time, as they also come to lines said long ago.
            marks = got.Marks.GroupBy(m => (m.Seq, m.Kind)).Select(g => new { g.Key.Seq, g.Key.Kind, who = g.Select(m => m.Who) }),
        };
    }
}
