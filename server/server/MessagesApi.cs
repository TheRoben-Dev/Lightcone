namespace Lightcone.Web;

public sealed record MessageBody(string? Text, string? ItemId);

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
                chats = chats.Select(x => new { with = SocialApi.By(s, x.Chat.Other(me.Id)), unread = x.Unread, mine = x.Last!.From == me.Id, text = x.Last.Text, title = x.Last.Title, at = x.Last.At }),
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
            if (before == null)
            {
                s.Messages.Look(me.Id, id);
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
            if (string.IsNullOrEmpty(text) && title == null)
            {
                return Error("Write something first.");
            }
            return Send(s, me, id, string.IsNullOrEmpty(text) ? null : text, title) is { } m ? Results.Ok(Dto(s, me, m)) : Full();
        });

        app.MapPost("/api/messages/{id}/seen", (HttpContext ctx, string id, SeenBody b) =>
        {
            s.Messages.See(Me(ctx).Id, id, b.Until.ToUniversalTime());
            return Results.Ok();
        });

        app.MapDelete("/api/messages/{id}/{message}", (HttpContext ctx, string id, string message) =>
            s.Messages.Remove(Me(ctx).Id, id, message) ? Results.Ok() : Error("That message isn't here any more.", 404));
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
    internal static Message? Send(ServerContext s, Account me, string to, string? text, TitleToSend? title, string? party = null)
    {
        var unread = s.Messages.Between(me.Id, to).Unread(to).Where(m => title == null || m.Sent?.Id != title.Sent.Id).ToList();
        if (unread.Count >= MaxUnread || title != null && !MayWrite(s, me.Id, to) && unread.Count(m => m.Sent != null) >= MaxUnreadTitles)
        {
            return null;
        }
        var (m, news) = s.Messages.Add(me.Id, to, text, title?.Sent, title?.Title, title?.Poster, party);
        // A kids account may not be allowed this title: it only shows in the chat, and only if it is.
        if (party != null)
        {
            SocialApi.Push(s, to, new PushMessage($"{me.Name} invites you to a watch party", s.Accounts.Get(to)!.Role == Role.Kids || title == null ? "Join in Lightcone." : title.Title, "/party/" + party, "party:" + party));
        }
        else if (news && !s.Messages.IsLooking(to, me.Id) && (title == null || s.Accounts.Get(to)!.Role != Role.Kids))
        {
            SocialApi.Push(s, to, new PushMessage(title == null ? me.Name : $"{me.Name} sent you {title.Title}", Clips.Clean(text, 140) ?? "Have a look at it in Lightcone.", "/messages/" + me.Id, "chat:" + me.Id));
        }
        return m;
    }

    /// <summary>A kids account only sees titles it has in its own library.</summary>
    private static bool Shows(Account me, Message m) =>
        m.Sent is not { } t || me.Role != Role.Kids || SocialApi.Here(t.Id, t.Kind, m.Title ?? "", t.Year) != null;

    private static object Dto(ServerContext s, Account me, Message m) => new
    {
        m.Id, mine = m.From == me.Id, m.Text, m.At,
        title = m.Sent is not { } t ? null : new
        {
            name = m.Title, t.Kind, t.Year, poster = SocialApi.Poster(s, m.Poster),
            url = "/item/" + Uri.EscapeDataString(SocialApi.Here(t.Id, t.Kind, m.Title ?? "", t.Year)?.Id ?? t.Id),
        },
        // Whether it can still be joined.
        party = m.Party == null ? null : new { id = m.Party, open = s.Parties.Read(m.Party, me.Id, _ => true) },
    };
}
