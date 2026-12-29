using System.Globalization;
using System.Text;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>
/// How text subtitles look in the browser (the desktop's SubtitleLook, written into the .ass file the
/// renderer reads) and when they show. Subtitles that were plain text take the whole look; styled
/// .ass ones keep their own and only follow the size.
/// </summary>
public static class SubtitleStyling
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <param name="styled">The track was .ass / .ssa in the file, with a look of its own.</param>
    /// <param name="shift">Seconds to move every line by (negative: earlier). Lines that end before 0 are dropped.</param>
    public static string Apply(string ass, AppSettings s, bool styled, double shift = 0)
    {
        var scale = Math.Clamp(s.SubtitleScale, 50, 200) / 100.0;
        var sb = new StringBuilder(ass.Length + 256);
        string[] format = [];
        double playResY = 288;
        foreach (var raw in ass.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("PlayResY:", StringComparison.OrdinalIgnoreCase) && double.TryParse(line[9..].Trim(), NumberStyles.Float, Inv, out var y) && y > 0)
            {
                playResY = y;
            }
            else if (line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase) && line.Contains("Fontsize", StringComparison.OrdinalIgnoreCase))
            {
                format = line[7..].Split(',').Select(f => f.Trim()).ToArray();
            }
            else if (line.StartsWith("Style:", StringComparison.OrdinalIgnoreCase) && format.Length > 0)
            {
                line = Style(line, format, s, styled, scale, playResY);
            }
            else if (shift != 0 && line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase))
            {
                if (Shift(line, shift) is not { } moved)
                {
                    continue;
                }
                line = moved;
            }
            sb.Append(line).Append('\n');
        }
        return sb.ToString();
    }

    private static string Style(string line, string[] format, AppSettings s, bool styled, double scale, double playResY)
    {
        var v = line[6..].Split(',');
        if (v.Length != format.Length)
        {
            return line;
        }
        void Set(string name, string value)
        {
            var i = Array.FindIndex(format, f => f.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (i >= 0)
            {
                v[i] = value;
            }
        }
        var size = Array.FindIndex(format, f => f.Equals("Fontsize", StringComparison.OrdinalIgnoreCase));
        if (styled)
        {
            if (size >= 0 && double.TryParse(v[size], NumberStyles.Float, Inv, out var own))
            {
                v[size] = Num(own * scale);
            }
            return "Style:" + string.Join(',', v);
        }
        // The desktop's sizes are for a 720 line picture: 46 px text, 2.2 px outline, 0.8 px shadow.
        var unit = playResY / 720;
        Set("Fontsize", Num(46 * unit * scale));
        Set("PrimaryColour", s.SubtitleColor switch { "yellow" => "&H004DE1FF", "cyan" => "&H00FFE87F", "green" => "&H008CF08C", _ => "&H00FFFFFF" });
        Set("Bold", s.SubtitleBold ? "-1" : "0");
        // 100 sits at the bottom edge's usual margin; lower numbers lift the line by that share of the height.
        Set("MarginV", Num(Math.Round(playResY * (0.035 + (100 - Math.Clamp(s.SubtitlePosition, 50, 100)) / 100.0))));
        switch (s.SubtitleStyle)
        {
            case "box":
                Set("BorderStyle", "3");
                Set("OutlineColour", "&H50000000");
                Set("BackColour", "&H50000000");
                Set("Outline", Num(6 * unit));
                Set("Shadow", "0");
                break;
            case "shadow":
                Set("BorderStyle", "1");
                Set("OutlineColour", "&H40000000");
                Set("BackColour", "&H40000000");
                Set("Outline", Num(0.8 * unit));
                Set("Shadow", Num(2.5 * unit));
                break;
            default:
                Set("BorderStyle", "1");
                Set("OutlineColour", "&H00000000");
                Set("BackColour", "&H80000000");
                Set("Outline", Num(2.2 * unit));
                Set("Shadow", Num(0.8 * unit));
                break;
        }
        return "Style:" + string.Join(',', v);
    }

    private static string? Shift(string line, double by)
    {
        // Dialogue: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
        var p = line.Split(',', 4);
        if (p.Length < 4 || Time(p[1]) is not { } a || Time(p[2]) is not { } b)
        {
            return line;
        }
        return b + by <= 0 ? null : $"{p[0]},{Stamp(Math.Max(0, a + by))},{Stamp(b + by)},{p[3]}";
    }

    private static double? Time(string s)
    {
        var p = s.Trim().Split(':');
        return p.Length == 3 && int.TryParse(p[0], out var h) && int.TryParse(p[1], out var m) && double.TryParse(p[2], NumberStyles.Float, Inv, out var sec)
            ? h * 3600 + m * 60 + sec : null;
    }

    private static string Stamp(double t)
    {
        var cs = (long)Math.Round(t * 100);
        return string.Create(Inv, $"{cs / 360000}:{cs / 6000 % 60:00}:{cs / 100 % 60:00}.{cs % 100:00}");
    }

    private static string Num(double v) => v.ToString("0.##", Inv);
}
