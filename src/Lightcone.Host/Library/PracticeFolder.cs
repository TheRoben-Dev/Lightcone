using System.Text;

namespace Lightcone.Host.Library;

/// <summary>
/// A small folder of sample files to try folder sources with when there are no videos on this
/// device: a "Movies" folder and a "TV Shows" folder laid out the way real libraries are, each
/// file a few seconds of moving colour bars. The files are raw YUV4MPEG (.y4m), which needs no
/// encoder to write and plays in the bundled mpv like any other video. About 25 MB in all.
/// </summary>
public static class PracticeFolder
{
    private const int W = 256, H = 144, Fps = 12, Seconds = 3;

    /// <summary>Paths (inside the practice folder) and the hue of each sample.</summary>
    private static readonly (string Path, int Hue)[] Files =
    [
        ("Movies/Glass Harbor (2021)/Glass Harbor (2021).y4m", 200),
        ("Movies/Paper Moons (2023)/Paper.Moons.2023.1080p.y4m", 40),
        ("Movies/Night Ferry 2019.y4m", 260),
        ("Movies/The Long Signal (2017).y4m", 120),
        ("TV Shows/Lantern Street (2022)/Season 1/Lantern Street S01E01 - Pilot.y4m", 15),
        ("TV Shows/Lantern Street (2022)/Season 1/Lantern Street S01E02 - Lamplighters.y4m", 25),
        ("TV Shows/Lantern Street (2022)/Season 1/Lantern Street S01E03 - Night Market.y4m", 35),
        ("TV Shows/Lantern Street (2022)/Season 2/Lantern Street S02E01 - New Bulbs.y4m", 45),
        ("TV Shows/Lantern Street (2022)/Season 2/Lantern Street S02E02 - Fuse.y4m", 55),
        ("TV Shows/Quiet Signal/Quiet Signal - 1x01 - First Contact.y4m", 300),
        ("TV Shows/Quiet Signal/Quiet Signal - 1x02 - Static.y4m", 310),
        ("TV Shows/Quiet Signal/Specials/Quiet Signal S00E01 - Making Of.y4m", 320),
    ];

    /// <summary>Makes the practice folder (again, if files were deleted). Returns its "Movies" and "TV Shows" folders.</summary>
    public static (string Movies, string Shows) Create(string root)
    {
        foreach (var (path, hue) in Files)
        {
            var file = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(file))
            {
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var tmp = file + ".part";
            using (var s = File.Create(tmp))
            {
                Write(s, hue);
            }
            File.Move(tmp, file, overwrite: true);
        }
        return (Path.Combine(root, "Movies"), Path.Combine(root, "TV Shows"));
    }

    /// <summary>One sample clip: a coloured field with a bright bar sweeping across it.</summary>
    private static void Write(Stream s, int hue)
    {
        s.Write(Encoding.ASCII.GetBytes($"YUV4MPEG2 W{W} H{H} F{Fps}:1 Ip A1:1 C420jpeg\n"));
        var (y0, u0, v0) = Yuv(hue, 0.55, 0.45);
        var (y1, u1, v1) = Yuv(hue, 0.9, 0.95);
        var frame = Encoding.ASCII.GetBytes("FRAME\n");
        var luma = new byte[W * H];
        var cu = new byte[W * H / 4];
        var cv = new byte[W * H / 4];
        var frames = Fps * Seconds;
        for (var f = 0; f < frames; f++)
        {
            var bar = (int)((double)f / frames * (W + 40)) - 40;
            for (var y = 0; y < H; y++)
            {
                for (var x = 0; x < W; x++)
                {
                    var on = x >= bar && x < bar + 40;
                    // A soft vertical gradient, so it reads as a picture rather than a flat block.
                    var shade = (byte)Math.Clamp((on ? y1 : y0) - y / 6, 16, 235);
                    luma[y * W + x] = shade;
                }
            }
            for (var y = 0; y < H / 2; y++)
            {
                for (var x = 0; x < W / 2; x++)
                {
                    var on = x * 2 >= bar && x * 2 < bar + 40;
                    cu[y * (W / 2) + x] = on ? u1 : u0;
                    cv[y * (W / 2) + x] = on ? v1 : v0;
                }
            }
            s.Write(frame);
            s.Write(luma);
            s.Write(cu);
            s.Write(cv);
        }
    }

    /// <summary>A hue (degrees) at a saturation and value, as full-range BT.601 Y, Cb, Cr.</summary>
    private static (byte Y, byte U, byte V) Yuv(int hue, double sat, double val)
    {
        var c = val * sat;
        var hp = hue % 360 / 60.0;
        var x = c * (1 - Math.Abs(hp % 2 - 1));
        var (r, g, b) = hp switch
        {
            < 1 => (c, x, 0.0),
            < 2 => (x, c, 0.0),
            < 3 => (0.0, c, x),
            < 4 => (0.0, x, c),
            < 5 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        var m = val - c;
        (r, g, b) = ((r + m) * 255, (g + m) * 255, (b + m) * 255);
        var yy = 0.299 * r + 0.587 * g + 0.114 * b;
        var uu = 128 - 0.168736 * r - 0.331264 * g + 0.5 * b;
        var vv = 128 + 0.5 * r - 0.418688 * g - 0.081312 * b;
        return ((byte)Math.Clamp(yy, 0, 255), (byte)Math.Clamp(uu, 0, 255), (byte)Math.Clamp(vv, 0, 255));
    }
}
