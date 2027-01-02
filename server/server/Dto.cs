using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <summary>What the app sees of an item: no media-server URLs or tokens, art through <see cref="Images"/>.</summary>
public sealed record ItemDto(
    string Id,
    string Title,
    string Kind,
    string? Subtitle,
    int? Year,
    string? Overview,
    IReadOnlyList<string> Genres,
    double? Duration,
    string? DurationText,
    string? Poster,
    string? ParentId,
    string? ParentTitle,
    int? Index,
    int? Season,
    string? SeasonTitle,
    string Source,
    string SourceName,
    bool Playable,
    bool Watched,
    double? Position,
    int? Unwatched,
    bool OnWatchlist,
    string? ContentRating,
    double? Rating,
    bool NotInLibrary,
    IReadOnlyList<string> Collections,
    IReadOnlyList<string> Directors,
    string? Added,
    string? Request = null,
    IReadOnlyList<string>? Covers = null,
    bool? Anime = null,
    bool? Started = null,
    bool? Continuing = null);

public sealed record RowDto(string Id, string Title, bool Wide, IReadOnlyList<ItemDto> Items);

public sealed record SeasonDto(int Key, int? Number, string Title, string? Poster, IReadOnlyList<ItemDto> Episodes);

public sealed record PersonDto(string Name, string? Role, string Job, string Credit, string? Photo, string Key, string SourceId);

public sealed record ExtraDto(string Title, string Kind, double? Duration, string? Thumb, string Key);

public sealed class Mapper(AppHost host, Images images)
{
    private MediaLibrary Lib => host.Library;

    public ItemDto Item(MediaItem i)
    {
        var covers = i.Kind == MediaKind.Collection
            ? Lib.CollectionCovers(i.Id).Select(c => images.Link(c.Poster ?? c.PosterUrl)).OfType<string>().ToList()
            : null;
        var show = i.Kind is MediaKind.Show && !i.NotInLibrary;
        var unwatched = i.Kind is MediaKind.Show ? Lib.UnwatchedCount(i) : null;
        var watched = show ? Lib.Seen(i) : Lib.IsWatched(i);
        var started = show && Lib.Started(i);
        var pos = i.Playable ? Lib.PositionOf(i) : null;
        return new ItemDto(
            i.Id, i.Title, i.Kind.ToString().ToLowerInvariant(), i.Subtitle, i.Year, i.Overview, i.Genres,
            i.Duration, i.DurationText,
            covers is { Count: > 0 } ? covers[0] : images.Link(i.Poster ?? i.PosterUrl),
            i.ParentId, i.ParentTitle, i.Index, i.Season, i.SeasonTitle,
            i.SourceId, i.SourceName, i.Playable,
            watched, pos,
            unwatched,
            i.Kind is MediaKind.Movie or MediaKind.Show && Lib.OnWatchlist(i),
            i.ContentRating, i.Rating, i.NotInLibrary, i.Collections, i.Directors,
            i.Added == default ? null : i.Added.ToString("O"),
            Covers: covers, Anime: Lib.IsAnime(i) ? true : null, Started: started ? true : null,
            Continuing: !watched && (started || pos != null) && Lib.OnContinue(i) ? true : null);
    }

    public IReadOnlyList<ItemDto> Items(IEnumerable<MediaItem> items) => items.Select(Item).ToList();

    /// <summary>Continue watching: also the next episodes, which weren't begun themselves.</summary>
    public IReadOnlyList<ItemDto> Continue(IEnumerable<MediaItem> items) => items.Select(i => Item(i) with { Continuing = true }).ToList();

    public RowDto Row(HomeRow r) => new(r.Id, r.Title, r.Wide, r.Id == "continue" ? Continue(r.Items) : Items(r.Items));

    public SeasonDto Season(ShowSeason s) => new(s.Key, s.Number, s.Title, images.Link(s.PosterUrl), Items(s.Episodes));

    public PersonDto Person(Person p) => new(p.Name, p.Role, p.Job, p.Credit, images.Link(p.PhotoUrl), p.Key, p.SourceId);

    public ExtraDto Extra(Extra e, Func<string, string> register) => new(e.Title, e.Kind, e.Duration, images.Link(e.ThumbUrl), register(e.PlayUrl));
}
