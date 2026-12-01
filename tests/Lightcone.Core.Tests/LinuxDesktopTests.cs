using System.Diagnostics;
using Lightcone.Host;
using Lightcone.Host.Desktop;
using Lightcone.Host.Library;
using Lightcone.Host.Mpris;
using Tmds.DBus.Protocol;
using Xunit;

namespace Lightcone.Core.Tests;

/// <summary>0.12.2: MPRIS metadata and the D-Bus player, desktop search, folders and the system's first-run defaults.</summary>
public class LinuxDesktopTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lightcone-desk-" + Guid.NewGuid().ToString("N")[..8]);

    public LinuxDesktopTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // ---- MPRIS metadata per kind ----

    [Fact]
    public void MovieMetadata()
    {
        var movie = new MediaItem
        {
            Id = "plex-1:42", Title = "Heat", Kind = MediaKind.Movie, SourceId = "plex-1", SourceName = "Plex", Year = 1995, Duration = 10200,
            Directors = ["Michael Mann"], PlayUrl = "http://10.0.0.2:32400/library/parts/1/file.mkv?X-Plex-Token=SECRET",
        };
        var t = MprisMetadata.For(movie, duration: null, artPath: "/home/me/.cache/lightcone/art/remote/abc");
        Assert.Equal("Heat", t.Title);
        Assert.Equal("Michael Mann", t.Artist);
        Assert.Null(t.Album);
        Assert.Equal(10_200_000_000L, t.LengthUs);
        Assert.Equal("lightcone://play/plex-1%3A42", t.Url);  // never the server URL with its token
        Assert.DoesNotContain("SECRET", t.Url);
        Assert.Equal("file:///home/me/.cache/lightcone/art/remote/abc", t.ArtUrl);
        Assert.StartsWith(MprisMetadata.TrackPathPrefix, t.TrackId);
    }

    [Fact]
    public void EpisodeMetadataHasShowAndSeason()
    {
        var ep = new MediaItem
        {
            Id = "jf-9:ep7", Title = "Ozymandias", Kind = MediaKind.Episode, SourceId = "jf-9", SourceName = "Jellyfin", ParentTitle = "Breaking Bad",
            Season = 5, Index = 14, Duration = 2900,
        };
        var t = MprisMetadata.For(ep, duration: 2943.5);
        Assert.Equal("Ozymandias", t.Title);
        Assert.Equal("Breaking Bad", t.Artist);
        Assert.Equal("Season 5", t.Album);
        Assert.Equal(2_943_500_000L, t.LengthUs);  // the player's length wins
        Assert.Null(t.ArtUrl);
        Assert.Equal("Specials", MprisMetadata.For(ep with { Season = 0 }).Album);
        Assert.Equal("Book One: Water", MprisMetadata.For(ep with { SeasonTitle = "Book One: Water" }).Album);
    }

    [Fact]
    public void TrackMetadataHasArtistAndAlbum()
    {
        var album = new MediaItem { Id = "plex-1:al", Title = "Kind of Blue", Kind = MediaKind.Album, SourceId = "plex-1", SourceName = "Plex", ParentTitle = "Miles Davis" };
        var track = new MediaItem
        {
            Id = "plex-1:tr", Title = "So What", Kind = MediaKind.Track, SourceId = "plex-1", SourceName = "Plex", ParentTitle = "Miles Davis", ParentId = album.Id, Duration = 562,
        };
        var t = MprisMetadata.For(track, find: id => id == album.Id ? album : null);
        Assert.Equal(("So What", "Miles Davis", "Kind of Blue"), (t.Title, t.Artist, t.Album));
        // An audio file opened from the command line: its folder stands in for the album.
        var file = new MediaItem { Id = "file:/m/Album/01 a.flac", Title = "01 a", Kind = MediaKind.Track, SourceId = "file", SourceName = "File", Subtitle = "Album", PlayUrl = "/m/Album/01 a.flac" };
        var f = MprisMetadata.For(file);
        Assert.Equal("Album", f.Album);
        Assert.Null(f.Artist);  // the same folder name isn't an artist
        Assert.Equal("file:///m/Album/01%20a.flac", f.Url);
    }

    [Fact]
    public void ClipMetadataNamesTheGameOrFolder()
    {
        var folder = new LocalFolder("/home/me/Videos/Savefile Clips", "Clips");
        var inGame = LocalFolderSource.ItemFor(folder, "local-x", "local-x:Elden Ring/boss.mp4", "/home/me/Videos/Savefile Clips/Elden Ring/boss.mp4", DateTime.UtcNow);
        var loose = LocalFolderSource.ItemFor(folder, "local-x", "local-x:a.mkv", "/home/me/Videos/Savefile Clips/a.mkv", DateTime.UtcNow);
        var t = MprisMetadata.For(inGame);
        Assert.Equal(("boss", "Elden Ring"), (t.Title, t.Artist));
        Assert.Equal("file:///home/me/Videos/Savefile%20Clips/Elden%20Ring/boss.mp4", t.Url);
        Assert.Null(t.LengthUs);  // unknown until the player knows
        Assert.Equal("Clips", MprisMetadata.For(loose).Artist);
    }

    [Fact]
    public void TrackIdsAreValidObjectPathsAndDistinct()
    {
        var ids = new[] { "plex-1:42", "plex-1_42", "file:/x/ü é.mkv", "", "a/b", "local-1:Clips/x.mp4" };
        var paths = ids.Select(MprisMetadata.TrackIdFor).ToList();
        Assert.Equal(paths.Count, paths.Distinct().Count());
        foreach (var p in paths)
        {
            Assert.Matches("^/dev/theroben/lightcone/track/[A-Za-z0-9_]+$", p);
            _ = new ObjectPath(p);  // Tmds validates it
        }
    }

    // ---- desktop search ----

    private static readonly Dictionary<string, string> Types = new()
    {
        ["plex-1"] = "Plex", ["jf-1"] = "Jellyfin", ["local-1"] = "Folder", ["demo"] = "Demo",
    };

    private static List<MediaItem> Library() =>
    [
        new() { Id = "plex-1:1", Title = "Amélie", Kind = MediaKind.Movie, SourceId = "plex-1", SourceName = "Plex", Year = 2001 },
        new() { Id = "plex-1:2", Title = "The Matrix", Kind = MediaKind.Movie, SourceId = "plex-1", SourceName = "Plex", Year = 1999, Subtitle = "1999 · Action" },
        new() { Id = "jf-1:s", Title = "Ötzi Files", Kind = MediaKind.Show, SourceId = "jf-1", SourceName = "Jellyfin" },
        new() { Id = "jf-1:e1", Title = "Pilot", Kind = MediaKind.Episode, SourceId = "jf-1", SourceName = "Jellyfin", ParentTitle = "Ötzi Files", ParentId = "jf-1:s", Season = 1, Index = 1 },
        new() { Id = "jf-1:e2", Title = "Matrix of Ice", Kind = MediaKind.Episode, SourceId = "jf-1", SourceName = "Jellyfin", ParentTitle = "Ötzi Files", ParentId = "jf-1:s", Season = 1, Index = 2 },
        new() { Id = "plex-1:ar", Title = "Björk", Kind = MediaKind.Artist, SourceId = "plex-1", SourceName = "Plex" },
        new() { Id = "plex-1:al", Title = "Homogenic", Kind = MediaKind.Album, SourceId = "plex-1", SourceName = "Plex", ParentTitle = "Björk" },
        new() { Id = "plex-1:t1", Title = "Jóga", Kind = MediaKind.Track, SourceId = "plex-1", SourceName = "Plex", ParentTitle = "Björk", ParentId = "plex-1:al" },
        new() { Id = "local-1:x.mp4", Title = "Straße clip", Kind = MediaKind.Clip, SourceId = "local-1", SourceName = "Clips" },
        new() { Id = "demo:1", Title = "Amélie Sample", Kind = MediaKind.Movie, SourceId = "demo", SourceName = "Sample" },
        new() { Id = "plex-1:c", Title = "Amélie Collection", Kind = MediaKind.Collection, SourceId = "plex-1", SourceName = "Plex" },
    ];

    private static IReadOnlyList<SearchHit> Find(string text, IEnumerable<MediaItem>? items = null)
    {
        var lib = (items ?? Library()).ToList();
        return DesktopSearch.Search(lib, text, id => Types.GetValueOrDefault(id), id => lib.FirstOrDefault(i => i.Id == id));
    }

    [Theory]
    [InlineData("amelie")]
    [InlineData("AMELIE")]
    [InlineData("Amélie")]
    [InlineData("amélie")]  // decomposed é
    [InlineData("  aMÉl  ")]
    public void SearchIgnoresCaseAndAccents(string text)
    {
        var hits = Find(text);
        var hit = Assert.Single(hits);  // not the sample library's, not the collection
        Assert.Equal(("plex-1:1", "movie", "plex", 2001), (hit.Id, hit.Kind, hit.Source, hit.Year));
        Assert.Equal("lightcone://play/plex-1%3A1", hit.Uri);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("-- , .")]
    public void EmptySearchFindsNothing(string text) => Assert.Empty(Find(text));

    [Fact]
    public void SearchMatchesShowAndArtistAndRanksTitlesFirst()
    {
        var otzi = Find("otzi");
        Assert.Equal(["jf-1:s", "jf-1:e1", "jf-1:e2"], otzi.Select(h => h.Id));  // the show, then its episodes in order
        Assert.Equal("Ötzi Files · S1 · E1", otzi[1].Subtitle);
        Assert.Equal("jellyfin", otzi[0].Source);

        var bjork = Find("bjork");
        Assert.Equal(["plex-1:al", "plex-1:t1"], bjork.Select(h => h.Id));  // album and track by artist; the artist item isn't a result kind
        Assert.Equal("Björk · Homogenic", bjork[1].Subtitle);

        var matrix = Find("matrix");
        Assert.Equal(["plex-1:2", "jf-1:e2"], matrix.Select(h => h.Id));  // title start before a word later in the title

        Assert.Equal("plex-1:2", Find("matr")[0].Id);  // the start of a word
        Assert.Equal("clip", Assert.Single(Find("strasse")).Kind);
        Assert.Equal("local", Assert.Single(Find("STRASSE CLIP")).Source);
        Assert.Empty(Find("matrix pilot"));  // every word must match the same item
    }

    [Fact]
    public void SearchReturnsAtMostTwenty()
    {
        var many = Enumerable.Range(1, 50).Select(i => new MediaItem { Id = $"plex-1:{i}", Title = $"Episode {i:00}", Kind = MediaKind.Movie, SourceId = "plex-1", SourceName = "Plex" });
        var hits = Find("episode", many);
        Assert.Equal(20, hits.Count);
        Assert.Equal("Episode 01", hits[0].Title);
    }

    [Fact]
    public void SearchArtIsAPictureAlreadyOnDisk()
    {
        var cache = Path.Combine(_root, "art");
        var url = "http://server/photo?url=x&X-Plex-Token=t";
        var item = new MediaItem { Id = "plex-1:1", Title = "A", Kind = MediaKind.Movie, SourceId = "plex-1", SourceName = "Plex", PosterUrl = url };
        Assert.Null(ArtCache.PathOf(item, cache));
        Directory.CreateDirectory(ArtCache.RemoteDir(cache));
        File.WriteAllBytes(ArtCache.FileFor(cache, url), [1, 2, 3]);
        Assert.Equal(ArtCache.FileFor(cache, url), ArtCache.PathOf(item, cache));
        // An episode without its own picture borrows its show's.
        var ep = new MediaItem { Id = "plex-1:e", Title = "E", Kind = MediaKind.Episode, SourceId = "plex-1", SourceName = "Plex", ParentId = "plex-1:1" };
        Assert.Equal(ArtCache.FileFor(cache, url), ArtCache.PathOf(ep, cache, id => id == item.Id ? item : null));
    }

    [Fact]
    public void SearchIndexFileRoundTripsAndFindsTheSame()
    {
        var lib = Library();
        lib.Add(new MediaItem { Id = "plex-1:odd\tid", Title = "Tab\there\nand \\ back", Kind = MediaKind.Movie, SourceId = "plex-1", SourceName = "Plex", PosterUrl = "http://p/1" });
        var cache = Path.Combine(_root, "art");
        var entries = DesktopSearch.Entries(lib, id => Types.GetValueOrDefault(id), id => lib.FirstOrDefault(i => i.Id == id), cache).ToList();
        Assert.DoesNotContain(entries, e => e.Id is "demo:1" or "plex-1:ar" or "plex-1:c");
        var file = Path.Combine(_root, "cache", "search-index.tsv");
        SearchIndex.Write(file, entries);
        var back = SearchIndex.Read(file)!;
        Assert.Equal(entries.Count, back.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            Assert.Equal(entries[i] with { Art = [] }, back[i] with { Art = [] });
            Assert.Equal(entries[i].Art, back[i].Art);
        }
        foreach (var q in new[] { "amelie", "otzi", "bjork", "matrix", "tab here", "strasse" })
        {
            Assert.Equal(Find(q, lib).Select(h => h.Id), DesktopSearch.Search(back, q).Select(h => h.Id));
        }
        // Art is reported only once the picture is in the cache.
        Assert.Null(DesktopSearch.Search(back, "tab here")[0].Art);
        Directory.CreateDirectory(ArtCache.RemoteDir(cache));
        File.WriteAllBytes(ArtCache.FileFor(cache, "http://p/1"), [1]);
        Assert.Equal(ArtCache.FileFor(cache, "http://p/1"), DesktopSearch.Search(back, "tab here")[0].Art);

        Assert.Null(SearchIndex.Read(Path.Combine(_root, "missing.tsv")));
        File.WriteAllText(file, "something else\n");
        Assert.Null(SearchIndex.Read(file));
    }

    [Fact]
    public void ItemUrisRoundTripAndPassThroughTheCommandLine()
    {
        foreach (var id in new[] { "plex-1:42", "local-1:Elden Ring/boss ü.mp4", "jf:a?b#c" })
        {
            var uri = ItemUri.For(id);
            Assert.Equal(id, ItemUri.IdOf(uri));
            Assert.Equal(uri, OpenArgs.Normalize(uri, "/home/me"));
        }
        Assert.Null(ItemUri.IdOf("lightcone://play/"));
        Assert.Null(OpenArgs.Normalize("lightcone://play/", "/home/me"));
        Assert.Null(OpenArgs.Normalize("lightcone://other/x", "/home/me"));
        Assert.Equal(["lightcone://play/x"], OpenArgs.Expand(["lightcone://play/x"]));
    }

    // ---- system defaults ----

    [Fact]
    public void DefaultsParseExpandsHomeAndKeepsMissingFolders()
    {
        var f = SystemDefaults.Parse("""
            { "localFolders": [
                { "path": "~/Videos/Savefile Clips", "name": "Clips", "kind": "videos" },
                { "path": "/srv/films", "kind": "MOVIES" },
                { "path": "~", "name": "Home", "kind": "music" },
                { "path": "relative/x", "name": "Nope" },
                { "path": "/srv/films", "name": "Again" },
                { "name": "No path" },
                null
            ], "somethingNew": 1 }
            """, "/home/deck");
        Assert.NotNull(f);
        Assert.Equal(
            [
                new LocalFolder("/home/deck/Videos/Savefile Clips", "Clips", "videos"),
                new LocalFolder("/srv/films", "films", "movies"),
                new LocalFolder("/home/deck", "Home", "videos"),  // kinds not supported yet list as videos
            ], f);
        Assert.Empty(SystemDefaults.Parse("{}", "/h")!);
        Assert.Null(SystemDefaults.Parse("{ not json", "/h"));
        Assert.Null(SystemDefaults.Parse("null", "/h"));
    }

    private AppPaths PathsIn(string name)
    {
        var home = Path.Combine(_root, name);
        Directory.CreateDirectory(home);
        return new AppPaths(v => v switch { "HOME" => home, "XDG_RUNTIME_DIR" => Path.Combine(home, "run"), _ => null }, "linux");
    }

    private const string ClipsDefaults = """{ "localFolders": [{ "path": "~/Videos/Savefile Clips", "name": "Clips", "kind": "videos" }] }""";

    [Fact]
    public void DefaultsAreReadOnceOnFirstRunAndTheUserWins()
    {
        var paths = PathsIn("first");
        var reads = 0;
        string? Reader(string p)
        {
            Assert.Equal(SystemDefaults.FilePath, p);
            reads++;
            return ClipsDefaults;
        }
        var host = new AppHost(paths, systemDefaults: Reader);
        Assert.Equal(1, reads);
        var folder = Assert.Single(host.Settings.LocalFolders);
        Assert.Equal(paths.Home.TrimEnd('/') + "/Videos/Savefile Clips", folder.Path);
        Assert.True(File.Exists(paths.SettingsFile));
        // The folder doesn't exist yet: kept, listed with nothing in it.
        var source = Assert.Single(host.Folders);
        Assert.Contains(host.Library.Sources, s => s.Id == source.Id);
        Assert.Empty(source.Items);

        // The user removes it; a later start (even with a different system file) never reads defaults again.
        host.SaveSettings(host.Settings with { LocalFolders = [] });
        Assert.Empty(host.Folders);
        var again = new AppHost(paths, systemDefaults: Reader);
        Assert.Equal(1, reads);
        Assert.Empty(again.Settings.LocalFolders);
    }

    [Fact]
    public void NoDefaultsFileLeavesFirstRunAsBefore()
    {
        var paths = PathsIn("none");
        var host = new AppHost(paths, systemDefaults: _ => null);
        Assert.Empty(host.Settings.LocalFolders);
        Assert.False(File.Exists(paths.SettingsFile));  // nothing written until a setting changes, as before

        var bad = PathsIn("bad");
        var h2 = new AppHost(bad, systemDefaults: _ => "{ broken");
        Assert.Empty(h2.Settings.LocalFolders);
        Assert.True(File.Exists(bad.SettingsFile));  // read (and ignored) once: not again
    }

    [Fact]
    public void ExistingUsersNeverGetDefaults()
    {
        var paths = PathsIn("old");
        Directory.CreateDirectory(paths.Config);
        File.WriteAllText(paths.SettingsFile, """{ "Theme": "nightgrid" }""");
        var host = new AppHost(paths, systemDefaults: _ => throw new InvalidOperationException("must not be read"));
        Assert.Equal("nightgrid", host.Settings.Theme);
        Assert.Empty(host.Settings.LocalFolders);
    }

    // ---- local folders ----

    [Fact]
    public void FolderScanListsVideosAndKeepsAnIndex()
    {
        var dir = Path.Combine(_root, "Savefile Clips");
        Directory.CreateDirectory(Path.Combine(dir, "Hollow Knight"));
        Directory.CreateDirectory(Path.Combine(dir, ".thumbs"));
        File.WriteAllText(Path.Combine(dir, "Hollow Knight", "Radiance.mp4"), "");
        File.WriteAllText(Path.Combine(dir, "loose.MKV"), "");
        File.WriteAllText(Path.Combine(dir, "notes.txt"), "");
        File.WriteAllText(Path.Combine(dir, ".hidden.mp4"), "");
        File.WriteAllText(Path.Combine(dir, ".thumbs", "x.mp4"), "");
        var index = Path.Combine(_root, "index");
        var folder = new LocalFolder(dir, "Clips");
        var source = new LocalFolderSource(folder, index);
        Assert.False(source.Indexed);
        source.ScanNow();
        Assert.True(source.Indexed);
        Assert.Equal(["Radiance", "loose"], source.Items.Select(i => i.Title).Order(StringComparer.Ordinal));
        Assert.All(source.Items, i => Assert.Equal(MediaKind.Clip, i.Kind));
        Assert.Equal("Hollow Knight", source.Items.Single(i => i.Title == "Radiance").ParentTitle);

        // A new copy (the CLI) lists them from the index without scanning.
        var reread = new LocalFolderSource(folder, index);
        Assert.Equal(source.Items.Select(i => i.Id).Order(), reread.Items.Select(i => i.Id).Order());

        // Movies take the year from the name.
        var movies = LocalFolderSource.ItemFor(new LocalFolder("/m", "Films", "movies"), "local-m", "local-m:a", "/m/Blade.Runner.1982.1080p.mkv", DateTime.UtcNow);
        Assert.Equal(("Blade Runner", 1982, MediaKind.Movie), (movies.Title, movies.Year, movies.Kind));
        var paren = LocalFolderSource.ItemFor(new LocalFolder("/m", "Films", "movies"), "local-m", "local-m:b", "/m/Heat (1995).mkv", DateTime.UtcNow);
        Assert.Equal(("Heat", 1995), (paren.Title, paren.Year));
    }

    [Fact]
    public void MissingFolderIsEmptyUntilItAppears()
    {
        var dir = Path.Combine(_root, "later");
        var source = new LocalFolderSource(new LocalFolder(dir, "Later"), Path.Combine(_root, "index2"));
        source.ScanNow();
        Assert.Empty(source.Items);
        Assert.False(source.Online);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "a.webm"), "");
        source.ScanNow();
        Assert.Equal("a", Assert.Single(source.Items).Title);
    }

    // ---- MPRIS on a private D-Bus ----

    private sealed class Bus : IDisposable
    {
        private readonly Process _daemon;

        public string Address { get; }

        private Bus(Process p, string address)
        {
            _daemon = p;
            Address = address;
        }

        public static Bus? Start()
        {
            if (!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/dbus-daemon"))
            {
                return null;
            }
            var p = Process.Start(new ProcessStartInfo("/usr/bin/dbus-daemon", "--session --nofork --print-address") { RedirectStandardOutput = true })!;
            var address = p.StandardOutput.ReadLine();
            return address is { Length: > 0 } ? new Bus(p, address) : null;
        }

        public void Dispose()
        {
            _daemon.Kill();
            _daemon.Dispose();
        }
    }

    private delegate void Body(ref MessageWriter w);

    private static MessageBuffer Call(DBusConnection c, string iface, string member, string? sig = null, Body? body = null, string dest = MprisServer.BusName)
    {
        var w = c.GetMessageWriter();
        w.WriteMethodCallHeader(dest, MprisServer.ObjectPath, iface, member, sig, MessageFlags.None);
        body?.Invoke(ref w);
        var m = w.CreateMessage();
        w.Dispose();
        return m;
    }

    [LinuxFact]
    public async Task MprisPlayerOnTheSessionBus()
    {
        using var bus = Bus.Start();
        if (bus == null)
        {
            return;  // no dbus-daemon on this machine
        }
        var commands = new List<MprisCommand>();
        long position = 7_000_000;
        var identity = new MprisServer.Identity("dev.theroben.lightcone", ["file", "lightcone"], ["video/mp4"]);
        using var server = await MprisServer.StartAsync(bus.Address, identity, MprisState.Idle, c => { lock (commands) { commands.Add(c); } }, () => position);
        Assert.Equal(MprisServer.BusName, server.Name);

        using var client = new DBusConnection(bus.Address);
        await client.ConnectAsync();
        var changes = new List<string[]>();
        var seeks = new List<long>();
        await client.WatchSignalAsync(null, MprisServer.ObjectPath, "org.freedesktop.DBus.Properties", "PropertiesChanged",
            (Message m, object? _) =>
            {
                var r = m.GetBodyReader();
                r.ReadString();
                return r.ReadDictionaryOfStringToVariantValue().Keys.ToArray();
            }, (Notification<string[]> n) => { if (n.HasValue) { lock (changes) { changes.Add(n.Value); } } }, ObserverFlags.None, false, null);
        await client.WatchSignalAsync(null, MprisServer.ObjectPath, MprisServer.PlayerInterface, "Seeked",
            (Message m, object? _) => m.GetBodyReader().ReadInt64(), (Notification<long> n) => { if (n.HasValue) { lock (seeks) { seeks.Add(n.Value); } } }, ObserverFlags.None, false, null);

        var ep = new MediaItem { Id = "jf-9:ep7", Title = "Ozymandias", Kind = MediaKind.Episode, SourceId = "jf-9", SourceName = "J", ParentTitle = "Breaking Bad", Season = 5, Duration = 2900 };
        var track = MprisMetadata.For(ep);
        server.Publish(MprisState.Idle with { Status = "Playing", Track = track, CanPlay = true, CanPause = true, CanSeek = true, CanGoNext = true });
        server.Publish(server.State);  // nothing changed: no signal
        server.Publish(server.State with { Status = "Paused" });
        server.EmitSeeked(60_000_000);

        var all = await client.CallMethodAsync(Call(client, "org.freedesktop.DBus.Properties", "GetAll", "s", (ref MessageWriter w) => w.WriteString(MprisServer.PlayerInterface)),
            (Message m, object? _) => m.GetBodyReader().ReadDictionaryOfStringToVariantValue(), null);
        Assert.Equal("Paused", all["PlaybackStatus"].GetString());
        Assert.Equal(7_000_000, all["Position"].GetInt64());
        Assert.True(all["CanGoNext"].GetBool());
        var meta = all["Metadata"].GetDictionary<string, VariantValue>();
        Assert.Equal("Ozymandias", meta["xesam:title"].GetString());
        Assert.Equal(["Breaking Bad"], meta["xesam:artist"].GetArray<string>());
        Assert.Equal(2_900_000_000, meta["mpris:length"].GetInt64());
        Assert.Equal(track.TrackId, meta["mpris:trackid"].GetObjectPathAsString());

        var root = await client.CallMethodAsync(Call(client, "org.freedesktop.DBus.Properties", "GetAll", "s", (ref MessageWriter w) => w.WriteString(MprisServer.RootInterface)),
            (Message m, object? _) => m.GetBodyReader().ReadDictionaryOfStringToVariantValue(), null);
        Assert.Equal("Lightcone", root["Identity"].GetString());
        Assert.Equal("dev.theroben.lightcone", root["DesktopEntry"].GetString());

        await client.CallMethodAsync(Call(client, MprisServer.PlayerInterface, "PlayPause"));
        await client.CallMethodAsync(Call(client, MprisServer.PlayerInterface, "Seek", "x", (ref MessageWriter w) => w.WriteInt64(-10_000_000)));
        await client.CallMethodAsync(Call(client, MprisServer.PlayerInterface, "SetPosition", "ox", (ref MessageWriter w) => { w.WriteObjectPath(track.TrackId); w.WriteInt64(5); }));
        await client.CallMethodAsync(Call(client, MprisServer.PlayerInterface, "OpenUri", "s", (ref MessageWriter w) => w.WriteString("lightcone://play/x")));
        await client.CallMethodAsync(Call(client, MprisServer.RootInterface, "Raise"));
        await client.CallMethodAsync(Call(client, "org.freedesktop.DBus.Properties", "Set", "ssv", (ref MessageWriter w) =>
        {
            w.WriteString(MprisServer.PlayerInterface);
            w.WriteString("Volume");
            w.WriteVariantDouble(0.4);
        }));
        await client.CallMethodAsync(Call(client, "org.freedesktop.DBus.Properties", "Set", "ssv", (ref MessageWriter w) =>
        {
            w.WriteString(MprisServer.PlayerInterface);
            w.WriteString("Rate");
            w.WriteVariantDouble(100);  // out of range: ignored
        }));
        await Assert.ThrowsAsync<DBusErrorReplyException>(() => client.CallMethodAsync(Call(client, MprisServer.PlayerInterface, "Bogus")));

        await Task.Delay(300);
        lock (commands)
        {
            Assert.Equal(
                [
                    new MprisCommand(MprisCommand.PlayPause), new MprisCommand(MprisCommand.Seek, Us: -10_000_000),
                    new MprisCommand(MprisCommand.SetPosition, Us: 5, Text: track.TrackId), new MprisCommand(MprisCommand.OpenUri, Text: "lightcone://play/x"),
                    new MprisCommand(MprisCommand.Raise), new MprisCommand(MprisCommand.SetVolume, Value: 0.4),
                ], commands);
        }
        lock (changes)
        {
            Assert.Equal(2, changes.Count);
            Assert.Contains("Metadata", changes[0]);
            Assert.Equal(["PlaybackStatus"], changes[1]);
            Assert.DoesNotContain(changes, c => c.Contains("Position"));
        }
        lock (seeks)
        {
            Assert.Equal([60_000_000L], seeks);
        }

        // A second copy (one that is restarting) gets its own name rather than failing.
        using var second = await MprisServer.StartAsync(bus.Address, identity, MprisState.Idle, _ => { }, () => 0);
        Assert.Equal($"{MprisServer.BusName}.instance{Environment.ProcessId}", second.Name);
    }

    [Fact]
    public void SessionBusAddress()
    {
        Assert.Equal("unix:path=/x", MprisServer.SessionAddress(v => v == "DBUS_SESSION_BUS_ADDRESS" ? "unix:path=/x" : null, _ => false));
        Assert.Equal("unix:path=/run/user/1000/bus", MprisServer.SessionAddress(v => v == "XDG_RUNTIME_DIR" ? "/run/user/1000" : null, p => p == "/run/user/1000/bus"));
        Assert.Null(MprisServer.SessionAddress(v => v == "XDG_RUNTIME_DIR" ? "/run/user/1000" : null, _ => false));
        Assert.Null(MprisServer.SessionAddress(_ => null, _ => true));
    }
}
