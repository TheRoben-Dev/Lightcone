using Lightcone.Host.Library;
using System.Text.Json;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>A reaction somebody in the chat put on a message.</summary>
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

    /// <summary>In a group, something that happened instead of something said: "made", "added", "left", "removed" or "named" (to <see cref="Text"/>).</summary>
    public string? Event { get; init; }

    /// <summary>Who was added or removed.</summary>
    public List<string>? About { get; init; }

    /// <summary>The sender's own name for it: sent again because the answer got lost on the way, it is still one message.</summary>
    public string? Key { get; init; }
}

/// <summary>What two people, or a group, wrote each other, oldest first, and up to when each of them has read it.</summary>
public sealed record Chat
{
    public required List<string> People { get; init; }
    public List<Message> Messages { get; init; } = [];
    public Dictionary<string, DateTime> Read { get; init; } = [];

    /// <summary>Only a group has one. Its people stand in the order they came.</summary>
    public string? Id { get; init; }

    /// <summary>What they called it. Without one it goes by who is in it.</summary>
    public string? Name { get; init; }

    /// <summary>Who made it, or who has been in it longest since that person left: they can remove people.</summary>
    public string? Owner { get; init; }

    /// <summary>When each came in. What was written before that isn't for them.</summary>
    public Dictionary<string, DateTime> Joined { get; init; } = [];

    /// <summary>Those who want no notifications from it.</summary>
    public List<string> Muted { get; init; } = [];

    /// <summary>What the chat goes by for this person: the other one's id, or the group's.</summary>
    public string Other(string accountId) => Id ?? (People[0] == accountId ? People[1] : People[0]);
    public IEnumerable<string> Others(string accountId) => People.Where(p => p != accountId);
    public bool Sees(string accountId, Message m) => m.At >= Joined.GetValueOrDefault(accountId);
    public IEnumerable<Message> Unread(string accountId) => Messages.Where(m => m.From != accountId && m.Event == null && m.At > Read.GetValueOrDefault(accountId) && Sees(accountId, m));
}

