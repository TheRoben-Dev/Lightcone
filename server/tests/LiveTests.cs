using Lightcone.Web;
using Xunit;

public sealed class LiveTests
{
    private DateTime _now = new(2027, 1, 2, 20, 0, 0, DateTimeKind.Utc);
    private readonly Live _live;
    private readonly List<string> _news = [];

    public LiveTests()
    {
        _live = new Live(() => _now, tick: false);
        _live.Changed += a => _news.Add(a + (_live.Online(a) ? " on" : " off"));
    }

    private void Pass(double seconds)
    {
        _now += TimeSpan.FromSeconds(seconds);
        _live.Tick();
    }

    [Fact]
    public void Online_while_a_window_is_open_and_told_once()
    {
        Assert.False(_live.Online("ann"));
        var pc = _live.Join("ann", "pc");
        var phone = _live.Join("ann", "phone");
        Assert.True(_live.Online("ann"));
        Assert.False(_live.Online("bo"));
        _live.Leave(pc);
        Pass(20);
        Assert.True(_live.Online("ann"));
        _live.Leave(phone);
        Pass(20);
        Assert.False(_live.Online("ann"));
        Assert.Equal(["ann on", "ann off"], _news);
    }

    [Fact]
    public void Loading_the_page_again_is_not_going_offline()
    {
        var c = _live.Join("ann", "pc");
        Pass(2);
        _live.Leave(c);
        Pass(3);
        _live.Join("ann", "pc");
        Pass(30);
        Assert.Equal(["ann on"], _news);
    }

    [Fact]
    public void A_window_that_fell_silent_is_offline_until_it_speaks()
    {
        _live.Join("ann", "phone");
        for (var i = 0; i < 6; i++)
        {
            Pass(25);
            _live.Here("ann", "phone");
        }
        Assert.Equal(["ann on"], _news);
        for (var i = 0; i < 45; i++)
        {
            Pass(2);
        }
        Assert.False(_live.Online("ann"));
        _live.Here("ann", "phone");
        Assert.True(_live.Online("ann"));
        _live.Here("bo", "phone");
        Assert.False(_live.Online("bo"));
    }
}
