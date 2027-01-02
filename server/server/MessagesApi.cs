namespace Lightcone.Web;

public sealed record MessageBody(string? Text, string? ItemId, string? Key = null, Gif? Gif = null, int? Guess = null);
public sealed record MessageMarkBody(string? Kind, bool On, uint? Seed);

public sealed record GroupBody(List<string>? People, string? Name, bool? Muted);

/// <summary>Messages between people who follow each other, and in groups of them. Nobody else, admins included, can open them here.</summary>
public static class MessagesApi
{
    private const int Part = 50;

    /// <summary>More unread from one person than this, and the rest has to wait.</summary>
    private const int MaxUnread = 200, MaxUnreadTitles = 10;

    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    /// <summary>Writing takes both following each other.</summary>
    internal static bool MayWrite(ServerContext s, string a, string b) => s.Social.Follows(a, b) == true && s.Social.Follows(b, a) == true;

    private const string NotIn = "You aren’t in this group any more.";

    /// <summary>To a person who follows back, or to a group this person is in.</summary>
    internal static bool MaySend(ServerContext s, string me, string to) =>
        Messages.IsGroup(to) ? s.Messages.Group(me, to) != null : to != me && s.Accounts.Get(to) != null && MayWrite(s, me, to);

    private static IResult No(string to) => Messages.IsGroup(to) ? Error(NotIn, 404) : Error("You can write to each other once you follow each other.", 403);

    /// <summary>Who somebody can watch with: people who follow them back, and everyone in a group they're in.</summary>
    internal static bool MayAsk(ServerContext s, string me, string who, string? group = null) =>
        who != me && s.Accounts.Get(who) != null && (MayWrite(s, me, who) || group != null && s.Messages.Group(me, group)?.People.Contains(who) == true);

    /// <summary>Who the chat is with, for its header and the list.</summary>
    private static object With(ServerContext s, string me, Chat c)
    {
        if (c.Id == null)
        {
            return SocialApi.By(s, c.Other(me));
        }
        return new
        {
            id = c.Id, name = NameOf(s, c, me), color = 0,
            group = new { named = c.Name != null, owner = c.Owner, muted = c.Muted.Contains(me), people = c.People.Select(p => SocialApi.By(s, p)) },
        };
    }

    /// <summary>A group's own name, or the first names of the others in it.</summary>
    private static string NameOf(ServerContext s, Chat c, string me)
    {
        if (c.Name != null)
        {
            return c.Name;
        }
        var names = c.Others(me).Select(p => s.Accounts.Get(p)?.Name.Split(' ')[0]).OfType<string>().ToList();
        return names.Count switch { 0 => "Just you", 1 => names[0], <= 4 => $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}", _ => $"{string.Join(", ", names.Take(3))} and {names.Count - 3} more" };
    }

