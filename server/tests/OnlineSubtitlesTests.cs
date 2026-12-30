using Lightcone.Web;
using Xunit;

public class OnlineSubtitlesTests
{
    [Theory]
    [InlineData("""{"Message":"Invalid username/password"}""", "Invalid username/password")]
    [InlineData("""{"message":"Later"}""", "Later")]
    [InlineData("<html>", "")]
    [InlineData("", "")]
    [InlineData("[]", "")]
    public void ReadsThePluginsRefusal(string body, string expected) => Assert.Equal(expected, OnlineSubtitles.Message(body));
}
