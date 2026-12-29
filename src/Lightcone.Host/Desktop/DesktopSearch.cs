using System.Text;
using System.Text.Json.Serialization;
using Lightcone.Core;
using Lightcone.Host.Library;

namespace Lightcone.Host.Desktop;

/// <summary>One searchable library item, as the search index keeps it.</summary>
/// <param name="Owner">The show, artist or game folder it also matches by.</param>
/// <param name="Order">Kind order on a tie: movies and shows, albums, clips, episodes, tracks.</param>
/// <param name="Art">Pictures that may be on disk, best first (its own, then its show's or album's).</param>
public sealed record SearchEntry(string Id, string Kind, string Title, string? Owner, string? Subtitle, int? Year, string Source, int Order, int Season, int Index, string[] Art);

/// <summary>One `lightcone search --json` result.</summary>
/// <param name="Kind">"movie", "episode", "show", "album", "track" or "clip".</param>
/// <param name="Source">"local", "jellyfin" or "plex".</param>
/// <param name="Art">A picture already on disk, or null.</param>
/// <param name="Uri">lightcone://play/&lt;id&gt; (see <see cref="ItemUri"/>): what `lightcone` opens to play it.</param>
public sealed record SearchHit(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("subtitle")] string? Subtitle,
    [property: JsonPropertyName("year")] int? Year,
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("art")] string? Art,
    [property: JsonPropertyName("uri")] string Uri);

/// <summary>
/// Library search for the desktop (KRunner-style launchers, scripts): matches titles, show names
/// and artists, ignoring case and accents, over what the library has saved on this device (Plex
/// and Jellyfin caches, folder indexes). No network and no app needed.
/// </summary>
public static class DesktopSearch
{
    public const int MaxResults = 20;

    /// <summary>The kind as the JSON names it, or null for kinds search doesn't return.</summary>
    public static string? KindName(MediaKind kind) => kind switch
    {
        MediaKind.Movie => "movie",
        MediaKind.Episode => "episode",
        MediaKind.Show => "show",
        MediaKind.Album => "album",
        MediaKind.Track => "track",
        MediaKind.Clip => "clip",
        _ => null,
    };

    /// <summary>"local", "jellyfin" or "plex" for a source type; null for the sample library and anything else.</summary>
    public static string? SourceName(string? sourceType) => sourceType switch
    {
        LocalFolderSource.TypeName => "local",
        "Jellyfin" => "jellyfin",
        "Plex" => "plex",
        _ => null,
    };

    // Base letters of the accented Latin letters (U+00C0–U+024F, U+1E00–U+1EFF; '.' = none), worked
    // out from Unicode's decompositions. The CLI runs with invariant globalization, where
    // string.Normalize can't decompose, so folding can't lean on it.
    private const string LatinBase = "aaaaaa.ceeeeiiii.nooooo..uuuuy..aaaaaa.ceeeeiiii.nooooo..uuuuy.yaaaaaaccccccccdd..eeeeeeeeeegggggggghh..iiiiiiiii...jjkk.llllll....nnnnnn...oooooo..rrrrrrsssssssstttt..uuuuuuuuuuuuwwyyyzzzzzz.................................oo.............uu............................aaiioouuuuuuuuuu.aaaa....ggkkoooo..j...gg..nnaa....aaaaeeeeiiiioooorrrruuuusstt..hh......aaeeooooooooyy............................";
    private const string LatinExtendedBase = "aabbbbbbccddddddddddeeeeeeeeeeffgghhhhhhhhhhiiiikkkkkkllllllllmmmmmmnnnnnnnnoooooooopppprrrrrrrrssssssssssttttttttuuuuuuuuuuvvvvwwwwwwwwwwxxxxyyzzzzzzhtwy......aaaaaaaaaaaaaaaaaaaaaaaaeeeeeeeeeeeeeeeeiiiioooooooooooooooooooooooouuuuuuuuuuuuuuyyyyyyyy......";