    private static void MapGroups(WebApplication app, ServerContext s)
    {
        IResult? Strangers(Account me, List<string> people) =>
            people.Any(p => p == me.Id || s.Accounts.Get(p) == null || !MayWrite(s, me.Id, p)) ? Error("You can add people once you follow each other.", 403) : null;
        static string? Name(string? n) => Clips.Clean(n, Messages.MaxName);

        // What just happened is the last line in it.
        IResult Done(Account me, Chat? c, string? gone = null)
        {
            if (c == null)
            {
                return Error("That didn’t change anything. Have another look at the group.", 409);
            }
            TellAll(s, c, c.Messages[^1]);
            if (gone != null)
            {
                Tell(s, gone, c.Id!);
            }
            return Results.Ok(With(s, me.Id, c));
        }
        void Hello(Account me, Chat c, IEnumerable<string> people)
        {
            foreach (var p in people)
            {
                SocialApi.Push(s, p, new PushMessage($"{me.Name} added you to a group", NameOf(s, c, p), "/messages/" + c.Id, "chat:" + c.Id));
            }
        }

        app.MapPost("/api/groups", (HttpContext ctx, GroupBody b) =>
        {
            var me = Me(ctx);
            var people = (b.People ?? []).Distinct().ToList();
            if (people.Count < 2)
            {
                return Error("Pick at least two people.");
            }
            if (people.Count >= Messages.MaxPeople)
            {
                return Error($"A group holds {Messages.MaxPeople} people.", 409);
            }
            if (Strangers(me, people) is { } no)
            {
                return no;
            }
            var c = s.Messages.Make(me.Id, people, Name(b.Name));
            Hello(me, c, people);
            return Done(me, c);
        });

        app.MapPost("/api/groups/{id}", (HttpContext ctx, string id, GroupBody b) =>
        {
            var me = Me(ctx);
            if (s.Messages.Group(me.Id, id) is not { } c)
            {
                return Error(NotIn, 404);
            }
            if (b.Muted is { } muted)
            {
                s.Messages.Mute(me.Id, id, muted);
                return Results.Ok(With(s, me.Id, s.Messages.Between(me.Id, id)));
            }
            // The name it has already isn't a mistake.
            return Name(b.Name) == c.Name ? Results.Ok(With(s, me.Id, c)) : Done(me, s.Messages.Rename(me.Id, id, Name(b.Name)));
        });

        app.MapPost("/api/groups/{id}/people", (HttpContext ctx, string id, GroupBody b) =>
        {
            var me = Me(ctx);
            if (s.Messages.Group(me.Id, id) is not { } c)
            {
                return Error(NotIn, 404);
            }
            var news = (b.People ?? []).Distinct().Except(c.People).ToList();
            if (Strangers(me, news) is { } no)
            {
                return no;
            }
            if (c.People.Count + news.Count > Messages.MaxPeople)
            {
                return Error($"A group holds {Messages.MaxPeople} people.", 409);
            }
            if (s.Messages.Bring(me.Id, id, news) is { } now)
            {
                Hello(me, now, news);
                return Done(me, now);
            }
            return Done(me, null);
        });

        // Yourself to leave, and for the one who runs it also others.
        app.MapDelete("/api/groups/{id}/people/{who}", (HttpContext ctx, string id, string who) =>
        {
            var me = Me(ctx);
            if (s.Messages.Group(me.Id, id) is not { } c)
            {
                return Error(NotIn, 404);
            }
            return who != me.Id && c.Owner != me.Id ? Error("Only who made the group can remove people.", 403) : Done(me, s.Messages.Out(me.Id, id, who), who);
        });
    }

