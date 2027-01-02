using Lightcone.Host.Library;
using System.Text.Json;

namespace Lightcone.Web;

/// <summary>Something that happened to someone. What it is about is looked up when it is shown, so nothing stale is.</summary>
public sealed record Notice
{
    public required string Id { get; init; }

    /// <summary>follow, accepted, guess (a friend rated what you guessed they would), like, comment, reply, mention, award, tagged, helper, listed, listfollow, ready, declined, joined, upload, report (a problem while watching, for admins), fixed (the one they reported), poll (the result is in), pollnew, pollsoon, wish (someone asked for a title) or checkup (broken files in the library).</summary>
    public required string Kind { get; init; }

    /// <summary>"clip:…", "review:…" or a request's id. The same kind about the same thing is one line with more people.</summary>
    public string About { get; init; } = "";

    /// <summary>Who did it, the latest first.</summary>
    public List<string> People { get; init; } = [];
    public string? Title { get; init; }
    public string? Poster { get; init; }

    /// <summary>A title from a friend and the words with it, from before those became messages (<see cref="Messages"/>).</summary>
    public string? Note { get; init; }
    public SentTitle? Sent { get; init; }
    public DateTime At { get; init; } = DateTime.UtcNow;
    public bool Seen { get; init; }
}

/// <param name="Kind">"movie" or "show".</param>
public sealed record SentTitle(string Id, string Kind, int? Year);

/// <summary>Everyone's notifications (notices.json), newest first per person.</summary>
public sealed class Notices
{
    private const int Most = 100;
    private readonly string _file;
    private readonly object _gate = new();
    private readonly Dictionary<string, List<Notice>> _all;

    public Notices(string file)
    {
        _file = file;
        try
        {
            _all = File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, List<Notice>>>(File.ReadAllText(file), Json.Options) ?? [] : [];
        }
        catch (JsonException)
        {
            _all = [];
        }
    }

    public IReadOnlyList<Notice> Of(string accountId)
    {
        lock (_gate)
        {
            return _all.TryGetValue(accountId, out var l) ? l.ToList() : [];
        }
    }

    /// <summary>
    /// Adds a line, or the person to the line already there. With <paramref name="once"/>, someone who is on that
    /// line already changes nothing: taking a like back and giving it again isn't news. False when nothing changed.
    /// </summary>
    public bool Add(string to, string kind, string about, string? who = null, string? title = null, string? poster = null, bool once = false)
    {
        lock (_gate)
        {
            if (!_all.TryGetValue(to, out var list))
            {
                _all[to] = list = [];
            }
            var old = list.FirstOrDefault(n => n.Kind == kind && n.About == about);
            if (once && old != null && who != null && old.People.Contains(who))
            {
                return false;
            }
            if (old != null)
            {
                list.Remove(old);
            }
            var people = (who == null ? [] : new[] { who }).Concat(old?.People ?? []).Distinct().Take(50).ToList();
            list.Insert(0, new Notice { Id = Social.NewId(), Kind = kind, About = about, People = people, Title = title, Poster = poster });
            // A report stays until it is dealt with.
            while (list.Count(n => n.Kind != "report") > Most)
            {
                list.RemoveAt(list.FindLastIndex(n => n.Kind != "report"));
            }
            Save();
            return true;
        }
    }

    /// <summary>Titles friends sent were notifications before there were messages. Hands each one over, then lets go of them.</summary>
    public void MoveSent(Action<string, Notice> move)
    {
        lock (_gate)
        {
            var sent = _all.SelectMany(x => x.Value.Where(n => n.Kind == "sent").Select(n => (To: x.Key, Notice: n))).ToList();
            if (sent.Count == 0)
            {
                return;
            }
            foreach (var (to, n) in sent)
            {
                move(to, n);
            }
            foreach (var list in _all.Values)
            {
                list.RemoveAll(n => n.Kind == "sent");
            }
            Save();
        }
    }

    /// <summary>Marks what was there up to <paramref name="until"/> as seen, so one that comes in meanwhile stays new.</summary>
    public void See(string accountId, DateTime until)
    {
        lock (_gate)
        {
            if (_all.TryGetValue(accountId, out var l) && l.Any(n => !n.Seen && n.At <= until))
            {
                _all[accountId] = l.Select(n => n.At <= until ? n with { Seen = true } : n).ToList();
                Save();
            }
        }
    }

    /// <summary>Takes a line away from everyone: it has been dealt with.</summary>
    public void Drop(string kind, string about)
    {
        lock (_gate)
        {
            if (_all.Values.Sum(l => l.RemoveAll(n => n.Kind == kind && n.About == about)) > 0)
            {
                Save();
            }
        }
    }

    public void ForgetAccount(string accountId)
    {
        lock (_gate)
        {
            _all.Remove(accountId);
            foreach (var key in _all.Keys.ToList())
            {
                _all[key] = _all[key].Select(n => n.People.Contains(accountId) ? n with { People = n.People.Where(p => p != accountId).ToList() } : n)
                    .Where(n => n.People.Count > 0 || n.Kind is "ready" or "declined" or "upload" or "poll" or "pollsoon" or "fixed" or "checkup").ToList();
            }
            Save();
        }
    }

    /// <summary>Titles have other ids now (see <see cref="Renamed"/>).</summary>
    public void Rename(IReadOnlyDictionary<string, string> ids)
    {
        lock (_gate)
        {
            if (Renamed.In(_all, ids, Json.Options) is { } next)
            {
                _all.Clear();
                foreach (var (k, v) in next)
                {
                    _all[k] = v;
                }
                Save();
            }
        }
    }

    private void Save() => Json.Save(_file, _all);
}
