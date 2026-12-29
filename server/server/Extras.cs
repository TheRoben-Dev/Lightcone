using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <summary>
/// Trailers and other extras as things the player can stream (desktop PreShow.Item): an id that
/// stands for the extra's URL on the media server, kept in memory. Extras keep no progress or history.
/// </summary>
public sealed class Extras
{
    public const string Prefix = "extra:";
    private readonly ConcurrentDictionary<string, MediaItem> _items = new();

    public static bool Is(string id) => id.StartsWith(Prefix, StringComparison.Ordinal);

    public MediaItem Register(MediaItem film, Extra e)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(film.Id + "\n" + e.PlayUrl)))[..16].ToLowerInvariant();
        return _items.GetOrAdd(Prefix + hash, id => new MediaItem
        {
            Id = id,
            Title = film.Title,
            Subtitle = e.IsTrailer ? $"Coming soon · {e.Title}" : $"{e.Kind} · {e.Title}",
            Kind = MediaKind.Movie,
            Duration = e.Duration,
            PosterUrl = e.ThumbUrl ?? film.PosterUrl,
            PlayUrl = e.PlayUrl,
            SourceId = "extra",
            SourceName = film.SourceName,
            Year = film.Year,
            ParentId = film.Id,
            ParentTitle = film.Title,
        });
    }

    public MediaItem? Find(string id) => _items.TryGetValue(id, out var item) ? item : null;
}