    /// <summary>Lower case without accents or other marks ("Amélie" → "amelie", "Ærø" → "aero").</summary>
    public static string Fold(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c is >= '\u0300' and <= '\u036f')
            {
                continue;  // a combining accent (text that came decomposed)
            }
            var b = c is >= '\u00c0' and <= '\u024f' ? LatinBase[c - 0xc0] : c is >= '\u1e00' and <= '\u1eff' ? LatinExtendedBase[c - 0x1e00] : '.';
            if (b != '.')
            {
                sb.Append(b);
                continue;
            }
            sb.Append(c switch { 'ß' => "ss", 'æ' or 'Æ' => "ae", 'œ' or 'Œ' => "oe", 'ø' or 'Ø' => "o", 'đ' or 'Đ' => "d", 'ł' or 'Ł' => "l", 'ı' => "i", 'þ' or 'Þ' => "th", _ => char.ToLowerInvariant(c).ToString() });
        }
        return sb.ToString();
    }

    private static string[] Words(string s) => Fold(s).Split(new[] { ' ', '\t', '\n', '.', ',', ':', '-', '_', '\'', '"', '(', ')', '!', '?', '&', '/' }, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// The library as search entries: movies, shows, episodes, albums, tracks and clips from Plex,
    /// Jellyfin and local folders (not the sample library, not watchlist titles no library has).
    /// </summary>
    /// <param name="sourceType">Source id → its type ("Plex", "Jellyfin", "Folder").</param>
    /// <param name="find">Looks up an item by id (an episode's show, a track's album).</param>
    /// <param name="artCacheDir">The app's art cache, for where downloaded posters would be.</param>
    public static IEnumerable<SearchEntry> Entries(IEnumerable<MediaItem> items, Func<string, string?> sourceType, Func<string, MediaItem?>? find = null, string? artCacheDir = null)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var i in items)
        {
            if (KindName(i.Kind) is not { } kind || SourceName(sourceType(i.SourceId)) is not { } source || i.NotInLibrary || !seen.Add(i.Id))
            {
                continue;
            }
            var owner = i.Kind is MediaKind.Episode or MediaKind.Track or MediaKind.Album or MediaKind.Clip && i.ParentTitle is { Length: > 0 } pt ? pt : null;
            var order = i.Kind switch { MediaKind.Movie or MediaKind.Show => 0, MediaKind.Album => 1, MediaKind.Clip => 2, MediaKind.Episode => 3, _ => 4 };
            var art = new List<string>(3);
            void AddArt(MediaItem? x)
            {
                if (x?.Poster is { Length: > 0 } p)
                {
                    art.Add(p);
                }
                if (x?.PosterUrl is { Length: > 0 } u && artCacheDir != null)
                {
                    art.Add(ArtCache.FileFor(artCacheDir, u));
                }
            }
            AddArt(i);
            if (i.ParentId is { } pid && find != null)
            {
                AddArt(find(pid));
            }
            yield return new SearchEntry(i.Id, kind, i.Title, owner, SubtitleOf(i, find), i.Year, source, order, i.Season ?? 0, i.Index ?? 0, [.. art]);
        }
    }

    /// <summary>Searches library items (see <see cref="Entries"/> and the other overload).</summary>
    public static IReadOnlyList<SearchHit> Search(IEnumerable<MediaItem> items, string text, Func<string, string?> sourceType,
        Func<string, MediaItem?>? find = null, string? artCacheDir = null, int max = MaxResults) =>
        Search(Entries(items, sourceType, find, artCacheDir), text, null, max);

    /// <summary>
    /// Entries matching every word of <paramref name="text"/> in their title, show or artist; best first:
    /// exact title, title starting with the text, a title word starting with it, then matches by
    /// show or artist. Movies, shows and albums come before episodes and tracks on a tie. Empty text: none.
    /// </summary>
    /// <param name="exists">File check for the art paths (tests pass their own).</param>
    public static IReadOnlyList<SearchHit> Search(IEnumerable<SearchEntry> entries, string text, Func<string, bool>? exists = null, int max = MaxResults)
    {
        var words = Words(text);
        if (words.Length == 0 || max <= 0)
        {
            return [];
        }
        exists ??= File.Exists;
        var phrase = string.Join(' ', words);
        var hits = new List<(SearchEntry Entry, int Rank)>();
        foreach (var e in entries)
        {
            var title = Words(e.Title);
            var owner = e.Owner is { } o ? Words(o) : [];
            // Every word somewhere in the title or the show / artist (a word may be the start of one: "matr" finds Matrix).
            bool Has(string w) => title.Any(t => t.Contains(w, StringComparison.Ordinal)) || owner.Any(t => t.Contains(w, StringComparison.Ordinal));
            if (!words.All(Has))
            {
                continue;
            }
            var joined = string.Join(' ', title);
            var bare = string.Join(' ', Words(MediaLibrary.SortTitle(e.Title)));  // "The Matrix" also starts with "matrix"
            var rank = joined == phrase || bare == phrase ? 0
                : joined.StartsWith(phrase, StringComparison.Ordinal) || bare.StartsWith(phrase, StringComparison.Ordinal) ? 1
                : words.All(w => title.Any(t => t.StartsWith(w, StringComparison.Ordinal))) ? 2
                : words.All(w => title.Any(t => t.Contains(w, StringComparison.Ordinal))) ? 3
                : 4;  // through the show or artist
            hits.Add((e, rank));
        }
        return hits
            .OrderBy(h => h.Rank)
            .ThenBy(h => h.Entry.Order)
            .ThenBy(h => h.Entry.Season).ThenBy(h => h.Entry.Index)
            .ThenBy(h => MediaLibrary.SortTitle(h.Entry.Title), StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .Select(h => new SearchHit(h.Entry.Id, h.Entry.Kind, h.Entry.Title, h.Entry.Subtitle, h.Entry.Year, h.Entry.Source,
                h.Entry.Art.FirstOrDefault(exists), ItemUri.For(h.Entry.Id)))
            .ToList();
    }

    /// <summary>The second line: "Show · S1 · E3" for an episode, "Artist · Album" for a track, else the item's own.</summary>
    public static string? SubtitleOf(MediaItem item, Func<string, MediaItem?>? find = null)
    {
        switch (item.Kind)
        {
            case MediaKind.Episode:
                var se = string.Join(" · ", new[] { item.Season is { } s ? $"S{s}" : null, item.Index is { } e ? $"E{e}" : null }.OfType<string>());
                return string.Join(" · ", new[] { item.ParentTitle, se.Length > 0 ? se : null }.OfType<string>()) is { Length: > 0 } t ? t : item.Subtitle;
            case MediaKind.Track:
                var album = item.ParentId is { } pid ? find?.Invoke(pid)?.Title : null;
                return string.Join(" · ", new[] { item.Subtitle ?? item.ParentTitle, album }.OfType<string>().Distinct()) is { Length: > 0 } a ? a : null;
            default:
                return item.Subtitle ?? item.ParentTitle;
        }
    }
}
