using Lightcone.Web;
using Xunit;

public sealed class UploadHomeTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("lc-home-").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    private string Dir(params string[] parts) => Directory.CreateDirectory(Path.Combine([_root, .. parts])).FullName;
    private string Film(string dir, string name, int size = 10)
    {
        var f = Path.Combine(Dir(dir.Split('/')), name);
        File.WriteAllBytes(f, new byte[size]);
        return f;
    }
    private static Destination D(string type, string path, long free = 1L << 40, bool writable = true) => new(type, type, path, free, 1L << 41, false, writable);
    private static NameGuess Movie(string title, int? year) => new("movie", title, year, null, null, null, null);
    private static NameGuess Episode(string title, int s, int e) => new("episode", title, null, s, e, null, null);

    [Fact]
    public void Everything_goes_to_the_upload_location_even_when_another_disk_has_more_room()
    {
        var home = new UploadHome("/nas/Uploads", "/nas/Uploads/Movies", "/nas/Uploads/Shows", null);
        var dests = new[] { D("movies", "/big/Movies", 9L << 40), D("movies", home.Movies), D("tvshows", home.Shows) };
        Assert.Equal(home.Movies, Ingest.AtHome(dests, home, "movies", null, _ => "1")!.Path);
        Assert.Equal(home.Shows, Ingest.AtHome(dests, home, "tvshows", "Severance", _ => "1")!.Path);
        Assert.Null(Ingest.AtHome(dests[..1], home, "movies", null, _ => "1"));   // never the other one instead
    }

    [Fact]
    public void An_episode_joins_its_show_only_on_the_same_drive()
    {
        var home = new UploadHome(Dir("nas", "Uploads"), Dir("nas", "Uploads", "Movies"), Dir("nas", "Uploads", "Shows"), null);
        var (near, far) = (Dir("nas", "tv"), Dir("local", "tv"));
        Dir("nas", "tv", "The Bear (2022)");
        Dir("local", "tv", "Severance (2022)");
        var dests = new[] { D("tvshows", far), D("tvshows", near), D("tvshows", home.Shows) };
        string Drive(string p) => p.Contains("/nas/") ? "nas" : "local";
        Assert.Equal(near, Ingest.AtHome(dests, home, "tvshows", "The Bear", Drive)!.Path);
        Assert.Equal(home.Shows, Ingest.AtHome(dests, home, "tvshows", "Severance", Drive)!.Path);
        Assert.Equal(home.Shows, Ingest.AtHome([D("tvshows", near, writable: false), dests[2]], home, "tvshows", "The Bear", Drive)!.Path);
    }

    [Fact]
    public void Finds_a_film_that_is_already_in_another_folder()
    {
        var d = new[] { D("movies", Dir("m")), D("tvshows", Dir("t")) };
        Film("m/Heat.1995.1080p.BluRay", "trailer.mkv");
        var heat = Film("m/Heat.1995.1080p.BluRay", "heat.mkv", 5000);
        var loose = Film("m", "Dune (2021).mkv");
        Film("m/Dune (1984) [tmdbid-841]", "Dune (1984).mkv");
        Film("t/Heat (1995)", "Heat - S01E01.mkv");
        Assert.Equal([heat], Ingest.Elsewhere(d, "/x", Movie("Heat", 1995), "Heat", 1995));
        Assert.Equal([loose], Ingest.Elsewhere(d, "/x", Movie("Dune", 2021), "Dune", 2021));
        Assert.Empty(Ingest.Elsewhere(d, "/x", Movie("Heat", 2013), "Heat", 2013));
        Assert.Empty(Ingest.Elsewhere(d, Path.GetDirectoryName(heat)!, Movie("Heat", 1995), "Heat", 1995));
    }

    [Fact]
    public void Finds_an_episode_that_is_already_in_another_folder()
    {
        var d = new[] { D("tvshows", Dir("t")) };
        var two = Film("t/The Bear (2022)/Season 01", "The Bear - S01E02-E03.mkv");
        Film("t/The Bear (2022)/Season 02", "The Bear - S02E03.mkv");
        Assert.Equal([two], Ingest.Elsewhere(d, "/x", Episode("The Bear", 1, 3), "The Bear", 2022));
        Assert.Empty(Ingest.Elsewhere(d, "/x", Episode("The Bear", 1, 4), "The Bear", 2022));
    }

    [Fact]
    public void An_episode_goes_into_the_folders_its_show_already_has()
    {
        var t = Dir("t");
        Dir("t", "The Bear (2022)", "Season 1");
        Dir("t", "Battlestar Galactica (1978)");
        Assert.Equal($"{t}/The Bear (2022)/Season 1", Ingest.SeasonFolder(t, "The Bear (2022) [tvdbid-1]", "The Bear", 2022, 1));
        Assert.Equal($"{t}/The Bear (2022)/Season 02", Ingest.SeasonFolder(t, "The Bear", "The Bear", null, 2));
        Assert.Equal($"{t}/Battlestar Galactica (2004)/Specials", Ingest.SeasonFolder(t, "Battlestar Galactica (2004)", "Battlestar Galactica", 2004, 0));
    }

    [Fact]
    public void Uses_the_folders_that_are_there_whatever_their_capitals()
    {
        Dir("nas", "uploads", "TV");
        Assert.Equal(Path.Combine(_root, "nas", "uploads"), UploadsApi.Child(Path.Combine(_root, "nas"), "Uploads"));
        Assert.EndsWith("/TV", UploadsApi.Child(Path.Combine(_root, "nas", "uploads"), "Shows", "TV Shows", "TV"));
        Assert.EndsWith("/uploads/Movies", UploadsApi.Child(Path.Combine(_root, "nas", "uploads"), "Movies"));
    }
}
