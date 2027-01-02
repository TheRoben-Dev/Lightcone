using System.Text.Json;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>A reaction one of the two put on a message.</summary>
public sealed record MessageMark(string Who, string Kind);

/// <summary>One message: words, a movie or show, or both. Or a GIF.</summary>
public sealed record Message
{
    public required string Id { get; init; }

    /// <summary>Who wrote it.</summary>
    public required string From { get; init; }
    public string? Text { get; init; }
    public Gif? Gif { get; init; }

    /// <summary>In the order they were put there.</summary>
    public List<MessageMark>? Marks { get; init; }
    public SentTitle? Sent { get; init; }

    /// <summary>What the sender thinks the other will give it (<see cref="Lightcone.Web.Guess"/>).</summary>
    public string? Guess { get; init; }
    public string? Title { get; init; }
    public string? Poster { get; init; }

    /// <summary>An invitation to this watch party, which watches the title.</summary>
    public string? Party { get; init; }

    /// <summary>A scene from the title (<see cref="Lightcone.Web.Scene"/>). This is what lets the other one see it.</summary>
    public string? Scene { get; init; }

    /// <summary>An invitation to swipe for a title together (<see cref="Swipes"/>). It has no title yet.</summary>
    public string? Swipe { get; init; }
    public DateTime At { get; init; } = DateTime.UtcNow;

    /// <summary>The sender's own name for it: sent again because the answer got lost on the way, it is still one message.</summary>
    public string? Key { get; init; }
}

/// <summary>What two people wrote each other, oldest first, and up to when each of them has read it.</summary>
public sealed record Chat
{
    public required List<string> People { get; init; }
    public List<Message> Messages { get; init; } = [];
    public Dictionary<string, DateTime> Read { get; init; } = [];

    public string Other(string accountId) => People[0] == accountId ? People[1] : People[0];
    public IEnumerable<Message> Unread(string accountId) => Messages.Where(m => m.From != accountId && m.At > Read.GetValueOrDefault(accountId));
}

/// <summary>Messages between two people. Each pair has a file of its own in the messages folder, so writing one line never rewrites everyone's.</summary>
public sealed class Messages
{
    public const int MaxText = 2000;
    private const int Most = 2000;

    private readonly string _dir;
    private readonly object _gate = new();
    private readonly Dictionary<string, Chat> _all = [];

