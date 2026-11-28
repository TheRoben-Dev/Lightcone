using Lightcone.Web;
using Xunit;

public class NameParserTests
{
    [Theory]
    [InlineData("Big.Buck.Bunny.2008.1080p.BluRay.x264.mkv", "Big Buck Bunny", 2008, "1080p")]
    [InlineData("Sintel (2010) 2160p.mkv", "Sintel", 2010, "2160p")]
    [InlineData("2001.A.Space.Odyssey.1968.REMASTERED.mkv", "2001 A Space Odyssey", 1968, null)]
    [InlineData("Blade Runner 2049 (2017).mkv", "Blade Runner 2049", 2017, null)]
    [InlineData("[Group] Arrival.2016.WEB-DL.mkv", "Arrival", 2016, null)]
    public void Movies(string file, string title, int year, string? quality)
    {
        var g = NameParser.Parse(file, null);
        Assert.Equal("movie", g.Kind);
        Assert.Equal(title, g.Title);
        Assert.Equal(year, g.Year);
        Assert.Equal(quality, g.Quality);
    }

    [Theory]
    [InlineData("The.Office.US.S02E03.720p.WEB.mkv", "The Office US", 2, 3, null)]
    [InlineData("Severance.S01E01E02.mkv", "Severance", 1, 1, 2)]
    [InlineData("Severance S01E01-02 1080p.mkv", "Severance", 1, 1, 2)]
    [InlineData("Severance S01E09-1080p.mkv", "Severance", 1, 9, null)]
    [InlineData("doctor.who.2005.s10e05.mkv", "doctor who", 10, 5, null)]
    [InlineData("Fargo 3x04.mkv", "Fargo", 3, 4, null)]
    public void Episodes(string file, string show, int season, int episode, int? end)
    {
        var g = NameParser.Parse(file, null);
        Assert.Equal("episode", g.Kind);
        Assert.Equal(show, g.Title);
        Assert.Equal(season, g.Season);
        Assert.Equal(episode, g.Episode);
        Assert.Equal(end, g.EpisodeEnd);
    }

    [Fact]
    public void EpisodeTitleFromFolder()
    {
        var g = NameParser.Parse("S01E04.mkv", "/inbox/Andor Season 1");
        Assert.Equal("Andor", g.Title);
        Assert.Equal(4, g.Episode);
    }

    [Theory]
    [InlineData("AC/DC: Live?", "AC DC Live")]
    [InlineData("Mission: Impossible", "Mission Impossible")]
    public void SafeNames(string name, string safe) => Assert.Equal(safe, NameParser.Safe(name));
}
