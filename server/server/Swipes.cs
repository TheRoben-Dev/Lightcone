namespace Lightcone.Web;

/// <summary>A few people swiping the same covers, until there is a title everyone in it likes.</summary>
public sealed class Swipe
{
    public required string Id { get; init; }
    public required string Host { get; set; }

    /// <summary>Everyone who was asked, the host too: they may open it.</summary>
    public HashSet<string> Invited { get; } = [];

    /// <summary>Whose yes it takes, in the order they were asked. Someone who left, or whom the others went on without, isn't in it.</summary>
    public List<string> Counted { get; } = [];

    /// <summary>Who has it open, or had.</summary>
    public HashSet<string> Here { get; } = [];

    /// <summary>Title ids, the same order for everyone. More are only ever added at the end.</summary>
    public List<string> Deck { get; } = [];
    public Dictionary<string, Dictionary<string, bool>> Votes { get; } = [];

    /// <summary>Matches they turned down to go on.</summary>
    public HashSet<string> Passed { get; } = [];
    public string? Match { get; set; }

    /// <summary>The watch party that came of it.</summary>
    public string? Party { get; set; }

    /// <summary>Counts every change, so an older answer never replaces a newer one.</summary>
    public int Rev { get; set; }
    public DateTime Touched { get; set; }

    public bool Likes(string who, string title) => Votes.TryGetValue(who, out var v) && v.GetValueOrDefault(title);
}

/// <summary>The rounds of swiping going on now. In memory, like the watch parties they lead to.</summary>
public sealed class Swipes(Func<DateTime>? now = null)
{
    private static readonly TimeSpan Forgotten = TimeSpan.FromHours(2);
    private readonly object _gate = new();
    private readonly Dictionary<string, Swipe> _all = [];
    private readonly Func<DateTime> _now = now ?? (() => DateTime.UtcNow);

    /// <summary>A round changed, or ended when <see cref="Read"/> doesn't find it any more. Called outside the lock with everyone who was asked.</summary>
    public event Action<string, List<string>>? Changed;

    public T? Read<T>(string id, string who, Func<Swipe, T> read)
    {
        lock (_gate)
        {
            return Of(id, who) is { } s ? read(s) : default;
        }
    }

    /// <summary>The rounds this person is asked to, the newest first.</summary>
    public List<T> Mine<T>(string who, Func<Swipe, T> read)
    {
        lock (_gate)
        {
            return _all.Values.Where(s => s.Invited.Contains(who) && _now() - s.Touched < Forgotten).OrderByDescending(s => s.Touched).Select(read).ToList();
        }
    }

    private Swipe? Of(string id, string who) => _all.TryGetValue(id, out var s) && s.Invited.Contains(who) && _now() - s.Touched < Forgotten ? s : null;

    public string Start(string host, IEnumerable<string> people, IEnumerable<string> deck)
    {
        lock (_gate)
        {
            foreach (var old in _all.Values.Where(x => _now() - x.Touched >= Forgotten).ToList())
            {
                _all.Remove(old.Id);
            }
            var s = new Swipe { Id = Social.NewId(), Host = host, Touched = _now() };
            s.Counted.AddRange(people.Prepend(host).Distinct());
            s.Invited.UnionWith(s.Counted);
            s.Here.Add(host);
            s.Deck.AddRange(deck.Distinct());
            _all[s.Id] = s;
            return s.Id;
        }
    }

    public bool Join(string id, string who) => Change(id, who, s =>
    {
        var news = s.Here.Add(who);
        if (!s.Counted.Contains(who))
        {
            s.Counted.Add(who);
            news = true;
        }
        return news;
    });

    /// <param name="yes">Null takes it back.</param>
    public bool Vote(string id, string who, string title, bool? yes) => Change(id, who, s =>
    {
        // With a match on the table or the film on, nothing is taken back.
        if (!s.Counted.Contains(who) || !s.Deck.Contains(title) || yes == null && (s.Match != null || s.Party != null))
        {
            return false;
        }
        if (!s.Votes.TryGetValue(who, out var mine))
        {
            s.Votes[who] = mine = [];
        }
        if (yes is { } v)
        {
            mine[title] = v;
        }
        else
        {
            mine.Remove(title);
        }
        return true;
    });

    /// <summary>Not this one after all: everyone goes on swiping.</summary>
    public bool GoOn(string id, string who, string title) => Change(id, who, s =>
    {
        if (s.Match != title || s.Party != null)
        {
            return false;
        }
        s.Passed.Add(title);
        s.Match = null;
        return true;
    });

    /// <summary>Goes on without someone: anyone can for a person who hasn't opened it, the host for everybody else.</summary>
    public bool Without(string id, string who, string other) => Change(id, who, s =>
        other != who && (s.Host == who || !s.Here.Contains(other)) && s.Counted.Remove(other));

    public bool More(string id, string who, IEnumerable<string> titles) => Change(id, who, s =>
    {
        var news = titles.Where(t => !s.Deck.Contains(t)).Distinct().ToList();
        s.Deck.AddRange(news);
        return news.Count > 0;
    });

    public bool Leave(string id, string who) => Change(id, who, s =>
    {
        if (!s.Counted.Remove(who))
        {
            return false;
        }
        s.Here.Remove(who);
        if (!s.Here.Overlaps(s.Counted))
        {
            _all.Remove(id);
        }
        else if (s.Host == who)
        {
            s.Host = s.Counted.First(s.Here.Contains);
        }
        return true;
    });

    /// <summary>
    /// The match becomes a watch party. When two press Watch at once the first one's is it. Null when there is no such match.
    /// <paramref name="start"/> gets who swiped along.
    /// </summary>
    public string? Watch(string id, string who, string title, Func<List<string>, string?> start)
    {
        string? party = null;
        Change(id, who, s =>
        {
            if (s.Party != null || s.Match != title)
            {
                party = s.Match == title ? s.Party : null;
                return false;
            }
            party = s.Party = start(s.Counted.Where(s.Here.Contains).ToList());
            return party != null;
        });
        return party;
    }

    public void ForgetAccount(string who)
    {
        foreach (var id in Mine(who, s => s.Id))
        {
            Leave(id, who);
            lock (_gate)
            {
                if (_all.TryGetValue(id, out var s))
                {
                    s.Invited.Remove(who);
                    s.Votes.Remove(who);
                }
            }
        }
    }

    /// <summary>False when there is no such round for this person.</summary>
    private bool Change(string id, string who, Func<Swipe, bool> change)
    {
        List<string> tell;
        lock (_gate)
        {
            if (Of(id, who) is not { } s)
            {
                return false;
            }
            s.Touched = _now();
            if (!change(s))
            {
                return true;
            }
            // It takes two: with everyone else gone there is nobody to agree with.
            if (s.Match == null && s.Party == null && s.Counted.Count > 1)
            {
                s.Match = s.Deck.FirstOrDefault(t => !s.Passed.Contains(t) && s.Counted.All(w => s.Likes(w, t)));
            }
            s.Rev++;
            tell = s.Invited.ToList();
        }
        Changed?.Invoke(id, tell);
        return true;
    }
}