    public Messages(string dir)
    {
        _dir = dir;
        Directory.CreateDirectory(dir);
        foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<Chat>(File.ReadAllText(file), Json.Options) is { People.Count: 2 } c)
                {
                    _all[Key(c.People[0], c.People[1])] = c;
                }
            }
            catch (JsonException e)
            {
                // Kept aside, so a new message doesn't write over it.
                File.Move(file, file + ".broken", overwrite: true);
                AppLog.Warn($"messages: {Path.GetFileName(file)} can't be read ({e.Message}); it is kept as {Path.GetFileName(file)}.broken");
            }
        }
    }

    private static string Key(string a, string b) => string.CompareOrdinal(a, b) < 0 ? $"{a}_{b}" : $"{b}_{a}";

    /// <summary>Someone's chats, the latest first.</summary>
    public IReadOnlyList<Chat> Of(string accountId)
    {
        lock (_gate)
        {
            return _all.Values.Where(c => c.People.Contains(accountId) && c.Messages.Count > 0).OrderByDescending(c => c.Messages[^1].At).ToList();
        }
    }

    public Chat Between(string a, string b)
    {
        lock (_gate)
        {
            return _all.TryGetValue(Key(a, b), out var c) ? c : new Chat { People = [a, b] };
        }
    }

    /// <summary>
    /// Adds a message. The same title again, while the first is still unread, is one message with the new words:
    /// False in <c>News</c> then, as there is nothing more to tell.
    /// </summary>
    public (Message Message, bool News) Add(string from, string to, string? text, SentTitle? sent = null, string? title = null, string? poster = null, string? key = null, string? party = null, Gif? gif = null, string? swipe = null, string? scene = null, string? guess = null)
    {
        lock (_gate)
        {
            var c = Between(from, to);
            if (key != null && c.Messages.LastOrDefault(x => x.From == from && x.Key == key) is { } had)
            {
                return (had, false);
            }
            var again = sent == null ? null : c.Unread(to).FirstOrDefault(m => m.Sent?.Id == sent.Id && m.Party == party);
            // Never at the same moment as the one before: reading up to one must not take in the next.
            var at = DateTime.UtcNow;
            if (c.Messages.Count > 0 && at <= c.Messages[^1].At)
            {
                at = c.Messages[^1].At.AddTicks(1);
            }
            var m = new Message { Id = Social.NewId(), From = from, Text = text, Gif = gif, Sent = sent, Title = title, Poster = poster, Party = party, Swipe = swipe, Scene = scene, Guess = guess ?? again?.Guess, At = at, Key = key };
            Save(c with { Messages = [.. c.Messages.Where(x => x != again).TakeLast(Most - 1), m] });
            return (m, again == null);
        }
    }

    /// <summary>A title sent before there were messages, with the day it was sent. Doing it twice changes nothing.</summary>
    public void Import(string to, string from, Notice n)
    {
        lock (_gate)
        {
            var c = Between(from, to);
            if (c.Messages.Any(m => m.Id == n.Id))
            {
                return;
            }
            var m = new Message { Id = n.Id, From = from, Text = n.Note, Sent = n.Sent, Title = n.Title, Poster = n.Poster, At = n.At };
            var read = new Dictionary<string, DateTime>(c.Read);
            if (n.Seen && n.At > read.GetValueOrDefault(to))
            {
                read[to] = n.At;
            }
            Save(c with { Messages = c.Messages.Append(m).OrderBy(x => x.At).ToList(), Read = read });
        }
    }

    /// <summary>Marks what was there up to <paramref name="until"/> as read, so one that comes in meanwhile stays new. False when nothing was unread.</summary>
    public bool See(string accountId, string with, DateTime until)
    {
        lock (_gate)
        {
            var c = Between(accountId, with);
            if (!c.Unread(accountId).Any(m => m.At <= until))
            {
                return false;
            }
            Save(c with { Read = new(c.Read) { [accountId] = until } });
            return true;
        }
    }

    /// <summary>Puts a reaction on a message of either, or takes it off. Null when the message is gone; <c>Changed</c> is false when it already was that way.</summary>
    public (Message Message, bool Changed)? Mark(string accountId, string with, string id, string kind, bool on)
    {
        lock (_gate)
        {
            var c = Between(accountId, with);
            var i = c.Messages.FindIndex(m => m.Id == id);
            if (i < 0)
            {
                return null;
            }
            var mark = new MessageMark(accountId, kind);
            var marks = c.Messages[i].Marks ?? [];
            if (marks.Contains(mark) == on)
            {
                return (c.Messages[i], false);
            }
            marks = on ? [.. marks, mark] : marks.Where(m => m != mark).ToList();
            var now = c.Messages[i] with { Marks = marks.Count == 0 ? null : marks };
            Save(c with { Messages = [.. c.Messages.Take(i), now, .. c.Messages.Skip(i + 1)] });
            return (now, true);
        }
    }

    /// <summary>Takes back one of your own messages, for both. False when it isn't yours or is gone.</summary>
    public bool Remove(string accountId, string with, string id)
    {
        lock (_gate)
        {
            var c = Between(accountId, with);
            if (!c.Messages.Any(m => m.Id == id && m.From == accountId))
            {
                return false;
            }
            Save(c with { Messages = c.Messages.Where(m => m.Id != id).ToList() });
            return true;
        }
    }

    /// <summary>Whether a message still carries this guess.</summary>
    public bool HasGuess(string a, string b, string guess) => Between(a, b).Messages.Any(m => m.Guess == guess);

    /// <summary>Whether a scene was sent to anyone, and not taken back.</summary>
    public bool HasScene(string scene)
    {
        lock (_gate)
        {
            return _all.Values.Any(c => c.Messages.Any(m => m.Scene == scene));
        }
    }

    /// <summary>A scene is gone, and so are the messages it was sent with. Answers with the chats they were in.</summary>
    public IReadOnlyList<Chat> DropScene(string scene)
    {
        lock (_gate)
        {
            var had = _all.Values.Where(c => c.Messages.Any(m => m.Scene == scene)).ToList();
            foreach (var c in had)
            {
                Save(c with { Messages = c.Messages.Where(m => m.Scene != scene).ToList() });
            }
            return had;
        }
    }

    public void ForgetAccount(string accountId)
    {
        lock (_gate)
        {
            foreach (var key in _all.Where(x => x.Value.People.Contains(accountId)).Select(x => x.Key).ToList())
            {
                _all.Remove(key);
                File.Delete(Path.Combine(_dir, key + ".json"));
            }
        }
    }

    private void Save(Chat c)
    {
        var key = Key(c.People[0], c.People[1]);
        var file = Path.Combine(_dir, key + ".json");
        Json.Save(file, c);
        Json.Private(file);
        _all[key] = c;
    }
}
