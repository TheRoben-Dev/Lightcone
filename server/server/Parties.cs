namespace Lightcone.Web;

/// <summary>The movie or episode a party watches. Everyone has the server's library, so its id is the same for all.</summary>
/// <param name="Name">The movie's, or the show's for an episode.</param>
public sealed record PartyTitle(string Id, string Name, double Duration);

/// <summary>Something said in a party, or that someone came or went (<paramref name="Event"/>: "joined", "left" or "next").</summary>
public sealed record PartyLine(int Seq, string Who, string? Text, string? Event, DateTime At, Gif? Gif = null);

/// <summary>A reaction somebody put on a line of the chat.</summary>
public sealed record PartyMark(int Seq, string Kind, string Who);

/// <summary>Something thrown at the film.</summary>
/// <param name="To">Everyone in the party.</param>
/// <param name="House">Enough of them did the same: the whole house joins in.</param>
public sealed record PartyThrow(List<string> To, bool House);

/// <summary>The last thing someone did to the film, for the note over everyone's picture.</summary>
/// <param name="What">"play", "pause", "seek" or "next".</param>
public sealed record PartyAct(int No, string Who, string What, double Position);

public sealed class PartyMember
{
    public required string Id { get; init; }

    /// <summary>The device they watch on: the last one they joined with.</summary>
    public required string Device { get; set; }
    public DateTime Joined { get; init; }
    public DateTime Seen { get; set; }

    /// <summary>Their picture can go on from where it stands, as of jump <see cref="Jump"/>.</summary>
    public bool Ready { get; set; }
    public int Jump { get; set; } = -1;

    /// <summary>They are catching up, so nobody waits for them.</summary>
    public bool Behind { get; set; }
    public string? Notes { get; set; }

    /// <summary>When they threw something lately.</summary>
    public Queue<DateTime> Threw { get; } = new();
}

/// <summary>How one player is doing.</summary>
/// <param name="Jump">The jump its picture belongs to (<see cref="Party.Jump"/>).</param>
/// <param name="Notes">How following the party went on that device, for the log.</param>
/// <param name="Apart">It loads for a reason of its own, such as another sound track: the others go on.</param>
public sealed record PartyReport(bool Ready, int Jump, double Position, bool Ended = false, bool Apart = false, string? Notes = null);

/// <summary>
/// People watching one title at the same time, each with a stream of their own. The party holds the clock:
/// the players compare themselves with it. Every change goes through <see cref="Parties"/>, under its lock.
/// </summary>
public sealed class Party
{
    public required string Id { get; init; }
    public required string Host { get; set; }
    public required PartyTitle Title { get; set; }
    public HashSet<string> Invited { get; } = [];
    public List<PartyMember> Members { get; } = [];
    public List<PartyLine> Lines { get; } = [];
    public List<PartyMark> Marks { get; } = [];

    /// <summary>What was thrown in the last seconds, and when the whole house last joined in.</summary>
    public List<(DateTime At, string Who, string Kind)> Air { get; } = [];
    public DateTime House { get; set; }

    /// <summary>When someone last blew up the screen.</summary>
    public DateTime Boom { get; set; }
    public DateTime Made { get; init; }
    public DateTime Empty { get; set; }

    /// <summary>Only the host plays, pauses and skips.</summary>
    public bool HostOnly { get; set; }

    /// <summary>Counts every change, so an older answer never replaces a newer one.</summary>
    public int Rev { get; set; }

    /// <summary>Counts the places the film was sent to: a seek or another title.</summary>
    public int Jump { get; set; }
    public PartyAct? Last { get; set; }

    /// <summary>The film is meant to run. It does when <see cref="Running"/>, else it waits for someone.</summary>
    public bool Playing { get; set; }
    public bool Running { get; set; }
    public bool Started { get; set; }
    public bool Ended { get; set; }

    /// <summary>Nobody goes on to the next episode by itself: someone called it off.</summary>
    public bool Stay { get; set; }

    /// <summary>Where the film was at <see cref="At"/>, which lies a moment ahead when it is about to start.</summary>
    public double Position { get; set; }
    public DateTime At { get; set; }
    public DateTime? HeldSince { get; set; }

