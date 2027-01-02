namespace Lightcone.Web;

/// <summary>A title someone rated, in points out of ten.</summary>
public sealed record Rated(string Kind, string Title, int? Year, int Points, string ItemId, string? Poster);

/// <summary>How closely two people's ratings line up.</summary>
public static class Taste
{
    /// <summary>With fewer titles in common than this, a number would say nothing.</summary>
    public const int Least = 3;

    public sealed record Both(Rated Mine, Rated Theirs)
    {
        public int Apart => Math.Abs(Mine.Points - Theirs.Points);
    }

    /// <param name="Percent">100: the same stars for everything. 0: five stars against one every time. Null: too little to go by.</param>
    public sealed record Result(int Common, int? Percent, List<Both> Apart, List<Both> Loved);

    /// <summary>Of several ratings for one title, the last in the list counts.</summary>
    public static Result Match(IEnumerable<Rated> mine, IEnumerable<Rated> theirs)
    {
        static Dictionary<(string, string, int?), Rated> Map(IEnumerable<Rated> list)
        {
            var d = new Dictionary<(string, string, int?), Rated>();
            foreach (var r in list.Where(r => r.Points > 0))
            {
                d[(r.Kind, r.Title.ToLowerInvariant(), r.Year)] = r;
            }
            return d;
        }
        var a = Map(mine);
        var both = Map(theirs).Where(t => a.ContainsKey(t.Key)).Select(t => new Both(a[t.Key], t.Value)).ToList();
        return new Result(both.Count, both.Count < Least ? null : (int)Math.Max(0, Math.Round(100 - both.Average(b => b.Apart) * 12.5)),
            both.Where(b => b.Apart >= 4).OrderByDescending(b => b.Apart).ThenBy(b => b.Mine.Title, StringComparer.CurrentCultureIgnoreCase).Take(3).ToList(),
            both.Where(b => b.Mine.Points >= 8 && b.Theirs.Points >= 8).OrderByDescending(b => b.Mine.Points + b.Theirs.Points).ThenBy(b => b.Mine.Title, StringComparer.CurrentCultureIgnoreCase).Take(4).ToList());
    }
}
