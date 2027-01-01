using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <summary>What people say about one episode. It belongs to the episode, whichever server someone has it from.</summary>
public sealed record EpisodeTalk
{
    public required string Id { get; init; }
    public required string Show { get; init; }
    public int? Year { get; init; }
    public string? TmdbId { get; init; }
    public int Season { get; init; }
    public int Number { get; init; }
    public string Title { get; init; } = "";
    public string? Poster { get; init; }

    /// <summary>The episode where it was talked about first.</summary>
    public required string ItemId { get; init; }
    public List<ClipComment> Comments { get; init; } = [];

    public bool Is(MediaItem show, int season, int number) => Season == season && Number == number && IsShow(show);

    public bool IsShow(MediaItem show) => TmdbId != null && show.TmdbId != null ? TmdbId == show.TmdbId
        : Year == show.Year && string.Equals(Show, show.Title, StringComparison.OrdinalIgnoreCase);
}

public sealed class Episodes(string file) : Shelf<EpisodeTalk>(file)
{
    public EpisodeTalk? Get(string id) => All.FirstOrDefault(t => t.Id == id);

    public EpisodeTalk? Of(MediaItem show, MediaItem episode) => All.FirstOrDefault(t => t.Is(show, episode.Season ?? 1, episode.Index ?? 0));

    public EpisodeTalk Comment(MediaItem show, MediaItem episode, Account who, string? text, string? to)
    {
        lock (Gate)
        {
            var talk = Of(show, episode) ?? new EpisodeTalk
            {
                Id = Social.NewId(), Show = show.Title, Year = show.Year, TmdbId = show.TmdbId, Season = episode.Season ?? 1, Number = episode.Index ?? 0,
                Title = episode.Title, Poster = show.PosterUrl, ItemId = episode.Id,
            };
            talk = talk with { Comments = ClipComment.Add(talk.Comments, who, text, to, "This episode") };
            Put([.. Rows.Where(t => t.Id != talk.Id), talk]);
            return talk;
        }
    }

    public void Uncomment(string id, string commentId)
    {
        lock (Gate)
        {
            Put(Rows.Select(t => t.Id == id ? t with { Comments = t.Comments.Where(c => c.Id != commentId).ToList() } : t).Where(t => t.Comments.Count > 0).ToList());
        }
    }
}