    public double Now(DateTime now) => Running ? Math.Min(Title.Duration > 0 ? Title.Duration : double.MaxValue, Position + Math.Max(0, (now - At).TotalSeconds)) : Position;
    public PartyMember? Member(string accountId) => Members.FirstOrDefault(m => m.Id == accountId);
    public bool IsHere(PartyMember m, DateTime now) => now - m.Seen < Parties.AwayAfter;
    public bool IsReady(PartyMember m) => m.Ready && m.Jump == Jump;

    /// <summary>Who the film waits for.</summary>
    public List<PartyMember> Waiting(DateTime now) => Members.Where(m => IsHere(m, now) && !m.Behind && !IsReady(m)).ToList();
}

/// <summary>The parties going on now. They live in memory: a party doesn't outlast the server.</summary>
public sealed class Parties : IDisposable
{
    public const int Most = 12, MaxText = 500;
    private const int MostLines = 300;

    /// <summary>How long the screen stays whole after it was blown up.</summary>
    public static readonly TimeSpan Smoke = TimeSpan.FromSeconds(20);

    /// <summary>What the audience can throw or do (lib/houseFx.ts draws them).</summary>
    public static readonly string[] Kinds = ["popcorn", "tomato", "laugh", "gasp", "tears", "bravo", "hush", "boom"];
    private static readonly TimeSpan Together = TimeSpan.FromSeconds(6), Rest = TimeSpan.FromSeconds(12);
    public static readonly TimeSpan AwayAfter = TimeSpan.FromSeconds(12), GoneAfter = TimeSpan.FromSeconds(90), Patience = TimeSpan.FromSeconds(15);

    /// <summary>A party nobody has opened yet, and one everybody left.</summary>
    private static readonly TimeSpan Unopened = TimeSpan.FromMinutes(30), Abandoned = TimeSpan.FromMinutes(5);

    /// <summary>The countdown before the first start, and the moment every later one is told ahead.</summary>
    private static readonly TimeSpan Countdown = TimeSpan.FromSeconds(3.4), Lead = TimeSpan.FromSeconds(0.35);

    private readonly object _gate = new();
    private readonly Dictionary<string, Party> _all = [];
    private readonly Func<DateTime> _now;
    private readonly Timer? _timer;

