using Lightcone.Web;
using Xunit;

public class StreamsTests
{
    private static ProbeInfo Probe(string container, params AudioTrack[] audio) =>
        new(container, 6000, "hevc", 3840, 2160, true, false, audio, []);

    private static readonly AudioTrack Ac3 = new(1, "ac3", 6, "eng", null, true);
    private static readonly AudioTrack Dts = new(2, "dts", 6, "eng", null, false);
    private static readonly AudioTrack Aac = new(3, "aac", 2, "swe", null, false);

    [Fact]
    public void Browsers_keep_their_rules()
    {
        var safari = new DeviceCaps(Hevc: true, Ac3: true);
        const string mp4 = "mov,mp4,m4a,3gp,3g2,mj2";
        Assert.Equal("video/mp4", Streams.DirectOk(Probe(mp4, Ac3), Ac3, safari));
        Assert.Null(Streams.DirectOk(Probe("matroska,webm", Ac3), Ac3, safari));
        // A file with several tracks needs a remux to be sure which one is heard, the default one too.
        Assert.Null(Streams.DirectOk(Probe(mp4, Ac3, Aac), Aac, safari));
        var portuguese = new AudioTrack(1, "aac", 2, "por", null, true);
        var english = new AudioTrack(2, "aac", 2, "eng", null, true);
        var film = Probe(mp4, portuguese, english);
        Assert.Same(english, Streams.PickAudio(film, null, ["en"]));
        Assert.Null(Streams.DirectOk(film, english, safari));
    }

    [Fact]
    public void Native_players_direct_play_mkv_and_switch_tracks()
    {
        var tv = new DeviceCaps(Hevc: true, Ac3: true, Eac3: true, Mkv: true, Tracks: true);
        Assert.Equal("video/x-matroska", Streams.DirectOk(Probe("matroska,webm", Ac3, Aac), Aac, tv));
        Assert.Equal("video/webm", Streams.DirectOk(Probe("webm", Aac), Aac, tv));
        // DTS without passthrough still needs its audio converted.
        Assert.Null(Streams.DirectOk(Probe("matroska,webm", Dts), Dts, tv));
        Assert.Equal("video/x-matroska", Streams.DirectOk(Probe("matroska,webm", Dts), Dts, tv with { Dts = true }));
        Assert.Null(Streams.DirectOk(Probe("avi", Aac), Aac, tv));
    }
}
