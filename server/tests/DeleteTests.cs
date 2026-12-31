using Lightcone.Web;
using Xunit;

public class DeleteTests
{
    private static readonly string[] Roots = ["/home/me/media/Movies/", "/mnt/nas/TV"];

    [Theory]
    [InlineData("/home/me/media/Movies/Film.mkv", false, "/home/me/media/Movies", false)]              // loose in the library: only the file goes
    [InlineData("/home/me/media/Movies/movies/Film.mkv", false, "/home/me/media/Movies/movies", true)]
    [InlineData("/home/me/media/Movies/Film (2010)/Film.mkv", false, "/home/me/media/Movies/Film (2010)", true)]
    [InlineData("/mnt/nas/TV/Show", true, "/mnt/nas/TV/Show", true)]
    public void OpensOnlyTheTitlesFolder(string path, bool folder, string dir, bool whole) =>
        Assert.Equal((dir, whole), ServerApi.DeleteScope(path, folder, Roots));
}
