namespace Lightcone.Web;

/// <param name="Kind">"movie" or "show".</param>
public sealed record ListTitle(string ItemId, string Kind, string Title, int? Year, string? Poster, string By, DateTime At);

/// <summary>A list of movies and shows that friends follow, and that the people its maker picked add to.</summary>
public sealed record SharedList
{
    public required string Id { get; init; }
    public required string By { get; init; }
    public required string Name { get; init; }
    public string? About { get; init; }
    public DateTime Made { get; init; } = DateTime.UtcNow;
    public DateTime Changed { get; init; } = DateTime.UtcNow;

    /// <summary>Who may add to it besides its maker.</summary>
    public List<string> Helpers { get; init; } = [];
    public List<string> Followers { get; init; } = [];
    public List<ListTitle> Titles { get; init; } = [];

    public bool MayAdd(string accountId) => By == accountId || Helpers.Contains(accountId);
}

public sealed class SharedLists(string file) : Shelf<SharedList>(file)
{
    public const int MaxTitles = 500;
    public const int MaxLists = 100;

    public SharedList? Get(string id) => All.FirstOrDefault(l => l.Id == id);

    public SharedList Add(SharedList list)
    {
        lock (Gate)
        {
            if (Rows.Count(l => l.By == list.By) >= MaxLists)
            {
                throw new ClipException($"You have {MaxLists} shared lists. Delete one first.");
            }
            Put([.. Rows, list]);
            return list;
        }
    }

    public SharedList? Update(string id, Func<SharedList, SharedList> change)
    {
        lock (Gate)
        {
            if (Get(id) is not { } old)
            {
                return null;
            }
            var next = change(old);
            Put(Rows.Select(l => l.Id == id ? next : l).ToList());
            return next;
        }
    }

    public void Remove(string id)
    {
        lock (Gate)
        {
            Put(Rows.Where(l => l.Id != id).ToList());
        }
    }

    /// <summary>Their lists go with them. What they added to someone else's stays.</summary>
    public void ForgetAccount(string accountId)
    {
        lock (Gate)
        {
            Put(Rows.Where(l => l.By != accountId).Select(l => l with { Helpers = l.Helpers.Where(x => x != accountId).ToList(), Followers = l.Followers.Where(x => x != accountId).ToList() }).ToList());
        }
    }
}
