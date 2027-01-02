using System.Text.Json;

namespace Lightcone.Web;

/// <param name="Id">"movie:603" or "tv:1396": one request per title, however many people ask.</param>
/// <param name="People">Everyone who wants it, whoever asked first on top. Each is a vote for how soon it should come.</param>
/// <param name="Seasons">For a show: the seasons asked for (empty = all of it).</param>
/// <param name="Status">"open", "declined" or "available".</param>
public sealed record MediaRequest(string Id, string Title, int? Year, string Kind, string? Poster, List<string> People, List<int> Seasons,
    DateTime Asked, string Status = "open", DateTime? Closed = null)
{
    public bool IsOpen => Status == "open";
}

/// <summary>Titles people asked for that the library doesn't have (requests.json). Nothing is ever downloaded.</summary>
public sealed class Requests
{
    private readonly string _file;
    private readonly object _gate = new();
    private readonly List<MediaRequest> _all;

    public Requests(string file)
    {
        _file = file;
        try
        {
            _all = File.Exists(file) ? JsonSerializer.Deserialize<List<MediaRequest>>(File.ReadAllText(file), Json.Options) ?? [] : [];
        }
        catch (JsonException)
        {
            _all = [];
        }
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<MediaRequest> All
    {
        get
        {
            lock (_gate)
            {
                return _all.OrderByDescending(r => r.Asked).ToList();
            }
        }
    }

    public MediaRequest? Get(string id)
    {
        lock (_gate)
        {
            return _all.FirstOrDefault(r => r.Id == id);
        }
    }

    /// <summary>
    /// Asks for a title. Someone else asking for the same one joins that request; a closed one opens
    /// again. <paramref name="news"/> is false when nothing more is asked for than before: that is one more vote.
    /// </summary>
    public MediaRequest Add(string accountId, string id, string title, int? year, string kind, string? poster, IReadOnlyCollection<int> seasons, out bool news)
    {
        lock (_gate)
        {
            var i = _all.FindIndex(r => r.Id == id);
            if (i < 0 || !_all[i].IsOpen)
            {
                var fresh = new MediaRequest(id, title, year, kind, poster, [accountId], seasons.Distinct().Order().ToList(), DateTime.UtcNow);
                if (i < 0)
                {
                    _all.Add(fresh);
                }
                else
                {
                    _all[i] = fresh;
                }
                news = true;
                Save();
                return fresh;
            }
            var old = _all[i];
            // All of it (no list) covers any seasons.
            var merged = old.Seasons.Count == 0 || seasons.Count == 0 ? [] : old.Seasons.Union(seasons).Order().ToList();
            news = !merged.SequenceEqual(old.Seasons);
            if (news || !old.People.Contains(accountId))
            {
                _all[i] = old with { People = old.People.Union([accountId]).ToList(), Seasons = merged };
                Save();
            }
            return _all[i];
        }
    }

    /// <summary>One vote a person for an open request, as it stands. Taking back the last one takes the request away.</summary>
    public bool Vote(string id, string accountId, bool on)
    {
        lock (_gate)
        {
            var i = _all.FindIndex(r => r.Id == id && r.IsOpen);
            if (i < 0)
            {
                return false;
            }
            if (!on)
            {
                Withdraw(id, accountId);
            }
            else if (!_all[i].People.Contains(accountId))
            {
                _all[i] = _all[i] with { People = [.. _all[i].People, accountId] };
                Save();
            }
            return true;
        }
    }

    public MediaRequest? Close(string id, string status)
    {
        lock (_gate)
        {
            var i = _all.FindIndex(r => r.Id == id);
            if (i < 0)
            {
                return null;
            }
            _all[i] = _all[i] with { Status = status, Closed = DateTime.UtcNow };
            Save();
            return _all[i];
        }
    }

    /// <summary>Takes one person off a request; it goes away with the last one.</summary>
    public bool Withdraw(string id, string accountId)
    {
        lock (_gate)
        {
            var i = _all.FindIndex(r => r.Id == id && r.People.Contains(accountId));
            if (i < 0)
            {
                return false;
            }
            var people = _all[i].People.Where(p => p != accountId).ToList();
            if (people.Count == 0)
            {
                _all.RemoveAt(i);
            }
            else
            {
                _all[i] = _all[i] with { People = people };
            }
            Save();
            return true;
        }
    }

    public bool Remove(string id)
    {
        lock (_gate)
        {
            var gone = _all.RemoveAll(r => r.Id == id) > 0;
            if (gone)
            {
                Save();
            }
            return gone;
        }
    }

    private void Save() => Json.Save(_file, _all);
}