    public Parties(Func<DateTime>? now = null, bool tick = true)
    {
        _now = now ?? (() => DateTime.UtcNow);
        _timer = tick ? new Timer(_ => Tick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)) : null;
    }

    public void Dispose() => _timer?.Dispose();

    /// <summary>A party changed (called outside the lock), or ended when it isn't in <see cref="Get"/> any more.</summary>
    public event Action<Party>? Changed;

    public DateTime Now => _now();

    /// <summary>Reads a party without it changing meanwhile. Default when there is no such party, or this person isn't asked.</summary>
    public T? Read<T>(string id, string accountId, Func<Party, T> read)
    {
        lock (_gate)
        {
            return Of(id, accountId) is { } p ? read(p) : default;
        }
    }

    /// <summary>The same for the server itself, which isn't a guest.</summary>
    public T? Peek<T>(string id, Func<Party, T> read)
    {
        lock (_gate)
        {
            return _all.TryGetValue(id, out var p) ? read(p) : default;
        }
    }

    /// <summary>The parties this person is in or asked to, the newest first.</summary>
    public List<T> Mine<T>(string accountId, Func<Party, T> read)
    {
        lock (_gate)
        {
            return _all.Values.Where(p => p.Invited.Contains(accountId)).OrderByDescending(p => p.Made).Select(read).ToList();
        }
    }

    private Party? Of(string id, string accountId) => _all.TryGetValue(id, out var p) && p.Invited.Contains(accountId) ? p : null;

    public string Start(string host, PartyTitle title, double position = 0)
    {
        lock (_gate)
        {
            var p = new Party { Id = Social.NewId(), Host = host, Title = title, Made = _now(), Empty = _now(), Position = Math.Max(0, position), At = _now() };
            p.Invited.Add(host);
            _all[p.Id] = p;
            return p.Id;
        }
    }

    /// <summary>Asks more people. Returns the ones who weren't asked before, or null when that's more than fit.</summary>
    public List<string>? Invite(string id, string by, IEnumerable<string> people)
    {
        List<string>? added = null;
        Change(id, by, p =>
        {
            var news = people.Distinct().Where(x => !p.Invited.Contains(x)).ToList();
            if (p.Invited.Count + news.Count > Most)
            {
                return false;
            }
            p.Invited.UnionWith(news);
            added = news;
            return news.Count > 0;
        });
        return added;
    }

    /// <summary>Joins, comes back, or moves here from another device. Someone is in one party at a time.</summary>
    public bool Join(string id, string accountId, string device)
    {
        List<string> others;
        lock (_gate)
        {
            if (Of(id, accountId) == null)
            {
                return false;
            }
            others = _all.Values.Where(p => p.Id != id && p.Member(accountId) != null).Select(p => p.Id).ToList();
        }
        foreach (var other in others)
        {
            Leave(other, accountId);
        }
        return Change(id, accountId, p =>
        {
            if (p.Member(accountId) is { } m)
            {
                // Another device, or the same page loaded again: it starts from nothing.
                m.Device = device;
                m.Ready = false;
                m.Behind = p.Started;
                m.Seen = _now();
                return true;
            }
            p.Members.Add(new PartyMember { Id = accountId, Device = device, Joined = _now(), Seen = _now(), Behind = p.Started });
            // The host left for good before: whoever is here now has the party.
            if (p.Member(p.Host) == null && p.Lines.Any(l => l.Who == p.Host && l.Event == "left"))
            {
                p.Host = accountId;
            }
            Add(p, accountId, null, "joined");
            return true;
        });
    }

    /// <summary>A player says how it is doing. False when this device isn't the one in the party.</summary>
    public bool Report(string id, string accountId, string device, PartyReport r)
    {
        var ok = false;
        Change(id, accountId, p =>
        {
            if (p.Member(accountId) is not { } m || m.Device != device)
            {
                return false;
            }
            ok = true;
            var now = _now();
            var before = (p.IsHere(m, now), m.Ready, m.Jump, m.Behind);
            m.Seen = now;
            m.Ready = r.Ready;
            m.Jump = r.Jump;
            m.Notes = r.Notes ?? m.Notes;
            if (r.Apart && p.Started)
            {
                m.Behind = true;
            }
            else if (m.Behind && p.IsReady(m) && (!p.Running || Math.Abs(r.Position - p.Now(now)) < 2))
            {
                m.Behind = false;
            }
            // A file can be a little shorter than it says.
            if (r.Ended && r.Jump == p.Jump && p.Running && p.Title.Duration - p.Now(now) < 30)
            {
                End(p);
                return true;
            }
            return before != (true, m.Ready, m.Jump, m.Behind);
        });
        return ok;
    }

    public enum Done { Ok, NotHere, HostOnly }

    /// <summary>Play, pause or seek, for everyone.</summary>
    public Done Do(string id, string accountId, string what, double position = 0)
    {
        var done = Done.NotHere;
        Change(id, accountId, p =>
        {
            if (p.Member(accountId) == null)
            {
                return false;
            }
            if (p.HostOnly && p.Host != accountId)
            {
                done = Done.HostOnly;
                return false;
            }
            done = Done.Ok;
            var now = _now();
            switch (what)
            {
                case "play" when p.Ended:
                    JumpTo(p, 0);
                    p.Playing = true;
                    break;
                case "play" when !p.Playing:
                    p.Playing = true;
                    break;
                case "pause" when p.Playing:
                    p.Position = p.Now(now);
                    p.Playing = p.Running = false;
                    break;
                case "seek":
                    JumpTo(p, position);
                    break;
                default:
                    return false;
            }
            p.Last = new((p.Last?.No ?? 0) + 1, accountId, what, p.Position);
            return true;
        });
        return done;
    }

    /// <summary>
    /// Another title for everyone. <paramref name="from"/> is the jump it was asked at: when several players
    /// reach the end together, the first one decides. <paramref name="byItself"/>: the next episode at the end of one.
    /// </summary>
    public Done Next(string id, string accountId, int from, PartyTitle title, bool byItself)
    {
        var done = Done.NotHere;
        Change(id, accountId, p =>
        {
            if (p.Member(accountId) == null)
            {
                return false;
            }
            // (Of a file without a known length, the player has to be trusted.)
            var nearEnd = p.Ended || p.Title.Duration <= 0 || p.Now(_now()) > p.Title.Duration * 0.8;
            if (p.HostOnly && p.Host != accountId && !(byItself && nearEnd))
            {
                done = Done.HostOnly;
                return false;
            }
            done = Done.Ok;
            if (p.Jump != from || byItself && (p.Stay || !nearEnd))
            {
                return false;
            }
            p.Title = title;
            p.Stay = false;
            JumpTo(p, 0);
            p.Playing = true;
            foreach (var m in p.Members)
            {
                m.Behind = false;
            }
            p.Last = new((p.Last?.No ?? 0) + 1, accountId, "next", 0);
            Add(p, accountId, null, "next");
            return true;
        });
        return done;
    }

    /// <summary>The next episode doesn't start by itself after this one.</summary>
    public void Stay(string id, string accountId) => Change(id, accountId, p => p.Member(accountId) != null && (p.HostOnly && p.Host != accountId || p.Stay ? false : p.Stay = true));

    public bool SetHostOnly(string id, string accountId, bool on) => Change(id, accountId, p =>
    {
        if (p.Host != accountId || p.HostOnly == on)
        {
            return false;
        }
        p.HostOnly = on;
        return true;
    });

    /// <summary>Throws something at the film. Null when they aren't here, or do nothing else. It changes nothing in the party, so nobody's player has to look.</summary>
    public PartyThrow? Throw(string id, string accountId, string kind)
    {
        lock (_gate)
        {
            if (!Kinds.Contains(kind) || Of(id, accountId) is not { } p || p.Member(accountId) is not { } m)
            {
                return null;
            }
            var now = _now();
            while (m.Threw.TryPeek(out var old) && now - old > TimeSpan.FromSeconds(3))
            {
                m.Threw.Dequeue();
            }
            if (m.Threw.Count >= 10)
            {
                return null;
            }
            if (kind == "boom")
            {
                // It hides the film for a moment, so the smoke has to clear first. It's as big as it gets on its own.
                if (now - p.Boom < Smoke)
                {
                    return null;
                }
                p.Boom = now;
                m.Threw.Enqueue(now);
                return new(p.Members.Select(x => x.Id).ToList(), false);
            }
            m.Threw.Enqueue(now);
            p.Air.RemoveAll(a => now - a.At > Together);
            p.Air.Add((now, accountId, kind));
            // Five from two or more people, or eight from one who won't stop.
            var same = p.Air.Where(a => a.Kind == kind).ToList();
            var house = now - p.House > Rest && same.Count >= (same.Any(a => a.Who != accountId) ? 5 : 8);
            if (house)
            {
                p.House = now;
                p.Air.Clear();
            }
            return new(p.Members.Select(x => x.Id).ToList(), house);
        }
    }

    /// <summary>Puts a reaction on a line of the chat, or takes it off.</summary>
    public bool Mark(string id, string accountId, int seq, string kind, bool on) => Change(id, accountId, p =>
    {
        var mark = new PartyMark(seq, kind, accountId);
        if (!Kinds.Contains(kind) || p.Member(accountId) == null || !p.Lines.Any(l => l.Seq == seq && l.Event == null) || p.Marks.Contains(mark) == on)
        {
            return false;
        }
        if (on)
        {
            p.Marks.Add(mark);
        }
        else
        {
            p.Marks.Remove(mark);
        }
        return true;
    });

    public bool Say(string id, string accountId, string? text, Gif? gif = null) => Change(id, accountId, p =>
    {
        if (p.Member(accountId) == null)
        {
            return false;
        }
        Add(p, accountId, text, null, gif);
        return true;
    });

    public void Leave(string id, string accountId, string? device = null) => Change(id, accountId, p =>
    {
        if (p.Member(accountId) is not { } m || device != null && m.Device != device)
        {
            return false;
        }
        Remove(p, m);
        return true;
    });

    /// <summary>The host ends it for everyone.</summary>
    public bool Finish(string id, string accountId)
    {
        Party? p;
        lock (_gate)
        {
            p = Of(id, accountId);
            if (p == null || p.Host != accountId)
            {
                return false;
            }
            _all.Remove(id);
        }
        Changed?.Invoke(p);
        return true;
    }

    public void ForgetAccount(string accountId)
    {
        foreach (var id in Mine(accountId, p => p.Id))
        {
            Leave(id, accountId);
            lock (_gate)
            {
                if (_all.TryGetValue(id, out var p))
                {
                    p.Invited.Remove(accountId);
                }
            }
        }
    }

    /// <summary>Once a second: who went quiet, who was waited for long enough, and films that are over.</summary>
    public void Tick()
    {
        List<Party> changed = [], over = [];
        lock (_gate)
        {
            var now = _now();
            foreach (var p in _all.Values.ToList())
            {
                var rev = p.Rev;
                foreach (var m in p.Members.Where(m => now - m.Seen > GoneAfter).ToList())
                {
                    Remove(p, m);
                    p.Rev++;
                }
                foreach (var m in p.Members.Where(m => m.Ready && !p.IsHere(m, now)))
                {
                    // Back from a locked phone, they catch up; the others don't wait again.
                    m.Ready = false;
                    m.Behind = p.Started;
                    p.Rev++;
                }
                if (p.Running && p.Title.Duration > 0 && p.Now(now) >= p.Title.Duration - 0.3)
                {
                    End(p);
                    p.Rev++;
                }
                if (Settle(p))
                {
                    p.Rev++;
                }
                if (p.Members.Count == 0 && now - p.Empty > (p.Lines.Count == 0 ? Unopened : Abandoned))
                {
                    _all.Remove(p.Id);
                    over.Add(p);
                }
                else if (p.Rev != rev)
                {
                    changed.Add(p);
                }
            }
        }
        foreach (var p in changed.Concat(over))
        {
            Changed?.Invoke(p);
        }
    }

    // ------------------------------------------------------------------ under the lock

    private bool Change(string id, string accountId, Func<Party, bool> change)
    {
        Party? p;
        lock (_gate)
        {
            p = Of(id, accountId);
            if (p == null || !change(p))
            {
                return false;
            }
            Settle(p);
            p.Rev++;
        }
        Changed?.Invoke(p);
        return true;
    }

    private static void JumpTo(Party p, double position)
    {
        p.Position = Math.Clamp(position, 0, p.Title.Duration > 0 ? Math.Max(0, p.Title.Duration - 1) : double.MaxValue);
        p.Running = p.Ended = false;
        p.HeldSince = null;
        p.Jump++;
    }

    private static void End(Party p)
    {
        p.Position = p.Title.Duration;
        p.Playing = p.Running = false;
        p.Ended = true;
    }

    /// <summary>Lets the film run, or stand still for someone. True when that changed something.</summary>
    private bool Settle(Party p)
    {
        var now = _now();
        if (!p.Playing)
        {
            p.HeldSince = null;
            return false;
        }
        if (!p.Members.Any(m => p.IsHere(m, now)))
        {
            // Nobody is watching: it stays where they left it.
            p.Position = p.Now(now);
            p.Playing = p.Running = false;
            p.HeldSince = null;
            return true;
        }
        var waiting = p.Waiting(now);
        if (waiting.Count > 0 && now - (p.HeldSince ??= now) >= Patience)
        {
            foreach (var m in waiting)
            {
                m.Behind = true;
            }
            waiting.Clear();
        }
        if (waiting.Count > 0)
        {
            if (!p.Running)
            {
                return false;
            }
            p.Position = p.Now(now);
            p.Running = false;
            return true;
        }
        p.HeldSince = null;
        if (p.Running)
        {
            return false;
        }
        p.Running = true;
        p.At = now + (p.Started ? Lead : Countdown);
        p.Started = true;
        return true;
    }

    private void Remove(Party p, PartyMember m)
    {
        p.Members.Remove(m);
        if (m.Notes != null)
        {
            Lightcone.Host.AppLog.Info($"party {p.Id}: {m.Id} left after {(_now() - m.Joined).TotalMinutes:0} min ({m.Notes})");
        }
        Add(p, m.Id, null, "left");
        if (p.Members.Count == 0)
        {
            p.Empty = _now();
        }
        else if (p.Host == m.Id)
        {
            p.Host = p.Members.Where(x => p.IsHere(x, _now())).Append(p.Members[0]).First().Id;
        }
    }

    private void Add(Party p, string who, string? text, string? what, Gif? gif = null)
    {
        p.Lines.Add(new((p.Lines.Count == 0 ? 0 : p.Lines[^1].Seq) + 1, who, text, what, _now(), gif));
        if (p.Lines.Count > MostLines)
        {
            p.Marks.RemoveAll(m => m.Seq == p.Lines[0].Seq);
            p.Lines.RemoveAt(0);
        }
    }
}
