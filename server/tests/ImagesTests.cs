using Lightcone.Host.Plex;
using Lightcone.Web;
using Xunit;

public class ImagesTests
{
    private static string Id(string uri, string token, string thumb, int w = 400) =>
        Images.Identity(PlexSource.PhotoUrl(uri, token, thumb, w, 600));

    [Fact]
    public void APlexCoverKeepsItsNameWhenTheServerIsReachedAnotherWay()
    {
        var home = Id("http://192.168.0.10:32400", "one", "/library/metadata/12/thumb/1700000000");
        Assert.Equal(home, Id("https://plex.example:443", "two", "/library/metadata/12/thumb/1700000000"));
        Assert.DoesNotContain("one", home);
    }

    [Fact]
    public void AChangedOrDifferentPictureGetsAnotherName()
    {
        var a = Id("http://a", "t", "/library/metadata/12/thumb/1700000000");
        Assert.NotEqual(a, Id("http://a", "t", "/library/metadata/12/thumb/1700000001"));
        Assert.NotEqual(a, Id("http://a", "t", "/library/metadata/13/thumb/1700000000"));
        Assert.NotEqual(a, Id("http://a", "t", "/library/metadata/12/thumb/1700000000", 800));
    }

    [Fact]
    public void PicturesWithoutATimeKeepTheirFullAddress()
    {
        Assert.NotEqual(Id("http://a", "t", "/:/resources/movie.png"), Id("http://b", "t", "/:/resources/movie.png"));
        Assert.Equal("https://image.tmdb.org/t/p/w500/x.jpg", Images.Identity("https://image.tmdb.org/t/p/w500/x.jpg"));
    }
}
