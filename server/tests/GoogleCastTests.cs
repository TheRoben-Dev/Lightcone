using System.Net;
using Lightcone.Core;
using Lightcone.Host;
using Lightcone.Host.Lights;
using Lightcone.Web;
using Xunit;

public class GoogleCastTests
{
    [Fact]
    public void Messages_survive_the_wire()
    {
        // Long enough for a length of more than one byte, with letters outside ASCII.
        var m = new CastMessage("sender-1", "receiver-0", CastChannel.Media, "{\"title\":\"" + new string('å', 300) + "\"}");
        var wire = CastChannel.Encode(m);
        Assert.Equal(wire.Length - 4, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(wire));
        Assert.Equal(m, CastChannel.Decode(wire.AsSpan(4)));
    }

    [Fact]
    public void Only_screens_are_listed()
    {
        MdnsService S(string name, string ca) => new(name, "192.168.1.9", 8009) { Text = new Dictionary<string, string> { ["fn"] = name, ["md"] = "x", ["id"] = name, ["ca"] = ca } };
        Assert.Equal(["TV"], GoogleCast.Read([S("TV", "463365"), S("Speaker", "198660")]).Select(d => d.Name));
    }

    [Theory]
    [InlineData("Chromecast", false, 1088)]
    [InlineData("Google Nest Hub", false, 1088)]
    [InlineData("Chromecast Ultra", true, 0)]
    [InlineData("Google TV Streamer", true, 0)]
    public void Old_models_get_H264(string model, bool hevc, int max)
    {
        var caps = GoogleCast.CapsOf(model);
        Assert.Equal(hevc, caps.Hevc);
        Assert.Equal(max, caps.MaxH264Height);
    }

    [Fact]
    public void Home_addresses_leave_out_Tailscale_and_the_internet()
    {
        Assert.True(GoogleCast.IsHome(IPAddress.Parse("192.168.0.111")));
        Assert.False(GoogleCast.IsHome(IPAddress.Parse("100.101.102.103")));
        Assert.False(GoogleCast.IsHome(IPAddress.Parse("8.8.8.8")));
        Assert.True(GoogleCast.SameNetwork(IPAddress.Parse("192.168.0.111"), IPAddress.Parse("192.168.0.9"), 24));
        Assert.False(GoogleCast.SameNetwork(IPAddress.Parse("172.17.0.1"), IPAddress.Parse("192.168.0.9"), 16));
    }

    [Fact]
    public void Ass_becomes_WebVTT_on_the_streams_clock()
    {
        const string ass = "[Events]\nDialogue: 0,0:00:03.00,0:00:04.00,Default,,0,0,0,,Gone\n"
            + "Dialogue: 0,0:01:05.50,0:01:07.00,Default,,0,0,0,,{\\i1}Tom & Jerry,{\\i0}\\Nhello\nDialogue: 0,0:01:06.00,0:01:07.00,Default,,0,0,0,,{\\p1}m 0 0 l 9 9{\\p0}\n";
        Assert.Equal("WEBVTT\n\n00:00:05.500 --> 00:00:07.000\nTom &amp; Jerry,\nhello\n\n", SubtitleStyling.ToVtt(ass, new AppSettings(), -60));
    }
}
