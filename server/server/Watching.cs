namespace Lightcone.Web;

/// <summary>What someone's player is on, as last heard from it.</summary>
/// <param name="ItemId">The movie or episode.</param>
/// <param name="About">What hiding goes by: the movie, or the episode's show.</param>
/// <param name="Cast">It plays on a TV, which can't be in a watch party.</param>
public sealed record WatchingNow(string Device, string ItemId, string About, double Position, double Duration, bool Paused, bool Cast, DateTime At, DateTime Since)
{
    /// <summary>Where it is by now: players only say every ten seconds.</summary>
    public double Place(DateTime now)
    {
        var t = Position + (Paused ? 0 : Math.Max(0, (now - At).TotalSeconds));
        return Duration > 0 ? Math.Min(Duration, t) : t;
    }
}

/// <summary>Someone asks to watch along.</summary>
public sealed record JoinAsk(string Id, string From, string To, DateTime At)
{
    /// <summary>When they were told not now.</summary>
    public DateTime? No { get; init; }
}

/// <summary>
/// What everyone's players are on right now, and who asked to join whom. It lives in memory and is no history:
/// what stops is forgotten. Who may see it is decided in <see cref="WatchingApi"/>.
/// </summary>
public sealed class Watching(Func<DateTime>? now = null)
{
    /// <summary>A player not heard from is gone. (A paused one in a hidden tab only gets to say something once a minute.)</summary>
    public static readonly TimeSpan GoneAfter = TimeSpan.FromSeconds(80);

    /// <summary>Paused longer than this isn't watching any more.</summary>
    public static readonly TimeSpan LeftAfter = TimeSpan.FromMinutes(10);

    /// <summary>A question nobody answered, and how long a no stands.</summary>
    public static readonly TimeSpan AskFor = TimeSpan.FromMinutes(2), NoFor = TimeSpan.FromMinutes(10);

    private readonly object _gate = new();
    private readonly Dictionary<(string Account, string Device), WatchingNow> _all = [];
    private readonly List<JoinAsk> _asks = [];
    private readonly Func<DateTime> _now = now ?? (() => DateTime.UtcNow);

    public DateTime Now => _now();

    /// <summary>A player says how it is doing. True when that is news to friends: it started, stopped, paused, went on or changed title.</summary>
    public bool Report(string accountId, string device, string itemId, string about, double position, double duration, string state, bool cast = false)
    {
        lock (_gate)
        {
            var t = _now();
            var before = Get(accountId);
            var key = (accountId, device);
            var had = _all.GetValueOrDefault(key);
            if (state is "stopped" or "ended")
            {
                // (The end of one episode can be told after the start of the next.)
                if (had?.ItemId == itemId)
                {
                    _all.Remove(key);
                }
            }
            else
            {
                var paused = state == "paused";
                _all[key] = new(device, itemId, about, double.IsFinite(position) ? Math.Max(0, position) : 0, double.IsFinite(duration) ? duration : 0, paused, cast, t,
                    had != null && had.ItemId == itemId && had.Paused == paused ? had.Since : t);
            }
            var after = Get(accountId);
            return (before?.ItemId, before?.Paused, before?.Cast) != (after?.ItemId, after?.Paused, after?.Cast);
        }
    }

    /// <summary>The page with the player in it was closed, which says nothing about where the film is.</summary>
    public bool Close(string accountId, string device)
    {
        lock (_gate)
        {
            var before = Get(accountId);
            _all.Remove((accountId, device));
            return before?.ItemId != Get(accountId)?.ItemId;
        }
    }

    /// <summary>What someone is watching: of several screens the one that plays, and then the one that started last.</summary>
    public WatchingNow? Of(string accountId)
    {
        lock (_gate)
        {
            return Get(accountId);
        }
    }

    private WatchingNow? Get(string accountId)
    {
        var t = _now();
        foreach (var old in _all.Where(x => t - x.Value.At > GoneAfter).Select(x => x.Key).ToList())
        {
            _all.Remove(old);
        }
        return _all.Where(x => x.Key.Account == accountId && !(x.Value.Paused && t - x.Value.Since > LeftAfter)).Select(x => x.Value)
            .OrderBy(x => x.Paused).ThenByDescending(x => x.Since).FirstOrDefault();
    }

    /// <summary>Asks to join. Asking twice is asking once, and after a no it stays a no for a while.</summary>
    public (JoinAsk Ask, bool News) Ask(string from, string to)
    {
        lock (_gate)
        {
            if (Between(from, to) is { } had)
            {
                return (had, false);
            }
            var ask = new JoinAsk(Social.NewId(), from, to, _now());
            _asks.Add(ask);
            return (ask, true);
        }
    }

    /// <summary>What someone asked and that still stands: waiting for an answer, or told not now.</summary>
    public JoinAsk? Between(string from, string to)
    {
        lock (_gate)
        {
            Tidy();
            return _asks.FirstOrDefault(a => a.From == from && a.To == to);
        }
    }

    /// <summary>The ones waiting for this person's answer, longest first.</summary>
    public List<JoinAsk> For(string to)
    {
        lock (_gate)
        {
            Tidy();
            return _asks.Where(a => a.To == to && a.No == null).ToList();
        }
    }

    /// <summary>Takes a question back. Null when it was answered already.</summary>
    public JoinAsk? Withdraw(string from, string to) => Take(a => a.From == from && a.To == to && a.No == null, null);

    /// <summary>Answers one. Null when it was taken back or is too old.</summary>
    public JoinAsk? Answer(string id, string to, bool yes) => Take(a => a.Id == id && a.To == to && a.No == null, yes ? null : a => a with { No = _now() });

    private JoinAsk? Take(Func<JoinAsk, bool> which, Func<JoinAsk, JoinAsk>? instead)
    {
        lock (_gate)
        {
            Tidy();
            var i = _asks.FindIndex(a => which(a));
            if (i < 0)
            {
                return null;
            }
            var ask = _asks[i];
            _asks.RemoveAt(i);
            if (instead != null)
            {
                _asks.Add(instead(ask));
            }
            return ask;
        }
    }

    private void Tidy()
    {
        var t = _now();
        _asks.RemoveAll(a => a.No is { } no ? t - no > NoFor : t - a.At > AskFor);
    }

    public void ForgetAccount(string accountId)
    {
        lock (_gate)
        {
            foreach (var key in _all.Keys.Where(k => k.Account == accountId).ToList())
            {
                _all.Remove(key);
            }
            _asks.RemoveAll(a => a.From == accountId || a.To == accountId);
        }
    }
}