    public static void Map(WebApplication app, ServerContext s)
    {
        MapGroups(app, s);

        app.MapGet("/api/messages", (HttpContext ctx) =>
        {
            var me = Me(ctx);
            var chats = s.Messages.Of(me.Id).Where(c => c.Id != null || s.Accounts.Get(c.Other(me.Id)) != null)
                .Select(c => (Chat: c, Last: c.Messages.LastOrDefault(m => c.Sees(me.Id, m) && Shows(me, m)), Unread: c.Unread(me.Id).Count(m => Shows(me, m))))
                .Where(x => x.Last != null).ToList();
            return Results.Ok(new
            {
                unread = chats.Sum(x => x.Unread),
                chats = chats.Select(x => new
                {
                    with = With(s, me.Id, x.Chat), unread = x.Unread, mine = x.Last!.From == me.Id, text = Hushed(s, me, x.Last) ? null : x.Last.Text, gif = x.Last.Gif != null, title = x.Last.Title, swipe = x.Last.Swipe != null, at = x.Last.At,
                    from = x.Chat.Id == null ? null : s.Accounts.Get(x.Last.From)?.Name.Split(' ')[0], @event = Event(s, x.Last),
                }),
            });
        });

        app.MapGet("/api/messages/{id}", (HttpContext ctx, string id, string? before) =>
        {
            var me = Me(ctx);
            var group = Messages.IsGroup(id);
            if (group ? s.Messages.Group(me.Id, id) == null : s.Accounts.Get(id) == null || id == me.Id)
            {
                return Error(group ? NotIn : "That person isn't here any more.", 404);
            }
            var chat = s.Messages.Between(me.Id, id);
            var may = group || MayWrite(s, me.Id, id);
            if (chat.Messages.Count == 0 && !may)
            {
                return Error("You can write to each other once you follow each other.", 403);
            }
            var all = chat.Messages.Where(m => chat.Sees(me.Id, m) && Shows(me, m)).ToList();
            var end = before == null ? all.Count : Math.Max(0, all.FindIndex(m => m.Id == before));
            var from = Math.Max(0, end - Part);
            return Results.Ok(new { with = With(s, me.Id, chat), may, more = from > 0, messages = all[from..end].Select(m => Dto(s, me, m, group)) });
        });

        app.MapPost("/api/messages/{id}", async (HttpContext ctx, string id, MessageBody b) =>
        {
            var me = Me(ctx);
            if (!MaySend(s, me.Id, id))
            {
                return No(id);
            }
            var text = b.Text?.Replace("\r\n", "\n").Trim();
            if (text?.Length > Messages.MaxText)
            {
                return Error($"Keep it under {Messages.MaxText} characters.");
            }
            TitleToSend? title = null;
            if (b.ItemId != null && (title = await TitleAsync(s, b.ItemId, ctx.RequestAborted)) == null)
            {
                return Error("Only movies and shows can be sent.", 404);
            }
            var gif = Gifs.Check(b.Gif);
            if (string.IsNullOrEmpty(text) && title == null && gif == null)
            {
                return Error("Write something first.");
            }
            return Send(s, me, id, string.IsNullOrEmpty(text) ? null : text, title, b.Key is { Length: > 0 and <= 60 } ? b.Key : null, gif: gif, guess: Messages.IsGroup(id) ? null : b.Guess) is { } m ? Results.Ok(Dto(s, me, m, Messages.IsGroup(id))) : Full();
        });

        app.MapPost("/api/messages/{id}/seen", (HttpContext ctx, string id, SeenBody b) =>
        {
            var me = Me(ctx).Id;
            if (s.Messages.See(me, id, b.Until.ToUniversalTime()))
            {
                Tell(s, me, id);
            }
            return Results.Ok();
        });

        // Like the watch party's reactions, and it flies over the chat of everyone who has it open. No notification: the message it is on is already read.
        app.MapPost("/api/messages/{id}/{message}/mark", (HttpContext ctx, string id, string message, MessageMarkBody b) =>
        {
            var me = Me(ctx);
            if (!Parties.Kinds.Contains(b.Kind))
            {
                return Error("There is no such reaction.");
            }
            if (!MaySend(s, me.Id, id))
            {
                return No(id);
            }
            if (s.Messages.Between(me.Id, id).Messages.Find(m => m.Id == message) is not { } there || !Shows(me, there) || s.Messages.Mark(me.Id, id, message, b.Kind!, b.On) is not { } got)
            {
                return Error("That message isn't here any more.", 404);
            }
            if (got.Changed)
            {
                var c = s.Messages.Between(me.Id, id);
                foreach (var who in c.People)
                {
                    s.Live.Send(who, "mark", x => !c.Sees(x.Id, got.Message) || !Shows(x, got.Message) ? null
                        : new { with = c.Other(who), message, marks = Marks(s, x, got.Message), kind = b.Kind, seed = b.On ? b.Seed ?? 0 : (uint?)null, mine = x.Id == me.Id });
                }
            }
            return Results.Ok(new { marks = Marks(s, me, got.Message) });
        });

        app.MapDelete("/api/messages/{id}/{message}", (HttpContext ctx, string id, string message) =>
        {
            var was = s.Messages.Between(Me(ctx).Id, id).Messages.FirstOrDefault(m => m.Id == message);
            var scene = was?.Scene;
            if (!s.Messages.Remove(Me(ctx).Id, id, message))
            {
                return Error("That message isn't here any more.", 404);
            }
            if (scene != null && s.Scenes.Get(scene) is { Shared: false } && !s.Messages.HasScene(scene))
            {
                s.Scenes.Remove(scene);
            }
            if (was?.Guess is { } guess && !s.Messages.HasGuess(Me(ctx).Id, id, guess))
            {
                s.Guesses.Withdraw(guess);
            }
            TellAll(s, s.Messages.Between(Me(ctx).Id, id));
            return Results.Ok();
        });
    }

    internal static IResult Full() => Error("They have a lot from you already. Wait until they’ve had a look.", 429);

    internal sealed record TitleToSend(SentTitle Sent, string Title, string? Poster);

    internal static async Task<TitleToSend?> TitleAsync(ServerContext s, string itemId, CancellationToken ct)
    {
        if (Cur.Host.Library.Find(itemId) is { Kind: Lightcone.Host.Library.MediaKind.Movie or Lightcone.Host.Library.MediaKind.Show } i)
        {
            return new(new(i.Id, i.Kind == Lightcone.Host.Library.MediaKind.Show ? "show" : "movie", i.Year), i.Title, i.PosterUrl);
        }
        return await s.Discover.NameAsync(itemId, ct) is { } w ? new(new(itemId, w.Kind, w.Year), w.Title, w.Poster) : null;
    }

