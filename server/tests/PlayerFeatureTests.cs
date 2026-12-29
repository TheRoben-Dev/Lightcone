using System.Text.Json;
using Lightcone.Core;
using Lightcone.Host;
using Lightcone.Web;
using Xunit;

public class PlayerFeatureTests
{
    private const string Ass = """
        [Script Info]
        PlayResX: 384
        PlayResY: 288
        [V4+ Styles]
        Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
        Style: Default,Arial,20,&H00ABCDEF,&Hffffff,&H0,&H0,0,0,0,0,100,100,0,0,1,1,0,2,10,10,10,1
        [Events]
        Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
        Dialogue: 0,0:00:01.00,0:00:03.50,Default,,0,0,0,,Gone, long gone
        Dialogue: 0,0:01:00.00,0:01:02.00,Default,,0,0,0,,Hello, there
        """;

    [Fact]
    public void Plain_subtitles_take_the_chosen_look()
    {
        var s = SubtitleStyling.Apply(Ass, new AppSettings { SubtitleColor = "yellow", SubtitleScale = 200, SubtitleBold = true }, styled: false);
        Assert.Contains("&H004DE1FF", s);
        Assert.Contains(",36.8,", s);
        Assert.Contains("Hello, there", s);
        Assert.DoesNotContain("&H00ABCDEF", s);
    }

    [Fact]
    public void Styled_subtitles_keep_their_look_and_only_scale()
    {
        var s = SubtitleStyling.Apply(Ass, new AppSettings { SubtitleColor = "yellow", SubtitleScale = 150 }, styled: true);
        Assert.Contains("Arial,30,&H00ABCDEF", s);
    }

    [Fact]
    public void Shifting_moves_lines_and_drops_the_ones_before_the_start()
    {
        var s = SubtitleStyling.Apply(Ass, new AppSettings(), styled: true, shift: -30);
        Assert.Contains("0:00:30.00,0:00:32.00", s);
        Assert.DoesNotContain("long gone", s);
        Assert.Contains("0:01:00.50,0:01:02.50", SubtitleStyling.Apply(Ass, new AppSettings(), styled: true, shift: 0.5));
    }

    [Fact]
    public void Audio_delay_joins_the_other_filters()
    {
        Assert.Equal("x", Streams.WithDelay("x", 0));
        Assert.Equal("adelay=250:all=1", Streams.WithDelay("", 0.25));
        Assert.Equal("x,atrim=start=0.1,asetpts=PTS-0.1/TB", Streams.WithDelay("x", -0.1));
    }

    [Fact]
    public void Chapters_lose_generic_names_and_a_single_one_is_nothing()
    {
        static JsonElement J(string s) => JsonDocument.Parse(s).RootElement;
        var c = Streams.ParseChapters(J("""{"chapters":[{"start_time":"120.5","tags":{"title":"Reel two"}},{"start_time":"0.0","tags":{"title":"Chapter 01"}},{"start_time":"300"}]}"""));
        Assert.Equal([0, 120.5, 300], c.Select(x => x.Start));
        Assert.Equal([null, "Reel two", null], c.Select(x => x.Title));
        Assert.Empty(Streams.ParseChapters(J("""{"chapters":[{"start_time":"0"}]}""")));
        Assert.Empty(Streams.ParseChapters(J("{}")));
    }
}
