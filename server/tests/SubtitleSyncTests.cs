using Lightcone.Web;
using Xunit;

public class SubtitleSyncTests
{
    private const double Pal = 25 / (24000 / 1001.0);

    /// <summary>A two hour film: lines at random moments, and sound with voices on them plus music and bangs elsewhere.</summary>
    private static (List<(double From, double To)> Lines, List<SubtitleSync.Sound> Sound) Film(int seed)
    {
        var r = new Random(seed);
        var lines = new List<(double, double)>();
        for (var t = 30.0; t < 7100; t += 1.5 + r.NextDouble() * 12)
        {
            lines.Add((t, t += 1 + r.NextDouble() * 3));
        }
        var noise = new Random(seed + 1);
        var sound = SubtitleSync.Pick(lines, 7200).Select(w =>
        {
            var level = new float[(int)(w.Length / SubtitleSync.Step)];
            var loud = false;
            for (var i = 0; i < level.Length; i++)
            {
                var t = w.Start + i * SubtitleSync.Step;
                loud = noise.NextDouble() < 0.02 ? !loud : loud;
                var talk = lines.Any(l => t >= l.Item1 && t < l.Item2) && noise.NextDouble() < 0.7;
                level[i] = (float)Math.Min(20, (talk ? 9 : 0) + (loud ? 8 : 0) + noise.NextDouble() * 6);
            }
            return new SubtitleSync.Sound(w.Start, level);
        }).ToList();
        return (lines, sound);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-0.8, 1)]
    [InlineData(47.3, 1)]
    [InlineData(-3, Pal)]
    [InlineData(6, 24 / 25.0)]
    public void Finds_the_shift_and_the_frame_rate(double offset, double ratio)
    {
        var (lines, sound) = Film(7);
        // What a file for another release has: its line at t belongs at t * ratio + offset.
        var file = lines.Select(l => ((l.From - offset) / ratio, (l.To - offset) / ratio)).ToList();
        var found = SubtitleSync.Match(file, sound);
        Assert.NotNull(found);
        Assert.Equal(ratio, found.Ratio, 6);
        Assert.InRange(found.Offset, offset - 0.15, offset + 0.15);
    }

    [Fact]
    public void Another_films_lines_are_refused()
    {
        for (var seed = 20; seed < 26; seed++)
        {
            Assert.Null(SubtitleSync.Match(Film(seed).Lines, Film(7).Sound));
        }
    }

    [Fact]
    public void Music_and_sound_descriptions_are_not_speech()
    {
        const string ass = "Dialogue: 0,0:00:01.00,0:00:03.00,Default,,0,0,0,,[door slams]\n"
            + "Dialogue: 0,0:00:04.00,0:00:06.00,Default,,0,0,0,,♪ la la ♪\n"
            + "Dialogue: 0,0:00:07.00,0:00:09.50,Default,,0,0,0,,{\\i1}(whispering) Come here{\\i0}\n";
        Assert.Equal([(7.0, 9.5)], SubtitleSync.Cues(ass));
    }

    [Fact]
    public void Retiming_moves_every_line()
    {
        const string ass = "[Events]\nDialogue: 0,0:01:40.00,0:01:42.00,Default,,0,0,0,,Hi, there\nDialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,Gone\n";
        var moved = SubtitleStyling.Retime(ass, 1.1, -10);
        Assert.Contains("0,0:01:40.00,0:01:42.20,Default,,0,0,0,,Hi, there", moved);
        Assert.DoesNotContain("Gone", moved);
        Assert.Equal(ass, SubtitleStyling.Retime(ass, 1, 0));
    }

    [Fact]
    public void A_remux_notes_where_its_picture_starts()
    {
        Assert.Equal(-7.639, Streams.FirstPacket(["#software: Lavf60", "#tb 0: 1/1000", "#sar 0: 1/1", "0,      -7722,      -7639,       41,       62, 0x29e61a4b"])!.Value, 3);
        Assert.Null(Streams.FirstPacket(["#tb 0: 1/1000"]));
        var probe = new ProbeInfo("matroska,webm", 6000, "h264", 1920, 1080, false, false, [], []);
        Assert.Contains("framecrc", Streams.FfmpegArgs("http://x/a.mkv", null, 63.7, probe, null, new DeviceCaps(), true, "/tmp"));
        // From the beginning, or converted (which starts exactly where asked), there is nothing to note.
        Assert.DoesNotContain("framecrc", Streams.FfmpegArgs("http://x/a.mkv", null, 0, probe, null, new DeviceCaps(), true, "/tmp"));
        Assert.DoesNotContain("framecrc", Streams.FfmpegArgs("http://x/a.mkv", null, 63.7, probe, null, new DeviceCaps(), false, "/tmp"));
    }

    [Fact]
    public void Found_subtitles_and_syncs_are_kept_with_the_title()
    {
        var dir = Directory.CreateTempSubdirectory("lc-subs").FullName;
        try
        {
            var made = Path.Combine(dir, "x");
            File.WriteAllText(made, "a");
            Assert.Equal(1000, new SubtitleStore(dir).Add("film", made, "en", "One").Index);
            File.WriteAllText(made, "b");
            Assert.Equal(1001, new SubtitleStore(dir).Add("film", made, "en", "Two").Index);
            new SubtitleStore(dir).SetSync("film", 1001, new SubtitleStore.Sync(1.2, 1, 7200));
            var again = new SubtitleStore(dir);
            Assert.Equal("b", File.ReadAllText(again.FileOf("film", 1001)));
            Assert.Equal(2, again.Of("film").Found.Count);
            Assert.Equal(1.2, again.SyncOf("film", 1001, 7200.4)!.Offset);
            Assert.Null(again.SyncOf("film", 1001, 7300));  // another cut
            Assert.Empty(again.Of("other").Found);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