    /// <summary>Puts it in the chat and on their devices. Null when too much of this person's waits unread there already.</summary>
    internal static Message? Send(ServerContext s, Account me, string to, string? text, TitleToSend? title, string? key = null, string? party = null, Gif? gif = null, string? swipe = null, Scene? scene = null, int? guess = null)
    {
        var c = s.Messages.Between(me.Id, to);
        var others = c.Others(me.Id).ToList();
        var group = c.Id != null;
        if (group && !c.People.Contains(me.Id))
        {
            return null;
        }
        // In a group it's what nobody has read yet: one person who never looks doesn't stop the others.
        var unread = others.Count == 0 ? [] : c.Unread(others[0]).Where(m => m.From == me.Id && (title == null || m.Sent?.Id != title.Sent.Id) && others.All(o => m.At > c.Read.GetValueOrDefault(o))).ToList();
        if (unread.Count >= MaxUnread || !group && title != null && !MayWrite(s, me.Id, to) && unread.Count(m => m.Sent != null) >= MaxUnreadTitles)
        {
            return null;
        }
        // A guess is between two people.
        var guessed = title == null || party != null || group ? null : GuessesApi.Make(s, me, to, title, guess);
        var (m, news) = s.Messages.Add(me.Id, to, text, title?.Sent, scene?.Title ?? title?.Title, scene?.PosterUrl ?? title?.Poster, key, party, gif, swipe, scene?.Id, guessed?.Id);
        TellAll(s, c, m);
        foreach (var other in others.Where(o => !c.Muted.Contains(o)))
        {
            Notify(s, me, c, other, m, news, title, scene);
        }
        return m;
    }

    private static void Notify(ServerContext s, Account me, Chat c, string to, Message m, bool news, TitleToSend? title, Scene? scene)
    {
        var chat = c.Other(to);
        var (text, party, swipe) = (m.Text, m.Party, m.Swipe);
        // Who it is from, and in a group which one.
        var where = c.Id == null ? "" : $" in {NameOf(s, c, to)}";
        // A kids account may not be allowed this title: it only shows in the chat, and only if it is.
        if (swipe != null)
        {
            SocialApi.Push(s, to, new PushMessage($"{me.Name} wants to find something to watch with you", "Swipe together in Lightcone: the first title you all like wins.", "/swipe/" + swipe, "swipe:" + swipe));
        }
        else if (party != null)
        {
            // An invitation is for now, so it doesn't wait to see if the chat is read.
            SocialApi.Push(s, to, new PushMessage($"{me.Name} invites you to a watch party", s.Accounts.Get(to)!.Role == Role.Kids || title == null ? "Join in Lightcone." : title.Title, "/party/" + party, "party:" + party));
        }
        else if (news && (title == null || s.Accounts.Get(to)!.Role != Role.Kids))
        {
            var push = new PushMessage(scene != null ? c.Id == null ? $"{me.Name} sent you a scene" : $"{me.Name} sent a scene{where}" : title == null ? me.Name + where : c.Id == null ? $"{me.Name} sent you {title.Title}" : $"{me.Name} sent {title.Title}{where}", (scene is { Spoiler: true } ? null : Clips.Clean(text, 140)) ?? (scene != null ? "Watch it in Lightcone." : title == null ? c.Id == null ? "Sent you a GIF" : "Sent a GIF" : "Have a look at it in Lightcone."), "/messages/" + chat, "chat:" + chat);
            _ = Task.Run(() => PushUnreadAsync(s, chat, to, m.Id, push));
        }
    }

    /// <summary>To someone's open windows: what was written in a chat, or without a message that something else in it changed (read, deleted).</summary>
    private static void Tell(ServerContext s, string to, string with, Message? m = null) =>
        s.Live.Send(to, "chat", me => m != null && !Shows(me, m) ? null : new { with, message = m == null ? null : Dto(s, me, m, Messages.IsGroup(with)) });

    private static void TellAll(ServerContext s, Chat c, Message? m = null)
    {
        foreach (var p in c.People.Where(p => m == null || c.Sees(p, m)))
        {
            Tell(s, p, c.Other(p), m);
        }
    }

    internal static void TellBoth(ServerContext s, string a, string b) => TellAll(s, s.Messages.Between(a, b));

