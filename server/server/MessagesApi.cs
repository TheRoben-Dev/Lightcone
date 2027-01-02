namespace Lightcone.Web;

public sealed record MessageBody(string? Text, string? ItemId, string? Key = null, Gif? Gif = null, int? Guess = null);
public sealed record MessageMarkBody(string? Kind, bool On, uint? Seed);

/// <summary>Messages between people who follow each other. Nobody else, admins included, can open them here.</summary>
public static class MessagesApi
{
    private const int Part = 50;

    /// <summary>More unread from one person than this, and the rest has to wait.</summary>
    private const int MaxUnread = 200, MaxUnreadTitles = 10;

    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    /// <summary>Writing takes both following each other.</summary>
    internal static bool MayWrite(ServerContext s, string a, string b) => s.Social.Follows(a, b) == true && s.Social.Follows(b, a) == true;

    public static void Map(WebApplication app, ServerContext s)
    {
        app.MapGet("/api/messages", (HttpContext ctx) =>
        {
            var me = Me(ctx);
            var chats = s.Messages.Of(me.Id).Where(c => s.Accounts.Get(c.Other(me.Id)) != null)
                .Select(c => (Chat: c, Last: c.Messages.LastOrDefault(m => Shows(me, m)), Unread: c.Unread(me.Id).Count(m => Shows(me, m))))
                .Where(x => x.Last != null).ToList();
            return Results.Ok(new
            {
                unread = chats.Sum(x => x.Unread),
                chats = chats.Select(x => new { with = SocialApi.By(s, x.Chat.Other(me.Id)), unread = x.Unread, mine = x.Last!.From == me.Id, text = Hushed(s, me, x.Last) ? null : x.Last.Text, gif = x.Last.Gif != null, title = x.Last.Title, swipe = x.Last.Swipe != null, at = x.Last.At }),
            });
        });

        app.MapGet("/api/messages/{id}", (HttpContext ctx, string id, string? before) =>
        {
            var me = Me(ctx);
            if (s.Accounts.Get(id) == null || id == me.Id)
            {
                return Error("That person isn't here any more.", 404);
            }
            var chat = s.Messages.Between(me.Id, id);
            var may = MayWrite(s, me.Id, id);
            if (chat.Messages.Count == 0 && !may)
            {
                return Error("You can write to each other once you follow each other.", 403);
            }
            var all = chat.Messages.Where(m => Shows(me, m)).ToList();
            var end = before == null ? all.Count : Math.Max(0, all.FindIndex(m => m.Id == before));
            var from = Math.Max(0, end - Part);
            return Results.Ok(new { with = SocialApi.By(s, id), may, more = from > 0, messages = all[from..end].Select(m => Dto(s, me, m)) });
        });

        app.MapPost("/api/messages/{id}", async (HttpContext ctx, string id, MessageBody b) =>
        {
            var me = Me(ctx);
            if (s.Accounts.Get(id) == null || id == me.Id || !MayWrite(s, me.Id, id))
            {
                return Error("You can write to each other once you follow each other.", 403);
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
            return Send(s, me, id, string.IsNullOrEmpty(text) ? null : text, title, b.Key is { Length: > 0 and <= 60 } ? b.Key : null, gif: gif, guess: b.Guess) is { } m ? Results.Ok(Dto(s, me, m)) : Full();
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

        // Like the watch party's reactions, and it flies over the chat of both. No notification: the message it is on is already read.
        app.MapPost("/api/messages/{id}/{message}/mark", (HttpContext ctx, string id, string message, MessageMarkBody b) =>
        {
            var me = Me(ctx);
            if (!Parties.Kinds.Contains(b.Kind))
            {
                return Error("There is no such reaction.");
            }
            if (s.Accounts.Get(id) == null || !MayWrite(s, me.Id, id))
            {
                return Error("You can write to each other once you follow each other.", 403);
            }
            if (s.Messages.Between(me.Id, id).Messages.Find(m => m.Id == message) is not { } there || !Shows(me, there) || s.Messages.Mark(me.Id, id, message, b.Kind!, b.On) is not { } got)
            {
                return Error("That message isn't here any more.", 404);
            }
            if (got.Changed)
            {
                void To(string who, string with) => s.Live.Send(who, "mark", x => !Shows(x, got.Message) ? null
                    : new { with, message, marks = Marks(x, got.Message), kind = b.Kind, seed = b.On ? b.Seed ?? 0 : (uint?)null, mine = x.Id == me.Id });
                To(me.Id, id);
                To(id, me.Id);
            }
            return Results.Ok(new { marks = Marks(me, got.Message) });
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
            TellBoth(s, Me(ctx).Id, id);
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
        var unread = s.Messages.Between(me.Id, to).Unread(to).Where(m => title == null || m.Sent?.Id != title.Sent.Id).ToList();
        if (unread.Count >= MaxUnread || title != null && !MayWrite(s, me.Id, to) && unread.Count(m => m.Sent != null) >= MaxUnreadTitles)
        {
            return null;
        }
        var guessed = title == null || party != null ? null : GuessesApi.Make(s, me, to, title, guess);
        var (m, news) = s.Messages.Add(me.Id, to, text, title?.Sent, scene?.Title ?? title?.Title, scene?.PosterUrl ?? title?.Poster, key, party, gif, swipe, scene?.Id, guessed?.Id);
        TellBoth(s, me.Id, to, m);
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
            var push = new PushMessage(scene != null ? $"{me.Name} sent you a scene" : title == null ? me.Name : $"{me.Name} sent you {title.Title}", (scene is { Spoiler: true } ? null : Clips.Clean(text, 140)) ?? (scene != null ? "Watch it in Lightcone." : title == null ? "Sent you a GIF" : "Have a look at it in Lightcone."), "/messages/" + me.Id, "chat:" + me.Id);
            _ = Task.Run(() => PushUnreadAsync(s, me.Id, to, m.Id, push));
        }
        return m;
    }

    /// <summary>To someone's open windows: what was written in a chat, or without a message that something else in it changed (read, deleted).</summary>
    private static void Tell(ServerContext s, string to, string with, Message? m = null) =>
        s.Live.Send(to, "chat", me => m != null && !Shows(me, m) ? null : new { with, message = m == null ? null : Dto(s, me, m) });

    internal static void TellBoth(ServerContext s, string a, string b, Message? m = null)
    {
        Tell(s, a, b, m);
        Tell(s, b, a, m);
    }

    /// <summary>Someone who has the chat open reads it at once, and needs no notification.</summary>
    private static async Task PushUnreadAsync(ServerContext s, string from, string to, string id, PushMessage push)
    {
        await Task.Delay(TimeSpan.FromSeconds(2));
        if (s.Messages.Between(from, to).Unread(to).Any(x => x.Id == id))
        {
            SocialApi.Push(s, to, push);
        }
    }

    /// <summary>The scene was deleted: its messages go with it, in everyone's open windows too.</summary>
    internal static void DropScene(ServerContext s, string id)
    {
        foreach (var c in s.Messages.DropScene(id))
        {
            TellBoth(s, c.People[0], c.People[1]);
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
        var sent = s.Messages.Of(me.Id).Where(c => s.Accounts.Get(c.Other(me.Id)) != null)
            .SelectMany(c => c.Messages.Where(m => m.From != me.Id && m.Sent != null && m.Party == null)).OrderByDescending(m => m.At);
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

    private static IEnumerable<object> Marks(Account me, Message m) =>
        (m.Marks ?? []).GroupBy(x => x.Kind).Select(g => new { kind = g.Key, mine = g.Any(x => x.Who == me.Id), count = g.Count() });

    private static object Dto(ServerContext s, Account me, Message m) => new
    {
        m.Id, mine = m.From == me.Id, m.Text, m.Gif, m.At, marks = Marks(me, m),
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
