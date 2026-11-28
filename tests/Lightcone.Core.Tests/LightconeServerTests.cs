using Lightcone.Host.Jellyfin;
using Lightcone.Host.Library;
using Lightcone.Host.Server;
using Xunit;

namespace Lightcone.Core.Tests;

public class LightconeServerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lightcone-ls-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("192.168.1.20", "http://192.168.1.20:8650")]
    [InlineData(" lightcone.local/ ", "http://lightcone.local:8650")]
    [InlineData("192.168.1.20:9000", "http://192.168.1.20:9000")]
    [InlineData("https://tv.example.com", "https://tv.example.com")]
    [InlineData("http://box:8650/", "http://box:8650")]
    [InlineData("https://example.com/lightcone", "https://example.com/lightcone")]
    public void Addresses_get_the_default_port_only_when_nothing_is_typed(string typed, string url) =>
        Assert.Equal(url, LightconeServerLink.NormalizeUrl(typed));

    [Fact]
    public void Nonsense_is_refused() => Assert.Throws<ArgumentException>(() => LightconeServerLink.NormalizeUrl("ftp://x"));

    /// <summary>
    /// Against a running server (LIGHTCONE_SERVER_TEST_URL, user LIGHTCONE_SERVER_TEST_USER/_PASSWORD,
    /// CI's integration job sets them): sign in, load the library through the proxy, and switch profile.
    /// </summary>
    [Fact]
    public async Task Signs_in_and_loads_the_library_from_a_real_server()
    {
        var url = Environment.GetEnvironmentVariable("LIGHTCONE_SERVER_TEST_URL");
        if (string.IsNullOrEmpty(url))
        {
            return;
        }
        var lib = new MediaLibrary(new ProgressStore(Path.Combine(_dir, "data", "progress.json")));
        var jf = new JellyfinService(lib, Path.Combine(_dir, "config"), Path.Combine(_dir, "data"));
        var link = new LightconeServerLink(Path.Combine(_dir, "config"), jf);
        var hello = await link.HelloAsync(url);
        Assert.False(hello.Setup);
        await Assert.ThrowsAsync<LightconeServerException>(() => link.LoginAsync(hello.Url, Environment.GetEnvironmentVariable("LIGHTCONE_SERVER_TEST_USER")!, "wrong-password", "tests"));
        var c = await link.LoginAsync(hello.Url, Environment.GetEnvironmentVariable("LIGHTCONE_SERVER_TEST_USER")!, Environment.GetEnvironmentVariable("LIGHTCONE_SERVER_TEST_PASSWORD")!, "tests");
        var source = await link.ConnectAsync(c);
        Assert.True(source.Online, source.Status);
        Assert.Same(source, link.Source);
        if (int.TryParse(Environment.GetEnvironmentVariable("LIGHTCONE_SERVER_TEST_MIN_ITEMS"), out var min))
        {
            Assert.True(source.Items.Count(i => i.Kind is MediaKind.Movie or MediaKind.Show) >= min, $"expected {min}+ titles, got {source.Items.Count}");
        }
        var profiles = await link.ProfilesAsync();
        Assert.Contains(profiles, p => p.Id == c.Account.Id);
        // A fresh link reads the saved pairing back.
        Assert.Equal(c.Account.Id, new LightconeServerLink(Path.Combine(_dir, "config"), jf).State?.AccountId);
        link.Forget();
        Assert.Null(link.State);
        Assert.Empty(jf.Sources);
    }
}
