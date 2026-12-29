using System.Text.Json;
using Lightcone.Web;
using Xunit;

public class StatsTests
{
    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static readonly Account Robin = new() { Id = "acc1", Username = "robin", DisplayName = "Robin", JellyfinUserId = "jfu1" };

    private static Stats.Lookup Lookup(params PairedDevice[] devices) => new(
        new Dictionary<string, Account> { ["jfu1"] = Robin },
        devices.ToDictionary(d => d.Id),
        new Dictionary<string, string> { ["companion-dev-1"] = "acc1" });

    private const string EpisodeTranscode = """
    {
      "Id": "s1", "UserId": "jfu1", "UserName": "robin", "Client": "Lightcone", "DeviceName": "Steam Deck", "DeviceId": "lc-app-dev42",
      "ApplicationVersion": "1", "RemoteEndPoint": "192.168.1.20", "LastPlaybackCheckIn": "2026-12-06T12:00:00.0000000Z",
      "PlayState": { "PositionTicks": 6000000000, "IsPaused": false, "PlayMethod": "Transcode", "AudioStreamIndex": 2 },
      "NowPlayingItem": {
        "Id": "item9", "Name": "Pilot", "Type": "Episode", "SeriesName": "Severance", "ParentIndexNumber": 1, "IndexNumber": 1,
        "ProductionYear": 2022, "RunTimeTicks": 36000000000, "Container": "mkv",
        "MediaStreams": [
          { "Type": "Video", "Codec": "hevc", "Width": 3840, "Height": 1600, "BitRate": 20000000, "VideoRange": "HDR", "Index": 0 },
          { "Type": "Audio", "Codec": "eac3", "Channels": 6, "BitRate": 640000, "Index": 1, "IsDefault": true },
          { "Type": "Audio", "Codec": "aac", "Channels": 2, "BitRate": 192000, "Index": 2 }
        ]
      },
      "TranscodingInfo": {
        "IsVideoDirect": false, "IsAudioDirect": true, "VideoCodec": "h264", "AudioCodec": "aac", "Container": "ts",
        "Bitrate": 8000000, "Framerate": 23.976, "CompletionPercentage": 12.5, "Width": 1920, "Height": 800,
        "HardwareAccelerationType": "qsv", "TranscodeReasons": ["VideoCodecNotSupported", "ContainerBitrateExceedsLimit"]
      }
    }
    """;

    [Fact]
    public void Jellyfin_session_becomes_a_rich_now_playing_row()
    {
        var s = Stats.FromJellyfin(J(EpisodeTranscode), Lookup(new PairedDevice("dev42", "Living room Deck", "h", DateTime.UtcNow, DateTime.UtcNow, "acc1", "app")))!;
        Assert.Equal("Robin", s.User.Name);
        Assert.Equal("acc1", s.User.Id);
        Assert.Equal("Living room Deck", s.Device.Name);
        Assert.Equal("app", s.Device.Kind);
        Assert.Equal("episode", s.Item.Type);
        Assert.Equal("Severance · S01E01 · Pilot", s.Item.Display);
        Assert.Equal(600, s.PositionSec);
        Assert.Equal(3600, s.DurationSec);
        Assert.Equal(16.7, s.Progress);
        Assert.Equal("playing", s.State);
        Assert.Equal("transcode", s.PlayMethod);
        Assert.NotNull(s.Transcode);
        Assert.Equal("qsv", s.Transcode!.Hardware);
        Assert.False(s.Transcode.VideoDirect);
        Assert.Equal(["VideoCodecNotSupported", "ContainerBitrateExceedsLimit"], s.Transcode.Reasons);
        Assert.Equal(8000, s.BitrateKbps);
        Assert.Equal("4K", s.Media.Resolution);
        Assert.True(s.Media.Hdr);
        Assert.Equal("aac", s.Media.AudioCodec); // the audio track being played, not the default one
    }

    [Fact]
    public void Idle_sessions_are_skipped_and_direct_play_has_no_transcode()
    {
        Assert.Null(Stats.FromJellyfin(J("""{ "Id": "x", "UserId": "jfu1", "DeviceName": "TV" }"""), Lookup()));
        var s = Stats.FromJellyfin(J("""
        { "Id": "x", "UserName": "guest", "DeviceName": "TV", "Client": "Jellyfin Android TV",
          "PlayState": { "PositionTicks": 0, "IsPaused": true, "PlayMethod": "DirectPlay" },
          "NowPlayingItem": { "Id": "m1", "Name": "Arrival", "Type": "Movie", "ProductionYear": 2016,
            "MediaStreams": [ { "Type": "Video", "Codec": "h264", "Width": 1920, "Height": 1080, "BitRate": 9000000 } ] } }
        """), Lookup())!;
        Assert.Equal("guest", s.User.Name);
        Assert.Null(s.User.Id);
        Assert.Equal("other", s.Device.Kind);
        Assert.Equal("paused", s.State);
        Assert.Equal("directplay", s.PlayMethod);
        Assert.Null(s.Transcode);
        Assert.Equal("Arrival (2016)", s.Item.Display);
        Assert.Equal("1080p", s.Media.Resolution);
        Assert.Equal(9000, s.BitrateKbps);
    }