/// <summary>Messages between two people, and in groups. Each pair or group has a file of its own in the messages folder, so writing one line never rewrites everyone's.</summary>
public sealed class Messages
{
    /// <summary>A group is no bigger than a watch party, so everyone in it can be asked to one.</summary>
    public const int MaxText = 2000, MaxPeople = Parties.Most, MaxName = 40;
    private const string Prefix = "g-";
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
                if (JsonSerializer.Deserialize<Chat>(File.ReadAllText(file), Json.Options) is { } c && (c.Id != null || c.People.Count == 2))
                {
                    _all[KeyOf(c)] = c;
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

    private static string KeyOf(Chat c) => c.Id ?? Key(c.People[0], c.People[1]);

    /// <summary>Whether this is the id of a group, and not of a person.</summary>
    public static bool IsGroup(string id) => id.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>A group, for someone in it. Null for everybody else.</summary>
    public Chat? Group(string accountId, string id)
    {
        lock (_gate)
        {
            return IsGroup(id) && _all.TryGetValue(id, out var c) && c.People.Contains(accountId) ? c : null;
        }
    }

    public Chat Make(string accountId, IEnumerable<string> people, string? name)
    {
        lock (_gate)
        {
            List<string> all = [accountId, .. people.Where(p => p != accountId).Distinct().Take(MaxPeople - 1)];
            var now = DateTime.UtcNow;
            var c = new Chat
            {
                Id = Prefix + Social.NewId(), Name = name, Owner = accountId, People = all, Joined = all.ToDictionary(p => p, _ => now),
                Messages = [new Message { Id = Social.NewId(), From = accountId, Event = "made", At = now }],
            };
            Save(c);
            return c;
        }
    }

    /// <summary>Changes a group somebody is in, and writes down what happened. Null when they aren't in it, or nothing changes.</summary>
    private Chat? Change(string accountId, string id, Func<Chat, DateTime, (Chat Chat, string Event, string? Text, List<string>? About)?> change)
    {
        lock (_gate)
        {
            if (Group(accountId, id) is not { } c)
            {
                return null;
            }
            var at = After(c);
            if (change(c, at) is not { } x)
            {
                return null;
            }
            var now = x.Chat with { Messages = [.. c.Messages.TakeLast(Most - 1), new Message { Id = Social.NewId(), From = accountId, Event = x.Event, Text = x.Text, About = x.About, At = at }] };
            Save(now);
            return now;
        }
    }

    public Chat? Rename(string accountId, string id, string? name) => Change(accountId, id, (c, _) => c.Name == name ? null : (c with { Name = name }, "named", name, null));

    /// <summary>They see what is written from here on. Null also when it would get too full.</summary>
    public Chat? Bring(string accountId, string id, IEnumerable<string> people) => Change(accountId, id, (c, at) =>
    {
        var news = people.Distinct().Except(c.People).ToList();
        return news.Count == 0 || c.People.Count + news.Count > MaxPeople ? null
            : (c with { People = [.. c.People, .. news], Joined = With(c.Joined, news, at) }, "added", null, news);
    });

    /// <summary>Leaving, or for its owner removing someone else. The one who has been there longest takes over from an owner.</summary>
    public Chat? Out(string accountId, string id, string who) => Change(accountId, id, (c, _) =>
        !c.People.Contains(who) || who != accountId && c.Owner != accountId ? null : (Without(c, who), who == accountId ? "left" : "removed", null, who == accountId ? null : [who]));

    private static Dictionary<string, DateTime> With(Dictionary<string, DateTime> had, List<string> people, DateTime at)
    {
        var now = new Dictionary<string, DateTime>(had);
        people.ForEach(p => now[p] = at);
        return now;
    }

    private static Chat Without(Chat c, string who)
    {
        var left = c.People.Where(p => p != who).ToList();
        return c with
        {
            People = left, Owner = c.Owner == who ? left.FirstOrDefault() : c.Owner, Muted = c.Muted.Where(p => p != who).ToList(),
            Read = c.Read.Where(r => r.Key != who).ToDictionary(), Joined = c.Joined.Where(r => r.Key != who).ToDictionary(),
        };
    }

    public bool Mute(string accountId, string id, bool on)
    {
        lock (_gate)
        {
            if (Group(accountId, id) is not { } c)
            {
                return false;
            }
            Save(c with { Muted = on ? c.Muted.Append(accountId).Distinct().ToList() : c.Muted.Where(p => p != accountId).ToList() });
            return true;
        }
    }

    /// <summary>Never at the same moment as the one before: reading up to one must not take in the next.</summary>
    private static DateTime After(Chat c)
    {
        var at = DateTime.UtcNow;
        return c.Messages.Count > 0 && at <= c.Messages[^1].At ? c.Messages[^1].At.AddTicks(1) : at;
    }

    /// <summary>Someone's chats, the latest first.</summary>
    public IReadOnlyList<Chat> Of(string accountId)
    {
        lock (_gate)
        {
            return _all.Values.Where(c => c.People.Contains(accountId) && c.Messages.Count > 0).OrderByDescending(c => c.Messages[^1].At).ToList();
        }
    }

    /// <summary>What someone wrote with another, or in a group they're in (asked for by its id).</summary>
    public Chat Between(string a, string b)
    {
        lock (_gate)
        {
            if (IsGroup(b))
            {
                return Group(a, b) ?? new Chat { Id = b, People = [] };
            }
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
            if (!c.People.Contains(from))
            {
                throw new InvalidOperationException("not in that group any more");
            }
            if (key != null && c.Messages.LastOrDefault(x => x.From == from && x.Key == key) is { } had)
            {
                return (had, false);
            }
            var again = sent == null ? null : c.Messages.FirstOrDefault(m => m.From == from && m.Sent?.Id == sent.Id && m.Party == party && c.Others(from).All(p => c.Unread(p).Contains(m)));
            var at = After(c);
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

    /// <summary>Puts a reaction on a message of anyone in the chat, or takes it off. Null when the message is gone; <c>Changed</c> is false when it already was that way.</summary>
    public (Message Message, bool Changed)? Mark(string accountId, string with, string id, string kind, bool on)
    {
        lock (_gate)
        {
            var c = Between(accountId, with);
            var i = c.Messages.FindIndex(m => m.Id == id && m.Event == null && c.Sees(accountId, m));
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

    /// <summary>Takes back one of your own messages, for everyone. False when it isn't yours or is gone.</summary>
    public bool Remove(string accountId, string with, string id)
    {
        lock (_gate)
        {
            var c = Between(accountId, with);
            if (!c.Messages.Any(m => m.Id == id && m.From == accountId && m.Event == null))
            {
                return false;
            }
            Save(c with { Messages = c.Messages.Where(m => m.Id != id).ToList() });
            return true;
        }
    }

    /// <summary>Whether someone was sent this scene by who made it, in a chat they're still in.</summary>
    public bool WasSent(string accountId, string scene, string from)
    {
        lock (_gate)
        {
            return _all.Values.Any(c => c.People.Contains(accountId) && c.Messages.Any(m => m.Scene == scene && m.From == from && c.Sees(accountId, m)));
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
            foreach (var (key, c) in _all.Where(x => x.Value.People.Contains(accountId) || x.Value.Id != null).ToList())
            {
                if (c.Id == null)
                {
                    Drop(key);
                    continue;
                }
                // A group goes on without them, and without what they wrote.
                Save(Without(c, accountId) with
                {
                    Messages = c.Messages.Where(m => m.From != accountId && m.About?.All(p => p == accountId) != true)
                        .Select(m => m with { About = m.About?.Where(p => p != accountId).ToList(), Marks = m.Marks?.Where(x => x.Who != accountId).ToList() }).ToList(),
                });
            }
        }
    }

    private void Drop(string key)
    {
        _all.Remove(key);
        File.Delete(Path.Combine(_dir, key + ".json"));
    }

    /// <summary>Titles have other ids now (see <see cref="Renamed"/>).</summary>
    public void Rename(IReadOnlyDictionary<string, string> ids)
    {
        lock (_gate)
        {
            foreach (var (key, chat) in _all.ToList())
            {
                if (Renamed.In(chat, ids, Json.Options) is { } next)
                {
                    _all[key] = next;
                    Save(next);
                }
            }
        }
    }

    private void Save(Chat c)
    {
        var key = KeyOf(c);
        if (c.People.Count == 0)
        {
            // The last one left the group.
            Drop(key);
            return;
        }
        var file = Path.Combine(_dir, key + ".json");
        Json.Save(file, c);
        Json.Private(file);
        _all[key] = c;
    }
}
