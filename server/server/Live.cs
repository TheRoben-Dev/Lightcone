using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace Lightcone.Web;

/// <param name="With">The other person in the chat.</param>
/// <param name="New">The message that was written; null when something else about the chat changed (read, deleted).</param>
public sealed record LiveNews(string With, Message? New);

/// <summary>
/// Open windows of the site, by account. Each holds one connection (server-sent events) over which messages reach it
/// the moment they are written.
/// </summary>
public sealed class Live
{
    private readonly ConcurrentDictionary<Channel<LiveNews>, string> _open = new();

    public Channel<LiveNews> Join(string accountId)
    {
        // A window that stopped reading loses news instead of filling up memory; it asks again when it is back.
        var c = Channel.CreateBounded<LiveNews>(new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest });
        _open[c] = accountId;
        return c;
    }

    public void Leave(Channel<LiveNews> c) => _open.TryRemove(c, out _);

    public void Tell(string accountId, LiveNews news)
    {
        foreach (var (c, who) in _open)
        {
            if (who == accountId)
            {
                c.Writer.TryWrite(news);
            }
        }
    }

    /// <summary>Something in the chat changed, for both of them.</summary>
    public void TellBoth(string a, string b, Message? m = null)
    {
        Tell(a, new LiveNews(b, m));
        Tell(b, new LiveNews(a, m));
    }
}

public static class LiveApi
{
    /// <summary>The site takes the connection for dead, and makes a new one, when it has heard nothing for a while longer than this.</summary>
    private static readonly TimeSpan Beat = TimeSpan.FromSeconds(15);

    public static void Map(WebApplication app, ServerContext s) => app.MapGet("/api/live", async (HttpContext ctx, IOptions<JsonOptions> json) =>
    {
        var me = ((Account)ctx.Items["account"]!).Id;
        var device = ((PairedDevice)ctx.Items["device"]!).Id;
        // A server that is stopping doesn't wait for these.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, app.Lifetime.ApplicationStopping);
        ctx.Response.ContentType = "text/event-stream";
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers["X-Accel-Buffering"] = "no";
        var news = s.Live.Join(me);
        try
        {
            // Lost connections are made again after a second.
            await ctx.Response.WriteAsync("retry: 1000\n", stop.Token);
            await Write("beat", "{}");
            while (true)
            {
                LiveNews? n = null;
                using (var wait = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
                {
                    wait.CancelAfter(Beat);
                    try
                    {
                        n = await news.Reader.ReadAsync(wait.Token);
                    }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                    {
                    }
                }
                // Signed out, reset or removed since it connected: nothing more goes to this window.
                if (s.Accounts.Get(me) is not { NeedsPassword: false } account || !s.Pairing.Devices.Any(d => d.Id == device && d.AccountId == me))
                {
                    return;
                }
                if (n == null)
                {
                    await Write("beat", "{}");
                }
                else if (n.New == null || MessagesApi.Shows(account, n.New))
                {
                    var data = new { with = n.With, message = n.New == null ? null : MessagesApi.Dto(s, account, n.New) };
                    await Write("chat", JsonSerializer.Serialize(data, json.Value.SerializerOptions));
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException)
        {
            // The window closed.
        }
        finally
        {
            s.Live.Leave(news);
        }

        async Task Write(string name, string data)
        {
            await ctx.Response.WriteAsync($"event: {name}\ndata: {data}\n\n", stop.Token);
            await ctx.Response.Body.FlushAsync(stop.Token);
        }
    });
}
