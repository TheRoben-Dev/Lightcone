using System.Text;
using Lightcone.Core;
using Lightcone.Host.Library;

namespace Lightcone.Host.Mpris;

/// <summary>
/// What MPRIS says about the item playing (the Metadata property). Kept as plain values so a
/// change is a simple comparison, and so the mapping per kind is unit tested without D-Bus.
/// </summary>
/// <param name="TrackId">mpris:trackid, a D-Bus object path unique to the item.</param>
/// <param name="LengthUs">mpris:length in microseconds, when known.</param>
/// <param name="Artist">xesam:artist (sent as a one-item list): the show, artist, director or folder.</param>
/// <param name="Album">xesam:album: the season, album or nothing.</param>
/// <param name="Url">xesam:url: a file:// URI for files on this device, the lightcone:// URI for server items (never a server URL with its token).</param>
/// <param name="ArtUrl">mpris:artUrl: file:// path of a picture already on disk, or null.</param>
public sealed record MprisTrack(string TrackId, long? LengthUs, string Title, string? Artist, string? Album, string Url, string? ArtUrl);

public static class MprisMetadata
{
    public const string TrackPathPrefix = "/dev/theroben/lightcone/track/";

    /// <summary>
    /// An object path for an item id: letters and digits as they are, anything else as _XX (UTF-8
    /// hex), so every id gets its own valid path.
    /// </summary>
    public static string TrackIdFor(string itemId)
    {
        var sb = new StringBuilder(TrackPathPrefix, TrackPathPrefix.Length + itemId.Length * 2);
        foreach (var b in Encoding.UTF8.GetBytes(itemId))
        {
            if (b is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z' or >= (byte)'0' and <= (byte)'9')
            {
                sb.Append((char)b);
            }
            else
            {
                sb.Append('_').Append(b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        if (itemId.Length == 0)
        {
            sb.Append('_');
        }
        return sb.ToString();
    }

    /// <summary>A file:// URI for an absolute local path (percent-encoded as RFC 8089 wants).</summary>
    public static string FileUri(string path)
    {
        var sb = new StringBuilder("file://");
        foreach (var b in Encoding.UTF8.GetBytes(path.Replace('\\', '/')))
        {
            var c = (char)b;
            if (b < 0x80 && (char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or '.' or '~' or '!' or '$' or '&' or '\'' or '(' or ')' or '*' or '+' or ',' or ';' or '=' or ':' or '@'))
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('%').Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Metadata for <paramref name="item"/>. Movie: title, directors as artist. Episode: episode
    /// title, show as artist, season as album. Track: title, artist, album. Clip: title, its game /
    /// subfolder (or the folder's name) as artist. A file opened from the command line: its name.
    /// </summary>
    /// <param name="duration">The player's length (seconds), which wins over the library's.</param>
    /// <param name="artPath">A picture on disk (see <see cref="Desktop.ArtCache.PathOf"/>), or null.</param>
    /// <param name="find">Looks up an item by id (a track's album).</param>
    public static MprisTrack For(MediaItem item, double? duration = null, string? artPath = null, Func<string, MediaItem?>? find = null)
    {
        var length = (duration is > 0 ? duration : item.Duration is > 0 ? item.Duration : null) is { } d ? (long)Math.Round(d * 1_000_000) : (long?)null;
        string? artist = null, album = null;
        switch (item.Kind)
        {
            case MediaKind.Movie:
                artist = item.Directors.Count > 0 ? string.Join(", ", item.Directors) : null;
                break;
            case MediaKind.Episode:
                artist = item.ParentTitle;
                album = item.SeasonTitle ?? (item.Season is { } s ? (s == 0 ? "Specials" : $"Season {s}") : null);
                break;
            case MediaKind.Track:
                artist = item.ParentTitle ?? item.Subtitle;
                album = item.ParentId is { } pid ? find?.Invoke(pid)?.Title : null;
                album ??= item.SourceId == "file" ? item.Subtitle : null;  // an opened file: its folder stands in
                if (artist == album)
                {
                    artist = null;
                }
                break;
            case MediaKind.Clip:
                artist = item.ParentTitle ?? item.SourceName;
                break;
        }
        return new MprisTrack(TrackIdFor(item.Id), length, item.Title, artist is { Length: > 0 } ? artist : null, album is { Length: > 0 } ? album : null,
            UrlFor(item), artPath is { Length: > 0 } ? FileUri(artPath) : null);
    }

    /// <summary>xesam:url: file:// for local files, an http(s) URL someone opened as is, else the item's lightcone:// URI.</summary>
    public static string UrlFor(MediaItem item)
    {
        var play = item.PlayUrl;
        if (play != null && Path.IsPathRooted(play) && !play.Contains("://", StringComparison.Ordinal))
        {
            return FileUri(play);
        }
        if (play != null && item.SourceId == "file" && OpenArgs.IsUrl(play))
        {
            return play;  // typed on the command line: the person's own URL
        }
        return ItemUri.For(item.Id);
    }
}
