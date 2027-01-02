using Lightcone.Web;
using Xunit;

public class DestinationTests
{
    private static Destination D(string type, string path, long? free, bool writable = true) =>
        new(type, type, path, free, 1L << 40, false, writable);

    [Theory]
    [InlineData("Heat (1995).mkv", true)]
    [InlineData("Heat (1995).en.srt", true)]
    [InlineData("Artist/Album/01 Song.flac", false)]
    [InlineData("song.mp3", false)]
    public void Films_and_subtitles_can_be_added_but_not_music(string name, bool allowed) => Assert.Equal(allowed, Ingest.Allowed(name));

    [Fact]
    public void PicksTheFolderWithTheMostRoom()
    {
        var dests = new[] { D("movies", "/srv/lightcone/media/Movies", 20L << 30), D("movies", "/mnt/nas/Movies", 3L << 40), D("tvshows", "/mnt/disk2/TV", 9L << 40) };
        Assert.Equal("/mnt/nas/Movies", Ingest.Choose(dests, "movies", null, null)!.Path);
        Assert.Equal("/mnt/disk2/TV", Ingest.Choose(dests, "tvshows", null, null)!.Path);
        Assert.Null(Ingest.Choose(dests, "music", null, null));
    }

    [Fact]
    public void KeepsAPickOfTheRightTypeOnly()
    {
        var dests = new[] { D("movies", "/srv/lightcone/media/Movies", 20L << 30), D("movies", "/mnt/nas/Movies", 3L << 40), D("tvshows", "/mnt/disk2/TV", 9L << 40) };
        Assert.Equal("/srv/lightcone/media/Movies", Ingest.Choose(dests, "movies", "/srv/lightcone/media/Movies/", null)!.Path);
        Assert.Equal("/mnt/nas/Movies", Ingest.Choose(dests, "movies", "/mnt/disk2/TV", null)!.Path);
    }

    [Fact]
    public void ReadOnlyFoldersComeLast()
    {
        var dests = new[] { D("movies", "/mnt/ro", 9L << 40, writable: false), D("movies", "/mnt/rw", 1L << 30) };
        Assert.Equal("/mnt/rw", Ingest.Choose(dests, "movies", null, null)!.Path);
    }

    [Fact]
    public void EpisodesFollowTheirShow()
    {
        var root = Path.Combine(Path.GetTempPath(), "lc-dest-" + Guid.NewGuid().ToString("N"));
        var small = Path.Combine(root, "small");
        var big = Path.Combine(root, "big");
        Directory.CreateDirectory(Path.Combine(small, "The Bear (2022) [tvdbid-1]"));
        Directory.CreateDirectory(big);
        try
        {
            var dests = new[] { D("tvshows", small, 1L << 30), D("tvshows", big, 5L << 40) };
            Assert.Equal(small, Ingest.Choose(dests, "tvshows", null, "The Bear")!.Path);
            Assert.Equal(big, Ingest.Choose(dests, "tvshows", null, "Severance")!.Path);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("Dune.mkv", "Dune.mkv")]
    [InlineData("Shows/The Bear/Season 1/01.mkv", "The Bear/Season 1/01.mkv")]
    [InlineData("../../etc/passwd.mkv", "etc/passwd.mkv")]
    [InlineData("a\\b:c/.hidden/x.mkv", "a/b c/x.mkv")]
    public void RelativeNamesAreSafe(string name, string expected) => Assert.Equal(expected, Ingest.SafeRelative(name));

    [Theory]
    [InlineData("/x/.lightcone-incoming/The Bear/Season 2/03.mkv", "/x/.lightcone-incoming/The Bear/Season 2", "The Bear", 2, 3)]
    [InlineData("/x/.lightcone-incoming/Severance/E05.mkv", "/x/.lightcone-incoming/Severance", "Severance", 1, 5)]
    public void FilesCalledEpisodesUseTheirFolders(string path, string parent, string show, int season, int episode)
    {
        var g = Ingest.AsEpisode(NameParser.Parse(path, parent), path, parent);
        Assert.Equal("episode", g.Kind);
        Assert.Equal(show, g.Title);
        Assert.Equal(season, g.Season);
        Assert.Equal(episode, g.Episode);
    }

    [Fact]
    public void AnEpisodeWithoutANumberAsksForOne()
    {
        var g = Ingest.AsEpisode(NameParser.Parse("/x/Pilot.mkv", null), "/x/Pilot.mkv", null);
        Assert.Equal("episode", g.Kind);
        Assert.Null(g.Episode);
    }

    [Theory]
    [InlineData("The Bear (2022) [tvdbid-123]", "The Bear")]
    [InlineData("Severance", "Severance")]
    public void ShowFolderTitles(string folder, string title) => Assert.Equal(title, Ingest.ShowFolderTitle(folder));
}
