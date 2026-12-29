using Lightcone.Core;
using Lightcone.Host;
using Lightcone.Host.Library;
using Xunit;

namespace Lightcone.Core.Tests;

/// <summary>0.13.1: folders added on the Sources page (movies, TV shows, videos) and the folder browser.</summary>
public class FolderSourceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lightcone-folders-" + Guid.NewGuid().ToString("N")[..8]);

    public FolderSourceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData("Lantern Street/Season 1/Lantern Street S01E02 - Lamplighters.mkv", "Lantern Street", 1, 2, "Lamplighters")]
    [InlineData("The Office (US)/Season 03/The.Office.US.S03E10.720p.mkv", "The Office (US)", 3, 10, null)]
    [InlineData("Quiet Signal/Quiet Signal - 1x02 - Static.mp4", "Quiet Signal", 1, 2, "Static")]
    [InlineData("Quiet Signal/Specials/Quiet Signal S00E01.mkv", "Quiet Signal", 0, 1, null)]
    [InlineData("Dark/Staffel 2/05 - Lost and Found.mkv", "Dark", 2, 5, "Lost and Found")]
    [InlineData("Planet/Season 2/Episode 4.mkv", "Planet", 2, 4, null)]
    [InlineData("Severance.S02E01.Hello.Ms.Cobel.2160p.mkv", "Severance", 2, 1, "Hello Ms Cobel")]
    [InlineData("loose clip.mkv", "Shows", null, null, "loose clip")]
    public void EpisodesAreReadFromTheirNames(string rel, string show, int? season, int? episode, string? title)
    {
        var e = LocalFolderSource.ParseEpisode(rel, "Shows");
        Assert.Equal(show, e.Show);
        Assert.Equal(season, e.Season);
        Assert.Equal(episode, e.Episode);
        Assert.Equal(title, e.Title);
    }

    [Fact]
    public void ShowsFolderGroupsEpisodesIntoShowsAndSeasons()
    {
        var folder = new LocalFolder("/tv", "TV", LocalFolder.Shows);
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var files = new List<(string, DateTime)>
        {
            ("/tv/Lantern Street (2022)/Season 1/Lantern Street S01E01 - Pilot.mkv", t),
            ("/tv/Lantern Street (2022)/Season 1/Lantern Street S01E02.mkv", t.AddDays(1)),
            ("/tv/Lantern Street (2022)/Season 2/Lantern Street S02E01 - New.mkv", t.AddDays(2)),
            ("/tv/Quiet Signal/Quiet Signal - 1x01.mkv", t),
        };
        var images = new HashSet<string> { "/tv/Lantern Street (2022)/poster.jpg" };
        var items = LocalFolderSource.BuildItems(folder, "local-t", files, images);
        var shows = items.Where(i => i.Kind == MediaKind.Show).OrderBy(s => s.Title).ToList();
        Assert.Equal(["Lantern Street", "Quiet Signal"], shows.Select(s => s.Title));
        var lantern = shows[0];
        Assert.Equal(2022, lantern.Year);
        Assert.Equal("2 seasons", lantern.Subtitle);
        Assert.Equal("/tv/Lantern Street (2022)/poster.jpg", lantern.Poster);
        Assert.Equal(t.AddDays(2), lantern.Added);
        var eps = items.Where(i => i.ParentId == lantern.Id).ToList();
        Assert.Equal(3, eps.Count);
        Assert.All(eps, e => Assert.Equal(MediaKind.Episode, e.Kind));
        Assert.Contains(eps, e => e is { Season: 1, Index: 2, Title: "Episode 2" });
        Assert.Contains(eps, e => e is { Season: 2, Index: 1, Title: "New", Subtitle: "Lantern Street · S2 · E1" });

        // Through the library: seasons in order, play starts at S1E1.
        var lib = new MediaLibrary(new ProgressStore(Path.Combine(_root, "p.json")));
        lib.Add(new StaticSource("local-t", items));
        Assert.Equal(["Season 1", "Season 2"], lib.Seasons(lantern).Select(s => s.Title));
        Assert.Equal("Pilot", lib.NextToPlay(lantern)!.Title);
    }

    [Fact]
    public void MoviesInTheirOwnFolderAreNamedByIt()
    {
        var folder = new LocalFolder("/m", "Films", LocalFolder.Movies);
        var t = DateTime.UtcNow;
        var files = new List<(string, DateTime)>
        {
            ("/m/Heat (1995)/HEAT_DISC1.mkv", t),
            ("/m/Blade.Runner.1982.1080p.mkv", t),
            ("/m/Collections/Alien (1979).mkv", t),
            ("/m/Collections/Aliens (1986).mkv", t),
        };
        var images = new HashSet<string> { "/m/Heat (1995)/folder.jpg", "/m/Blade.Runner.1982.1080p.jpg" };
        var items = LocalFolderSource.BuildItems(folder, "local-m", files, images);
        var heat = Assert.Single(items, i => i.Title == "Heat");
        Assert.Equal(1995, heat.Year);
        Assert.Equal("/m/Heat (1995)/folder.jpg", heat.Poster);
        var br = Assert.Single(items, i => i.Title == "Blade Runner");
        Assert.Equal("/m/Blade.Runner.1982.1080p.jpg", br.Poster);
        Assert.Contains(items, i => i is { Title: "Alien", Year: 1979 });
        Assert.Contains(items, i => i is { Title: "Aliens", Year: 1986 });
        Assert.All(items, i => Assert.Equal(MediaKind.Movie, i.Kind));
    }

    [Fact]
    public void PracticeFolderScansIntoMoviesAndShows()
    {
        var (movies, shows) = PracticeFolder.Create(Path.Combine(_root, "practice"));
        var m = new LocalFolderSource(new LocalFolder(movies, "Practice movies", LocalFolder.Movies), Path.Combine(_root, "idx"));
        m.ScanNow();
        Assert.Equal(["Glass Harbor", "Night Ferry", "Paper Moons", "The Long Signal"], m.Items.Select(i => i.Title).Order());
        var s = new LocalFolderSource(new LocalFolder(shows, "Practice shows", LocalFolder.Shows), Path.Combine(_root, "idx"));
        s.ScanNow();
        Assert.Equal(["Lantern Street", "Quiet Signal"], s.Items.Where(i => i.Kind == MediaKind.Show).Select(i => i.Title).Order());
        Assert.Equal(8, s.Items.Count(i => i.Kind == MediaKind.Episode));
        Assert.Contains(s.Items, i => i is { Kind: MediaKind.Episode, Season: 0, Title: "Making Of" });
        // A valid YUV4MPEG stream.
        var first = Directory.EnumerateFiles(movies, "*.y4m", SearchOption.AllDirectories).First();
        using var r = new StreamReader(first);
        Assert.StartsWith("YUV4MPEG2 W256 H144", r.ReadLine());
        // Made again only where files are missing.
        var before = File.GetLastWriteTimeUtc(first);
        PracticeFolder.Create(Path.Combine(_root, "practice"));
        Assert.Equal(before, File.GetLastWriteTimeUtc(first));
    }

    [Fact]
    public void FoldersAreAddedEditedAndRemoved()
    {
        var home = Path.Combine(_root, "home");
        Directory.CreateDirectory(home);
        var paths = new AppPaths(v => v switch { "HOME" => home, "XDG_RUNTIME_DIR" => Path.Combine(home, "run"), "APPDATA" or "LOCALAPPDATA" => home, _ => null });
        var host = new AppHost(paths, systemDefaults: _ => null);
        var films = new LocalFolder(Path.Combine(_root, "films"), "Films", LocalFolder.Movies);
        var tv = new LocalFolder(Path.Combine(_root, "tv"), "TV", LocalFolder.Shows);
        host.SaveFolder(films);
        host.SaveFolder(tv);
        Assert.Equal([films, tv], host.Settings.LocalFolders);
        Assert.Equal(2, host.Folders.Count);
        Assert.Equal(films, host.FolderAt(films.Path + Path.DirectorySeparatorChar));

        // Renamed: same place in the list, same source id (progress and watched state stay).
        var id = host.Folders[0].Id;
        var renamed = films with { Name = "Movies", Kind = LocalFolder.Movies };
        host.SaveFolder(renamed, films);
        Assert.Equal([renamed, tv], host.Settings.LocalFolders);
        Assert.Equal(id, host.Folders.Single(f => f.Folder == renamed).Id);
        Assert.Contains(host.Library.Sources, s => s.Id == id && s.Name == "Movies");

        // Adding a path that's there already replaces it rather than listing it twice.
        host.SaveFolder(tv with { Name = "Shows" });
        Assert.Equal(2, host.Settings.LocalFolders.Count);

        host.RemoveFolder(renamed);
        Assert.Single(host.Settings.LocalFolders);
        Assert.DoesNotContain(host.Library.Sources, s => s.Id == id);
        var again = new AppHost(paths, systemDefaults: _ => null);
        Assert.Equal("Shows", Assert.Single(again.Settings.LocalFolders).Name);
    }

    [Fact]
    public void KindsFromSettingsAndDefaults()
    {
        Assert.Equal(LocalFolder.Shows, LocalFolder.NormalizeKind("TV Shows"));
        Assert.Equal(LocalFolder.Shows, LocalFolder.NormalizeKind("series"));
        Assert.Equal(LocalFolder.Movies, LocalFolder.NormalizeKind("Films"));
        Assert.Equal(LocalFolder.Videos, LocalFolder.NormalizeKind("music"));
        Assert.Equal(LocalFolder.Videos, LocalFolder.NormalizeKind(null));
        Assert.Equal(LocalFolder.Shows, FolderPlaces.GuessKind("/mnt/nas/TV Shows"));
        Assert.Equal(LocalFolder.Movies, FolderPlaces.GuessKind("/mnt/nas/Films"));
        Assert.Equal(LocalFolder.Videos, FolderPlaces.GuessKind("/home/deck/Videos/Clips"));
    }

    [Fact]
    public void NetworkMountsAndShareNames()
    {
        const string mounts = """
            proc /proc proc rw 0 0
            //nas/films /mnt/nas\040films cifs rw,vers=3.0 0 0
            nas:/export/tv /srv/tv nfs4 rw 0 0
            /dev/sda1 / ext4 rw 0 0
            gvfsd-fuse /run/user/1000/gvfs fuse.gvfsd-fuse rw 0 0
            """;
        var shares = FolderPlaces.NetworkMounts(mounts).ToList();
        Assert.Equal([("/mnt/nas films", "SMB share"), ("/srv/tv", "NFS share")], shares);
        Assert.Equal("films on nas.local", FolderPlaces.GvfsName("smb-share:server=nas.local,share=films"));
        Assert.Equal("nas", FolderPlaces.GvfsName("sftp:host=nas"));
    }

    [Fact]
    public void PlacesListHomeAndThePracticeFolder()
    {
        var home = Path.Combine(_root, "h");
        Directory.CreateDirectory(Path.Combine(home, "Videos"));
        var paths = new AppPaths(v => v switch { "HOME" => home, "USERPROFILE" => home, _ => null });
        var places = FolderPlaces.List(paths, Path.Combine(_root, "practice"), mounts: "");
        Assert.Equal("Home", places[0].Name);
        Assert.Contains(places, p => p.Name == "Videos" && p.Kind == "home");
        Assert.Equal("practice", places[^1].Kind);
        Assert.DoesNotContain(places, p => p.Name == "Downloads");  // not there: not offered
    }

    [Fact]
    public void BrowsingUpAndTypedPaths()
    {
        Directory.CreateDirectory(Path.Combine(_root, "b", "Season 10"));
        Directory.CreateDirectory(Path.Combine(_root, "b", "Season 2"));
        Directory.CreateDirectory(Path.Combine(_root, "b", ".hidden"));
        Assert.Equal(["Season 2", "Season 10"], FolderPlaces.Children(Path.Combine(_root, "b")).Select(c => c.Name));
        Assert.Empty(FolderPlaces.Children(Path.Combine(_root, "missing")));
        Assert.Equal(_root, FolderPlaces.Parent(Path.Combine(_root, "b")));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Null(FolderPlaces.Parent("/"));
            Assert.Equal("/", FolderPlaces.Parent("/mnt"));
            Assert.Equal("/home/me/Videos", FolderPlaces.Normalize("~/Videos/", "/home/me"));
            Assert.Equal("/mnt/nas films", FolderPlaces.Normalize("\"/mnt/nas films\"", "/home/me"));
            Assert.Equal("/srv", FolderPlaces.Normalize("file:///srv", "/home/me"));
            Assert.Null(FolderPlaces.Normalize("smb://nas/films", "/home/me"));
            Assert.Null(FolderPlaces.Normalize("relative", "/home/me"));
        }
        else
        {
            Assert.Null(FolderPlaces.Parent(@"C:\"));
            Assert.Equal(@"\\nas\films", FolderPlaces.Normalize("smb://nas/films", @"C:\Users\me"));
        }
    }

    private sealed class StaticSource(string id, IReadOnlyList<MediaItem> items) : IMediaSource
    {
        public string Id => id;
        public string Name => "Static";
        public string Type => "Folder";
        public IReadOnlyList<MediaItem> Items => items;
        public event Action? Changed;
        public Task RefreshAsync(CancellationToken ct = default)
        {
            Changed?.Invoke();
            return Task.CompletedTask;
        }
    }
}
