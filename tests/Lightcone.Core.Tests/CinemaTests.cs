using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Lightcone.Host;
using Lightcone.Host.Cinema;
using Lightcone.Host.Library;
using Lightcone.Host.Lights;
using Xunit;

namespace Lightcone.Core.Tests;

/// <summary>0.12 "Cinema night": room lights (Hue, Home Assistant, Nanoleaf, LAN protocols), ticket stubs, festivals, Usher's pick, credits.</summary>
public class CinemaTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lightcone-cinema-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private MediaLibrary Make()
    {
        var lib = new MediaLibrary(new ProgressStore(Path.Combine(_dir, "progress.json")), new UserLists(Path.Combine(_dir, "lists.json")),
            new WatchHistory(Path.Combine(_dir, "history.json")));
        lib.Add(new DemoSource());
        return lib;
    }

    // ---- a fake Hue Bridge ----

    private sealed class FakeHue : HttpMessageHandler
    {
        public bool ButtonPressed;
        public readonly Dictionary<string, JsonObject> Lights = new()
        {
            ["1"] = new JsonObject { ["state"] = new JsonObject { ["on"] = true, ["bri"] = 200, ["reachable"] = true } },
            ["2"] = new JsonObject { ["state"] = new JsonObject { ["on"] = true, ["bri"] = 10, ["reachable"] = true } },
            ["3"] = new JsonObject { ["state"] = new JsonObject { ["on"] = false, ["bri"] = 254, ["reachable"] = true } },
        };
        public readonly List<(string Light, JsonObject Body)> Puts = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var path = req.RequestUri!.AbsolutePath;
            string body;
            if (req.Method == HttpMethod.Post && path == "/api")
            {
                body = ButtonPressed ? "[{\"success\":{\"username\":\"abc123\"}}]" : "[{\"error\":{\"type\":101,\"description\":\"link button not pressed\"}}]";
            }
            else if (path == "/api/abc123/groups")
            {
                body = "{\"1\":{\"name\":\"Living room\",\"type\":\"Room\",\"lights\":[\"1\",\"2\",\"3\"]},\"2\":{\"name\":\"Hue Play\",\"type\":\"Entertainment\",\"lights\":[\"1\"]},\"3\":{\"name\":\"Sofa\",\"type\":\"Zone\",\"lights\":[\"2\"]}}";
            }
            else if (path == "/api/abc123/lights")
            {
                body = new JsonObject(Lights.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value.DeepClone()))).ToJsonString();
            }
            else if (req.Method == HttpMethod.Put && path.StartsWith("/api/abc123/lights/", StringComparison.Ordinal))
            {
                var id = path.Split('/')[4];
                var o = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject();
                Puts.Add((id, o));
                var st = Lights[id]["state"]!.AsObject();
                foreach (var (k, v) in o)
                {
                    if (k != "transitiontime")
                    {
                        st[k] = v!.DeepClone();
                    }
                }
                body = "[{\"success\":{}}]";
            }
            else
            {
                body = "[{\"error\":{\"type\":1,\"description\":\"unauthorized user\"}}]";
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task HuePairsDimsAndPutsEveryLightBack()
    {
        var fake = new FakeHue();
        var hue = new HueProvider(new HttpClient(fake)) { Gap = TimeSpan.Zero };
        var device = new FoundDevice("hue", "192.168.1.2", "Hue Bridge");
        await Assert.ThrowsAsync<PairPendingException>(() => hue.PairAsync(device, default));
        fake.ButtonPressed = true;
        var link = await hue.PairAsync(device, default);
        Assert.Equal("abc123", link.Token);

        var targets = await hue.TargetsAsync(link, default);
        Assert.Equal(["Living room", "Sofa"], targets.Select(t => t.Name));  // rooms and zones, not entertainment areas

        link = link with { Targets = ["1"] };
        var session = hue.Open(link);
        await session.DimAsync(0.1, 4, default);
        Assert.Equal(25, fake.Lights["1"]["state"]!["bri"]!.GetValue<int>());   // 10 % of full
        Assert.Equal(10, fake.Lights["2"]["state"]!["bri"]!.GetValue<int>());   // already dimmer: never brighter
        Assert.False(fake.Lights["3"]["state"]!["on"]!.GetValue<bool>());       // was off: left alone
        Assert.DoesNotContain(fake.Puts, p => p.Light == "3");
        Assert.All(fake.Puts, p => Assert.Equal(40, p.Body["transitiontime"]!.GetValue<int>()));

        // A second dim (credits, then a post-credits scene) must not remember the dimmed state.
        await session.DimAsync(0.1, 2, default);
        await session.RestoreAsync(3, default);
        Assert.Equal(200, fake.Lights["1"]["state"]!["bri"]!.GetValue<int>());
        Assert.Equal(10, fake.Lights["2"]["state"]!["bri"]!.GetValue<int>());
        Assert.True(fake.Lights["1"]["state"]!["on"]!.GetValue<bool>());
    }

    [Fact]
    public async Task HueDimToOffTurnsLightsOffAndBackOn()
    {
        var fake = new FakeHue();
        var hue = new HueProvider(new HttpClient(fake)) { Gap = TimeSpan.Zero };
        var link = new LightLink { Provider = "hue", Address = "192.168.1.2", Token = "abc123", Targets = ["3", "1"] };
        var session = hue.Open(link);
        await session.DimAsync(0, 1, default);
        Assert.False(fake.Lights["1"]["state"]!["on"]!.GetValue<bool>());
        await session.RestoreAsync(1, default);
        Assert.True(fake.Lights["1"]["state"]!["on"]!.GetValue<bool>());
        Assert.Equal(200, fake.Lights["1"]["state"]!["bri"]!.GetValue<int>());
    }

    [Fact]
    public async Task RoomLightsSavesLinksAndReportsFailures()
    {
        var file = Path.Combine(_dir, "lights.json");
        var fake = new FakeHue();
        var lights = new RoomLights(file, new HttpClient(fake), [new HueProvider(new HttpClient(fake)) { Gap = TimeSpan.Zero }]);
        Assert.False(lights.Any);
        lights.Save(new LightLink { Provider = "hue", Address = "192.168.1.2", Token = "abc123", Targets = ["1"] });
        lights.Save(new LightLink { Provider = "hue", Address = "192.168.1.9", Token = "nope", Targets = ["1"] });
        Assert.True(lights.Any);
        string? failed = null;
        lights.Failed += m => failed = m;
        await lights.DimAsync(0.1, 1);
        Assert.True(lights.IsDown);
        Assert.Equal(25, fake.Lights["1"]["state"]!["bri"]!.GetValue<int>());
        Assert.Contains("Pair it again", failed);  // the second bridge doesn't know us: the first still dimmed
        await lights.RestoreAsync(1);
        Assert.False(lights.IsDown);
        Assert.Equal(200, fake.Lights["1"]["state"]!["bri"]!.GetValue<int>());

        var again = new RoomLights(file, new HttpClient(fake));
        Assert.Equal(2, again.Links.Count);
        Assert.Equal(["1"], again.Link("hue@192.168.1.2")!.Targets);
        again.Remove("hue@192.168.1.9");
        Assert.Single(new RoomLights(file, new HttpClient(fake)).Links);
        // Re-pairing keeps the rooms already chosen.
        again.Save(new LightLink { Provider = "hue", Address = "192.168.1.2", Token = "new" });
        Assert.Equal(["1"], again.Link("hue@192.168.1.2")!.Targets);
    }

    private sealed class FakeHa : HttpMessageHandler
    {
        public readonly List<(string Path, JsonObject Body)> Calls = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            if (req.Headers.Authorization?.Parameter != "tok")
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }
            var path = req.RequestUri!.AbsolutePath;
            var body = path switch
            {
                "/api/" => "{\"message\":\"API running.\"}",
                "/api/states" => "[{\"entity_id\":\"light.sofa\",\"state\":\"on\",\"attributes\":{\"friendly_name\":\"Sofa lamp\",\"brightness\":180}},{\"entity_id\":\"switch.fan\",\"state\":\"off\",\"attributes\":{}}]",
                "/api/states/light.sofa" => "{\"entity_id\":\"light.sofa\",\"state\":\"on\",\"attributes\":{\"brightness\":180}}",
                _ => "[]",
            };
            if (req.Method == HttpMethod.Post)
            {
                Calls.Add((path, JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject()));
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task HomeAssistantChecksTheTokenAndUsesTransitions()
    {
        var fake = new FakeHa();
        var ha = new HomeAssistantProvider(new HttpClient(fake));
        Assert.Equal("http://homeassistant.local:8123", HomeAssistantProvider.Normalize("homeassistant.local"));
        Assert.Equal("http://10.0.0.5:8124", HomeAssistantProvider.Normalize("10.0.0.5:8124"));
        await Assert.ThrowsAsync<LightsException>(() => ha.PairAsync(new FoundDevice("homeassistant", "ha.local", "HA", "bad"), default));
        var link = await ha.PairAsync(new FoundDevice("homeassistant", "ha.local", "HA", "tok"), default);
        Assert.Equal(["light.sofa"], (await ha.TargetsAsync(link, default)).Select(t => t.Id));
        var session = ha.Open(link with { Targets = ["light.sofa"] });
        await session.DimAsync(0.1, 4, default);
        await session.RestoreAsync(2, default);
        Assert.Equal("/api/services/light/turn_on", fake.Calls[0].Path);
        Assert.Equal(26, fake.Calls[0].Body["brightness"]!.GetValue<int>());
        Assert.Equal(4, fake.Calls[0].Body["transition"]!.GetValue<double>());
        Assert.Equal(180, fake.Calls[1].Body["brightness"]!.GetValue<int>());
    }

    [Fact]
    public void LifxPacketsFollowTheLanProtocol()
    {
        var get = LifxProvider.Packet(LifxProvider.Get, null, [], resRequired: true);
        Assert.Equal(36, get.Length);
        Assert.Equal(36, BitConverter.ToUInt16(get, 0));
        Assert.Equal(1024 | 1 << 12 | 1 << 13, BitConverter.ToUInt16(get, 2));  // protocol, addressable, tagged
        Assert.Equal(LifxProvider.Get, LifxProvider.TypeOf(get));

        var mac = new byte[] { 0xd0, 0x73, 0xd5, 1, 2, 3, 0, 0 };
        var set = LifxProvider.Packet(LifxProvider.SetColor, mac, LifxProvider.ColorPayload(1, 2, 3000, 3500, 4000));
        Assert.Equal(49, set.Length);
        Assert.Equal(1024 | 1 << 12, BitConverter.ToUInt16(set, 2));  // addressed to one bulb
        Assert.Equal("d073d5010203", LifxProvider.MacOf(set));
        Assert.Equal(3000, BitConverter.ToUInt16(set, 36 + 5));
        Assert.Equal(4000u, BitConverter.ToUInt32(set, 36 + 9));

        var state = new byte[36 + 52];
        LifxProvider.Packet(LifxProvider.LightState, mac, new byte[52]).CopyTo(state, 0);
        BitConverter.GetBytes((ushort)40000).CopyTo(state, 36 + 4);
        BitConverter.GetBytes((ushort)65535).CopyTo(state, 36 + 10);
        Encoding.UTF8.GetBytes("Lamp").CopyTo(state, 36 + 12);
        var bulb = LifxProvider.ParseState(state, "10.0.0.7");
        Assert.NotNull(bulb);
        Assert.Equal("Lamp", bulb.Label);
        Assert.Equal(40000, bulb.Bri);
        Assert.True(bulb.On);
    }

    [Fact]
    public void WizAndGoveeMessagesParse()
    {
        var wiz = WizProvider.Parse(Encoding.UTF8.GetBytes("{\"method\":\"getPilot\",\"env\":\"pro\",\"result\":{\"mac\":\"a8bb50aabbcc\",\"rssi\":-60,\"state\":true,\"sceneId\":0,\"temp\":2700,\"dimming\":75}}"), "10.0.0.8");
        Assert.Equal(new WizProvider.Bulb("a8bb50aabbcc", "10.0.0.8", true, 75), wiz);
        Assert.Null(WizProvider.Parse(Encoding.UTF8.GetBytes("not json"), "x"));
        Assert.Contains("\"setPilot\"", Encoding.UTF8.GetString(WizProvider.Msg("setPilot", new JsonObject { ["dimming"] = 10 })));

        var scan = GoveeProvider.Data(Encoding.UTF8.GetBytes("{\"msg\":{\"cmd\":\"scan\",\"data\":{\"ip\":\"10.0.0.9\",\"device\":\"1F:80:C5:32:32:36:72:4E\",\"sku\":\"H618E\"}}}"), "scan");
        Assert.Equal("H618E", scan!["sku"]!.GetValue<string>());
        Assert.Null(GoveeProvider.Data(Encoding.UTF8.GetBytes("{\"msg\":{\"cmd\":\"devStatus\",\"data\":{}}}"), "scan"));
    }

    [Fact]
    public void MdnsFindsServicesInAnAnswer()
    {
        // A response with PTR → instance, SRV → host:port, A → address.
        var b = new List<byte> { 0, 0, 0x84, 0, 0, 0, 0, 3, 0, 0, 0, 0 };
        Rr(b, "_hue._tcp.local", 12, Encoded("Hue Bridge - 1A2B3C._hue._tcp.local"));
        Rr(b, "Hue Bridge - 1A2B3C._hue._tcp.local", 33, [0, 0, 0, 0, 0, 80, .. Encoded("ecb5fa1a2b3c.local")]);
        Rr(b, "ecb5fa1a2b3c.local", 1, [192, 168, 1, 40]);
        var found = Mdns.Parse(b.ToArray(), "_hue._tcp.local", IPAddress.Parse("192.168.1.1")).ToList();
        Assert.Single(found);
        Assert.Equal(new MdnsService("Hue Bridge - 1A2B3C", "192.168.1.40", 80), found[0]);
        Assert.Equal(12, BitConverter.ToUInt16(Mdns.Query("_hue._tcp.local").AsSpan()[^4..^2].ToArray().Reverse().ToArray()));
    }

    private static byte[] Encoded(string n)
    {
        var o = new List<byte>();
        foreach (var l in n.Split('.'))
        {
            o.Add((byte)l.Length);
            o.AddRange(Encoding.ASCII.GetBytes(l));
        }
        o.Add(0);
        return o.ToArray();
    }

    private static void Rr(List<byte> b, string name, int type, byte[] data)
    {
        b.AddRange(Encoded(name));
        b.AddRange([0, (byte)type, 0, 1, 0, 0, 0, 120, (byte)(data.Length >> 8), (byte)data.Length]);
        b.AddRange(data);
    }

    [Fact]
    public void DirigeraPkceChallengeIsS256OfTheVerifier()
    {
        var (verifier, challenge) = DirigeraProvider.Pkce();
        Assert.Equal(128, verifier.Length);
        var expect = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal(expect, challenge);
    }

    [Fact]
    public void FadesNeverBrighten()
    {
        Assert.Equal(0.1, Fade.Target(0.8, 0.1));
        Assert.Equal(0.05, Fade.Target(0.05, 0.1));
        Assert.Equal(0, Fade.Target(1, 0));
    }

    // ---- credits ----

    [Fact]
    public void CreditsMarkersShowScenesAfterTheCredits()
    {
        Assert.Null(CinemaLogic.Credits([new Marker(Marker.Intro, 0, 60)], 6000));
        var plain = CinemaLogic.Credits([new Marker(Marker.Credits, 5600, 5995, true)], 6000)!;
        Assert.False(plain.SceneAfter);
        var after = CinemaLogic.Credits([new Marker(Marker.Credits, 5500, 5880, true)], 6000)!;
        Assert.True(after.SceneAfter);
        Assert.Equal(5880, after.SceneAt);
        // Mid-credits scene: two credits markers with film between them.
        var mid = CinemaLogic.Credits([new Marker(Marker.Credits, 5900, 5999), new Marker(Marker.Credits, 5500, 5700)], 6000)!;
        Assert.Equal(5500, mid.Credits.Start);
        Assert.True(mid.SceneAfter);
        Assert.Equal(5700, mid.SceneAt);
    }

    [Fact]
    public void PlexMarksTheFinalCredits()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("{\"Marker\":[{\"type\":\"intro\",\"startTimeOffset\":1000,\"endTimeOffset\":60000},{\"type\":\"credits\",\"startTimeOffset\":5500000,\"endTimeOffset\":5880000,\"final\":true}]}");
        var markers = Lightcone.Host.Plex.PlexSource.ParseMarkers(doc.RootElement);
        Assert.False(markers[0].Final);
        Assert.True(markers[1].Final);
    }

    // ---- Usher's pick ----

    [Fact]
    public void UsherCountsTheEveningLeft()
    {
        var endBy = CinemaLogic.ParseEndBy("23:00");
        Assert.Equal(new TimeOnly(23, 0), endBy);
        Assert.Equal(new TimeOnly(23, 0), CinemaLogic.ParseEndBy("late"));
        Assert.Equal(180, CinemaLogic.MinutesUntil(new DateTime(2026, 11, 28, 20, 0, 0), endBy));
        Assert.Equal(-30, CinemaLogic.MinutesUntil(new DateTime(2026, 11, 28, 23, 30, 0), endBy));
        Assert.Equal(240, CinemaLogic.MinutesUntil(new DateTime(2026, 11, 28, 21, 0, 0), new TimeOnly(1, 0)));  // after midnight
        Assert.True(CinemaLogic.MinutesUntil(new DateTime(2026, 11, 29, 0, 30, 0), endBy) < 0);
    }

    private static readonly AppSettings Defaults = new() { PreShowTrailers = 0, UsherEndBy = "23:00" };

    [Fact]
    public void UsherAlwaysEndsInTimeAndCountsFromNow()
    {
        var lib = Make();
        var desk = new UsherDesk();
        var start = new DateTime(2026, 11, 28, 13, 10, 0);
        var by = new DateTime(2026, 11, 28, 15, 30, 0);
        for (var m = 0; m < 135; m++)
        {
            var now = start.AddMinutes(m);
            var card = desk.Card(lib, Defaults, now, new UsherChoice(by), another: m % 7 == 0, new Random(m))!;
            if (card.Film == null)
            {
                Assert.True(card.ShortestEndsAt > by);
                continue;
            }
            Assert.True(card.EndsAt <= by, $"{now:HH:mm}: {card.Film.Title} ends {card.EndsAt}");
            Assert.Equal(now.AddMinutes(UsherDesk.SettleMinutes).AddSeconds(card.Film.Duration!.Value), card.EndsAt);
        }
        Assert.Null(desk.Card(lib, Defaults, by.AddMinutes(-20), new UsherChoice(by), false, new Random(1))!.Film);
    }

    [Fact]
    public void UsherCountsTrailersAndWhatIsLeftOfAFilm()
    {
        var lib = Make();
        var film = lib.All.First(i => i.Kind == MediaKind.Movie && lib.Untouched(i));
        var now = new DateTime(2026, 11, 28, 13, 0, 0);
        Assert.Equal(now.AddMinutes(10).AddSeconds(film.Duration!.Value), UsherDesk.EndsAt(lib, film, now, trailers: 2));
        lib.Progress.Report(film.Id, 3000, film.Duration);
        Assert.Equal(now.AddMinutes(5).AddSeconds(film.Duration!.Value - 3000), UsherDesk.EndsAt(lib, film, now, trailers: 2));
    }

    [Fact]
    public void UsherFollowsTheTimeOfDay()
    {
        var lib = Make();
        UsherCard At(int h, int m, UsherChoice? c = null) => new UsherDesk().Card(lib, Defaults, new DateTime(2026, 11, 28, h, m, 0), c ?? UsherChoice.Usual, false, new Random(3))!;
        var day = At(13, 10);
        Assert.Null(day.By);
        Assert.False(day.Evening);
        Assert.Equal(new DateTime(2026, 11, 28, 14, 30, 0), day.Times[0]);
        Assert.Equal(new DateTime(2026, 11, 29, 1, 0, 0), day.Times[^1]);
        Assert.Equal(new DateTime(2026, 11, 28, 23, 0, 0), At(19, 0).By);
        Assert.Null(At(19, 0, UsherChoice.AnyLength).By);
        var late = At(23, 40);
        Assert.True(late.LateShow);
        Assert.True(late.Film!.Duration <= 100 * 60);
        Assert.False(At(23, 40, UsherChoice.AnyLength).LateShow);
        Assert.False(UsherDesk.IsEveningHabit(new DateTime(2026, 11, 28, 14, 0, 0), new DateTime(2026, 11, 28, 21, 0, 0)));
        Assert.True(UsherDesk.IsEveningHabit(new DateTime(2026, 11, 28, 19, 0, 0), new DateTime(2026, 11, 28, 22, 0, 0)));
    }

    [Fact]
    public void ALongWindowGetsALineupThatFitsAndBelongsTogether()
    {
        var lib = Make();
        var now = new DateTime(2026, 11, 28, 13, 0, 0);
        var keys = new HashSet<string>();
        for (var i = 0; i < 60; i++)
        {
            var hours = 4 + i % 8;
            var desk = new UsherDesk();
            var card = desk.Card(lib, Defaults, now, new UsherChoice(now.AddHours(hours)), false, new Random(i))!;
            var lineup = desk.LineupFor(lib, Defaults, now, card, false, new Random(i));
            if (lineup == null)
            {
                continue;
            }
            keys.Add(lineup.Title);
            var films = lineup.Slots.Select(s => s.Film).ToList();
            Assert.InRange(films.Count, 2, MediaLibrary.LineupMax);
            Assert.Equal(films.Count, films.Distinct().Count());
            Assert.All(films, f => Assert.True(lib.Untouched(f)));
            Assert.True(lineup.EndsAt <= card.By, lineup.Title);
            Assert.All(lineup.Slots.Zip(lineup.Slots.Skip(1)), p => Assert.Equal(p.First.EndsAt.AddMinutes(UsherDesk.BreakMinutes), p.Second.StartsAt));
            Assert.True(films.Skip(1).All(f => f.Directors[0] == films[0].Directors[0]) || films.Skip(1).All(f => f.Genres[0] == films[0].Genres[0])
                || films.All(f => f.Collections.Count > 0) || lineup.Title is "Glass Orbit" or "Paper Tigers", lineup.Title);
            // A sequel never comes before, or without, the unwatched film it follows.
            foreach (var (first, second) in new[] { ("Glass Orbit", "Glass Orbit II"), ("Paper Tigers", "Paper Tigers: Fold Harder") })
            {
                var one = lib.All.First(f => f.Title == first);
                var at = films.FindIndex(f => f.Title == second);
                Assert.True(at < 0 || lib.IsWatched(one) || films.IndexOf(one) is >= 0 and var j && j < at, $"{lineup.Title}: {second}");
            }
        }
        Assert.True(keys.Count >= 2, string.Join(", ", keys));
        var shortDesk = new UsherDesk();
        var tight = shortDesk.Card(lib, Defaults, now, new UsherChoice(now.AddHours(3)), false, new Random(1))!;
        Assert.Null(shortDesk.LineupFor(lib, Defaults, now, tight, false, new Random(1)));
    }

    [Fact]
    public void ALineupKeepsItsRestAfterTheFirstFilm()
    {
        var lib = Make();
        var desk = new UsherDesk();
        var now = new DateTime(2026, 11, 28, 12, 0, 0);
        var choice = new UsherChoice(now.AddHours(7));
        UsherLineup? Get(DateTime t, bool another = false) => desk.LineupFor(lib, Defaults, t, desk.Card(lib, Defaults, t, choice, false, new Random(5))!, another, new Random(5));
        var lineup = Get(now)!;
        Assert.Equal(lineup.Slots.Select(s => s.Film.Id), Get(now.AddMinutes(5))!.Slots.Select(s => s.Film.Id));
        Assert.Equal(lineup.Slots.Select(s => s.Film.Id), lib.LineupItems(MediaLibrary.LineupId(lineup.Slots.Select(s => s.Film))).Select(f => f.Id));
        Assert.NotEqual(lineup.Title + lineup.Slots[0].Film.Id, Get(now, another: true) is { } o ? o.Title + o.Slots[0].Film.Id : "");
    }

    [Fact]
    public void LineupsInABigLibraryAreCoherentAndQuick()
    {
        string[][] kinds = [["Thriller", "Crime"], ["Comedy", "Romance"], ["Horror"], ["Drama"], ["Animation", "Family"], ["Action", "Sci-Fi"]];
        var rng = new Random(9);
        var films = Enumerable.Range(0, 5000).Select(i => new MediaItem
        {
            Id = $"t:{i}", Title = $"{(char)('A' + i % 26)}{i} film", Kind = MediaKind.Movie, Year = 1970 + rng.Next(56), Genres = kinds[i % kinds.Length],
            Directors = [$"Director {i % 1500}"], Rating = 4 + rng.NextDouble() * 5, Duration = 60 * rng.Next(80, 170), SourceId = "t", SourceName = "t", PlayUrl = "file:///x",
        }).ToList();
        var lib = new MediaLibrary(new ProgressStore(Path.Combine(_dir, "big.json")));
        lib.Add(new CollectionsWatchlistTests.ListSource(films));
        lib.SuggestLineup(rng, 8 * 3600, 600);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var genre = 0;
        for (var i = 0; i < 20; i++)
        {
            var l = lib.SuggestLineup(rng, 8 * 3600, 600)!;
            Assert.All(l.Films, f => Assert.True(f.Rating >= 5.5));
            Assert.InRange(l.Films.Sum(f => f.Duration!.Value) + 600 * (l.Films.Count - 1), 4 * 3600, 8 * 3600);
            if (l.Key.StartsWith("genre:", StringComparison.Ordinal))
            {
                genre++;
                Assert.All(l.Films, f => Assert.Equal(l.Films[0].Genres, f.Genres));
                Assert.Same(l.Films.MaxBy(f => f.Rating), l.Films.Count == 2 ? l.Films[1] : l.Films[^2]);
            }
        }
        Assert.True(genre > 0);
        Assert.True(clock.ElapsedMilliseconds < 20 * 500, $"{clock.ElapsedMilliseconds / 20} ms each");
    }

    // ---- festivals ----

    [Fact]
    public void FestivalNightsComeFromTheLibrary()
    {
        var lib = Make();
        var nights = lib.FestivalNights();
        Assert.NotEmpty(nights);
        Assert.All(nights, n => Assert.Equal(3, lib.CollectionItems(n.Id).Count));
        var names = nights.Select(n => n.Title).ToList();
        Assert.Contains("Swedish cinema", names);
        Assert.Contains(names, n => n.EndsWith(" retrospective", StringComparison.Ordinal));
        Assert.DoesNotContain("American cinema", names);  // the library's main country isn't a theme
        Assert.Contains(lib.HomeRows(), r => r.Id == "festivals");
        Assert.DoesNotContain(lib.HomeRows().First(r => r.Id == "collections").Items, i => MediaLibrary.IsFestival(i.Id));
        Assert.Equal("country", MediaLibrary.FestivalKind(nights.First(n => n.Title == "Swedish cinema").Id));

        // Same week, same programmes; turned off, none.
        var films = lib.Section(MediaKind.Movie);
        var a = MediaLibrary.FestivalNights(films, _ => false, 202648).Select(f => f.Id);
        var b = MediaLibrary.FestivalNights(films, _ => false, 202648).Select(f => f.Id);
        Assert.Equal(a, b);
        lib.Festivals = false;
        Assert.Empty(lib.FestivalNights());
    }

    [Fact]
    public void FestivalsSkipProgrammesYouveSeen()
    {
        var lib = Make();
        var films = lib.Section(MediaKind.Movie);
        Assert.Empty(MediaLibrary.FestivalNights(films, _ => true, 1));
    }

    // ---- ticket stubs ----

    [Fact]
    public void TicketsAreKeptRatedAndBackfilled()
    {
        var lib = Make();
        var movies = lib.Section(MediaKind.Movie);
        var file = Path.Combine(_dir, "tickets.json");
        lib.SetWatched(movies[2], true);
        lib.History.Add(movies[3], null, 3600, finished: true, when: new DateTime(2026, 10, 1, 21, 0, 0));
        var box = new TicketBox(file);
        // Later than the watched mark above (which is stamped with the real time), whatever time the tests run.
        var tonight = DateTime.Now.Date.AddDays(1).AddHours(22).AddMinutes(10);
        var t = box.Add(movies[0], tonight);
        Assert.Equal(1, t.Number);
        Assert.Matches(@"^Row [A-L] · Seat \d+$", t.Seat);
        Assert.Same(t, box.Add(movies[0], tonight.AddMinutes(30)));  // stopped in the credits, then finished: one stub
        box.Rate(movies[0].Id, 4);
        Assert.Equal(4, box.Of(movies[0].Id)!.Stars);

        box.Backfill(lib);
        Assert.True(box.Backfilled);
        var all = box.All;
        Assert.Equal(3, all.Count);
        Assert.Equal(movies[0].Id, all[0].ItemId);  // newest first
        Assert.Equal(3, all[0].Number);              // older films numbered before it
        Assert.Equal(4, all[0].Stars);
        Assert.Contains(all, x => x.ItemId == movies[3].Id && x.When.Date == new DateTime(2026, 10, 1));
        Assert.Equal(0, box.Backfill(lib));         // once

        var again = new TicketBox(file);
        Assert.Equal(3, again.Count);
        Assert.Equal(TicketBox.SeatFor(movies[0].Id, t.When), again.Of(movies[0].Id)!.Seat);
    }

    [Fact]
    public void TicketRowOnHome()
    {
        var lib = Make();
        Assert.DoesNotContain(lib.HomeRows(), r => r.Id == "tickets");
        var movie = lib.Section(MediaKind.Movie)[1];
        lib.TicketFilms = () => [movie];
        Assert.Equal([movie.Id], lib.HomeRows().First(r => r.Id == "tickets").Items.Select(i => i.Id));
    }

    [Fact]
    public void PreShowPrefersUnwatchedFilmsOfTheSameGenre()
    {
        var lib = Make();
        var feature = lib.Section(MediaKind.Movie).First(m => m.Genres.Contains("Sci-Fi"));
        var other = lib.Section(MediaKind.Movie).First(m => m.Id != feature.Id && m.Genres.Contains("Sci-Fi"));
        var list = CinemaLogic.PreShowCandidates(lib, feature, new Random(3));
        Assert.DoesNotContain(list, m => m.Id == feature.Id);
        Assert.Equal(other.Id, list[0].Id);
        lib.SetWatched(other, true);
        Assert.DoesNotContain(CinemaLogic.PreShowCandidates(lib, feature, new Random(3)), m => m.Id == other.Id);
        Assert.True(CinemaLogic.FromTheTop(lib, feature, fromStart: false));
        lib.Report(feature, 900, feature.Duration);
        Assert.False(CinemaLogic.FromTheTop(lib, feature, fromStart: false));
        Assert.True(CinemaLogic.FromTheTop(lib, feature, fromStart: true));
    }
}