    /// <summary>Someone who has the chat open reads it at once, and needs no notification.</summary>
    private static async Task PushUnreadAsync(ServerContext s, string chat, string to, string id, PushMessage push)
    {
        await Task.Delay(TimeSpan.FromSeconds(2));
        if (s.Messages.Between(to, chat).Unread(to).Any(x => x.Id == id))
        {
            SocialApi.Push(s, to, push);
        }
    }

    /// <summary>The scene was deleted: its messages go with it, in everyone's open windows too.</summary>
    internal static void DropScene(ServerContext s, string id)
    {
        foreach (var c in s.Messages.DropScene(id))
        {
            TellAll(s, c);
        }
    }

    /// <summary>The words come with a scene that gives something away, and this person hasn't watched the title.</summary>
    private static bool Hushed(ServerContext s, Account me, Message m) => m.Scene != null && s.Scenes.Get(m.Scene) is { } x && ScenesApi.Covered(me, x);

    /// <summary>Scenes that were only sent, and that nobody has any more.</summary>
    internal static void TidyScenes(ServerContext s)
    {
        // (One that is a moment old may be on its way.)
        foreach (var x in s.Scenes.All.Where(x => x is { Ready: true, Shared: false } && x.Added < DateTime.UtcNow.AddMinutes(-1) && !s.Messages.HasScene(x.Id)))
        {
            s.Scenes.Remove(x.Id);
        }
    }

    /// <summary>A kids account only sees titles it has in its own library.</summary>
    private static bool Shows(Account me, Message m) =>
        m.Sent is not { } t || me.Role != Role.Kids || SocialApi.Here(t.Id, t.Kind, m.Title ?? "", t.Year) != null;

    /// <summary>The movies and shows this person was sent, by what each is called in their own library: the latest time, by whom and with what words.</summary>
    internal static IReadOnlyDictionary<string, Message> SentTo(ServerContext s, Account me)
    {
        var found = new Dictionary<string, Message>();
        var sent = s.Messages.Of(me.Id).Where(c => c.Id != null || s.Accounts.Get(c.Other(me.Id)) != null)
            .SelectMany(c => c.Messages.Where(m => m.From != me.Id && c.Sees(me.Id, m) && m.Sent != null && m.Party == null)).OrderByDescending(m => m.At);
        foreach (var m in sent.DistinctBy(m => m.Sent!.Id))
        {
            var here = SocialApi.Here(m.Sent!.Id, m.Sent.Kind, m.Title ?? "", m.Sent.Year)?.Id;
            if (here != null || me.Role != Role.Kids)
            {
                found.TryAdd(here ?? m.Sent.Id, m);
            }
        }
        return found;
    }

    private static IEnumerable<object> Marks(ServerContext s, Account me, Message m) =>
        (m.Marks ?? []).GroupBy(x => x.Kind).Select(g => new { kind = g.Key, mine = g.Any(x => x.Who == me.Id), count = g.Count(), who = g.Select(x => x.Who == me.Id ? "You" : s.Accounts.Get(x.Who)?.Name).OfType<string>() });

    private static object? Event(ServerContext s, Message m) => m.Event == null ? null : new { kind = m.Event, who = SocialApi.By(s, m.From), name = m.Text, people = (m.About ?? []).Select(p => SocialApi.By(s, p)) };

    private static object Dto(ServerContext s, Account me, Message m, bool group) => new
    {
        m.Id, mine = m.From == me.Id, text = m.Event == null ? m.Text : null, m.Gif, m.At, marks = Marks(s, me, m),
        from = group ? SocialApi.By(s, m.From) : null, @event = Event(s, m),
        title = m.Sent is not { } t ? null : new
        {
            name = m.Title, t.Kind, t.Year, poster = SocialApi.Poster(s, m.Poster),
            url = "/item/" + Uri.EscapeDataString(SocialApi.Here(t.Id, t.Kind, m.Title ?? "", t.Year)?.Id ?? t.Id),
        },
        scene = m.Scene != null && s.Scenes.Get(m.Scene) is { } x && ScenesApi.MaySee(s, me, x) ? ScenesApi.Brief(me, x) : null,
        guess = m.Guess == null ? null : GuessesApi.Dto(s, me, m.Guess),
        // Whether it can still be joined.
        party = m.Party == null ? null : new { id = m.Party, open = s.Parties.Read(m.Party, me.Id, _ => true) },
        swipe = m.Swipe == null ? null : new { id = m.Swipe, open = s.Swipes.Read(m.Swipe, me.Id, x => x.Party == null) },
    };
}
