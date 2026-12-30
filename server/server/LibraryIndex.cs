using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <summary>
/// Which TMDB titles one person's library has. Matches by TMDB id, then by IMDb or TVDB id (looked up
/// at TMDB in the background), and by exact title, kind and year only for items without a TMDB match.
/// Only movies and shows are ever matched.
/// </summary>
public sealed class LibraryIndex(Tmdb tmdb)
{
    private sealed record Built(int Version, int Ids, Dictionary<string, MediaItem> ById, Dictionary<string, MediaItem> ByTitle);

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<MediaLibrary, Built> _built = new();

    // "movie:imdb:tt0133093" → "603" ("" = TMDB doesn't know it).
    private readonly ConcurrentDictionary<string, string> _resolved = new();
    private readonly ConcurrentDictionary<string, byte> _asking = new();
    private int _ids;

    public static string Key(MediaKind kind, int id) => $"{(kind == MediaKind.Show ? "tv" : "movie")}:{id}";

    /// <summary>The library's own item for a TMDB title, or null.</summary>
    public MediaItem? Find(MediaLibrary library, MediaKind kind, int tmdbId, string? title, string? originalTitle, int? year)
    {
        var b = Get(library);
        if (b.ById.TryGetValue(Key(kind, tmdbId), out var item))
        {
            return item;
        }
        if (year == null)
        {
            return null;
        }
        foreach (var t in new[] { title, originalTitle })
        {
            if (t is { Length: > 0 } && b.ByTitle.TryGetValue(TitleKey(kind, t, year.Value), out item))
            {
                return item;
            }
        }
        return null;
    }

    /// <summary>The TMDB id of a library item, when it's known.</summary>
    public int? TmdbIdOf(MediaItem item) =>
        item.Kind is MediaKind.Movie or MediaKind.Show && IdOf(item) is { Length: > 0 } s && int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

    /// <summary>Looks again at what couldn't be matched (a key was just added).</summary>
    public void Refresh() => Interlocked.Increment(ref _ids);

    private Built Get(MediaLibrary library)
    {
        var (version, ids) = (library.Version, Volatile.Read(ref _ids));
        if (_built.TryGetValue(library, out var b) && b.Version == version && b.Ids == ids)
        {
            return b;
        }
        b = new Built(version, ids, new(), new());
        var unknown = new List<MediaItem>();
        foreach (var i in library.All.Where(i => i.Kind is MediaKind.Movie or MediaKind.Show && !i.NotInLibrary))
        {
            if (TmdbIdOf(i) is { } id)
            {
                b.ById.TryAdd(Key(i.Kind, id), i);
                continue;
            }
            if (i.Year is { } y)
            {
                b.ByTitle.TryAdd(TitleKey(i.Kind, i.Title, y), i);
            }
            if (Lookup(i) is { } l && !_resolved.ContainsKey(l.Key))
            {
                unknown.Add(i);
            }
        }
        _built.AddOrUpdate(library, b);
        if (unknown.Count > 0 && tmdb.Ready)
        {
            _ = Task.Run(() => ResolveAsync(unknown));
        }
        return b;
    }

    private string? IdOf(MediaItem i) =>
        i.TmdbId ?? (Lookup(i) is { } l && _resolved.TryGetValue(l.Key, out var id) ? id : null);

    private static (string Key, string Id, string Source)? Lookup(MediaItem i) =>
        i.ImdbId is { } imdb ? ($"{i.Kind}:imdb:{imdb}", imdb, "imdb_id")
        : i.TvdbId is { } tvdb ? ($"{i.Kind}:tvdb:{tvdb}", tvdb, "tvdb_id")
        : null;

    private async Task ResolveAsync(List<MediaItem> items)
    {
        var found = false;
        foreach (var i in items)
        {
            if (Lookup(i) is not { } l || _resolved.ContainsKey(l.Key) || !_asking.TryAdd(l.Key, 0))
            {
                continue;
            }
            try
            {
                var r = await tmdb.GetAsync($"/3/find/{Uri.EscapeDataString(l.Id)}", TimeSpan.FromDays(30), CancellationToken.None, ("external_source", l.Source));
                var hit = Tmdb.List(r, i.Kind == MediaKind.Show ? "tv_results" : "movie_results").Select(x => Tmdb.Int(x, "id")).FirstOrDefault(x => x != null);
                _resolved[l.Key] = hit?.ToString(CultureInfo.InvariantCulture) ?? "";
                found |= hit != null;
            }
            catch (TmdbException)
            {
                break;  // asked again when the library or the key changes
            }
            finally
            {
                _asking.TryRemove(l.Key, out _);
            }
        }
        if (found)
        {
            Interlocked.Increment(ref _ids);
        }
    }

    internal static string TitleKey(MediaKind kind, string title, int year)
    {
        var sb = new StringBuilder(kind == MediaKind.Show ? "tv:" : "movie:").Append(year).Append(':');
        foreach (var c in title.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
            }
            else if (c == '&')
            {
                sb.Append("and");
            }
        }
        return sb.ToString();
    }
}
