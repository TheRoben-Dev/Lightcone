using System.Globalization;

namespace Lightcone.Web;

/// <summary>
/// HLS playlists that put a WebVTT subtitle next to a stream. Over AirPlay the TV draws the picture, so
/// subtitles drawn on the page don't reach it; ones inside the stream do.
/// </summary>
internal static class TvPlaylist
{
    public static string Master(SubtitleTrack track, double shift)
    {
        var name = (track.Title ?? track.Language?.ToUpperInvariant() ?? "Subtitles").Replace('"', '\'').Replace('\n', ' ').Replace('\r', ' ');
        var lang = track.Language is { Length: > 0 } l && l.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? $",LANGUAGE=\"{l}\"" : "";
        return "#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-INDEPENDENT-SEGMENTS\n"
            + $"#EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID=\"subs\",NAME=\"{name}\"{lang},DEFAULT=YES,AUTOSELECT=YES,FORCED=NO,URI=\"sub-{track.Index}.m3u8?shift={Num(shift)}\"\n"
            + "#EXT-X-STREAM-INF:BANDWIDTH=20000000,SUBTITLES=\"subs\"\nindex.m3u8\n";
    }

    /// <summary>The whole subtitle as one segment as long as the film.</summary>
    public static string Subtitle(int index, double shift, double duration) =>
        $"#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-TARGETDURATION:{Math.Ceiling(Math.Max(1, duration)).ToString(CultureInfo.InvariantCulture)}\n#EXT-X-MEDIA-SEQUENCE:0\n#EXT-X-PLAYLIST-TYPE:VOD\n"
        + $"#EXTINF:{Num(Math.Max(1, duration))},\nsub-{index}.vtt?hls=1&shift={Num(shift)}\n#EXT-X-ENDLIST\n";

    private static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}