    [Fact]
    public void Companion_streams_report_how_they_are_delivered()
    {
        Streams.Session S(string mode, bool v, bool a) => new()
        {
            Id = "st", Device = "d", ItemId = "jellyfin:srv:item9", Mode = mode, Dir = "/tmp", Input = "x", VideoDirect = v, AudioDirect = a, Reason = "why",
        };
        Assert.Equal(("directplay", (StatsTranscode?)null), Stats.Delivery(S("direct", true, true), "qsv", null));

        var (m, t) = Stats.Delivery(S("remux", true, false), "qsv", null);
        Assert.Equal("directstream", m);
        Assert.NotNull(t);
        Assert.True(t!.VideoDirect);
        Assert.False(t.AudioDirect);
        Assert.Equal("lightcone", t.By);
        Assert.Null(t.Hardware);
        Assert.Equal(["AudioCodecNotSupported"], t.Reasons);

        Assert.Equal(("directstream", (StatsTranscode?)null), Stats.Delivery(S("remux", true, true), "qsv", null));
        Assert.Equal("transcode", Stats.Delivery(S("transcode", false, false), "none", null).Method);

        var (m2, t2) = Stats.Delivery(S("server", false, false), "vaapi", null);
        Assert.Equal("transcode", m2);
        Assert.Equal("jellyfin", t2!.By);
        Assert.Equal("vaapi", t2.Hardware);
        Assert.Equal("item9", Stats.JellyfinKey("jellyfin:srv:item9"));
        Assert.Null(Stats.JellyfinKey("plex:abc:1"));
    }

    [Fact]
    public void Merge_keeps_every_jellyfin_session_and_totals_add_up()
    {
        var sessions = J($"[{EpisodeTranscode}, {{ \"Id\": \"idle\", \"UserId\": \"jfu1\" }}]");
        var list = Stats.Merge(sessions, [], Lookup(), "qsv");
        Assert.Single(list);
        var t = Stats.Totals(list);
        Assert.Equal(1, t.Active);
        Assert.Equal(1, t.Transcode);
        Assert.Equal(1, t.HwTranscode);
        Assert.Equal(8000, t.BandwidthKbps);
        Assert.Equal(1, t.Users);
        Assert.Empty(Stats.Merge(default, [], Lookup(), "none"));
    }

    [Fact]
    public void Plays_come_from_the_activity_log_with_titles()
    {
        var entries = J("""
        [ { "Id": 1, "Name": "robin is playing Arrival on Lightcone - Steam Deck", "Type": "VideoPlayback", "Date": "2026-12-06T11:00:00Z", "UserId": "jfu1", "ItemId": "m1" },
          { "Id": 2, "Name": "robin has signed in", "Type": "AuthenticationSucceeded", "Date": "2026-12-06T10:59:00Z", "UserId": "jfu1" } ]
        """).EnumerateArray().ToList();
        var items = new Dictionary<string, JsonElement> { ["m1"] = J("""{ "Id": "m1", "Name": "Arrival", "Type": "Movie", "ProductionYear": 2016 }""") };
        var plays = Stats.Plays(entries, items, Lookup());
        var p = Assert.Single(plays);
        Assert.Equal("Robin", p.User!.Name);
        Assert.Equal("Arrival (2016)", p.Item!.Display);
        Assert.Equal("Lightcone - Steam Deck", p.Device);
    }

    [Theory]
    [InlineData(3840, 2160, "4K")]
    [InlineData(3840, 1600, "4K")]
    [InlineData(1920, 800, "1080p")]
    [InlineData(1280, 720, "720p")]
    [InlineData(720, 576, "576p")]
    [InlineData(720, 480, "480p")]
    [InlineData(320, 240, "SD")]
    public void Resolutions(int w, int h, string label) => Assert.Equal(label, Stats.Resolution(w, h));

    [Fact]
    public void Stats_paths_are_admin_only_for_devices()
    {
        Assert.True(Stats.IsStatsPath("/api/stats"));
        Assert.True(Stats.IsStatsPath("/api/stats/sessions"));
        Assert.False(Stats.IsStatsPath("/api/statsx"));
        Assert.True(ServerContext.IsAdminPath("/api/stats/activity", "GET"));
        Assert.True(ServerContext.IsAdminPath("/api/admin/monitor-tokens", "POST"));
    }

    [Fact]
    public void Monitor_tokens_are_stored_hashed_and_can_be_revoked()
    {
        var dir = Directory.CreateTempSubdirectory("lc-monitor");
        try
        {
            var file = Path.Combine(dir.FullName, "monitor-tokens.json");
            var store = new MonitorTokens(file);
            var secret = store.Create("Nightgrid", "Robin", out var key);
            Assert.StartsWith("lcm_", secret);
            Assert.StartsWith(key.Prefix, secret);
            Assert.DoesNotContain(secret, File.ReadAllText(file));

            var again = new MonitorTokens(file);
            var found = again.Check(secret, "10.0.0.5");
            Assert.NotNull(found);
            Assert.Equal("Nightgrid", found!.Name);
            Assert.Equal("10.0.0.5", found.LastAddress);
            Assert.Null(again.Check(secret + "x"));
            Assert.Null(again.Check("not-a-monitor-token"));
            Assert.Null(again.Check(null));

            Assert.True(again.Revoke(key.Id));
            Assert.Null(again.Check(secret));
            Assert.False(again.Revoke(key.Id));
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
