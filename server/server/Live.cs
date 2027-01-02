using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace Lightcone.Web;

/// <param name="Name">What the page listens for.</param>
/// <param name="Data">Made for whoever gets it, in their own library. Null: not for them.</param>
public sealed record LiveNews(string Name, Func<Account, object?> Data);

/// <summary>
/// Open windows of the site, by account. Each holds one connection (server-sent events) over which news, such
/// as a message, reaches it the moment it happens.
/// </summary>
public sealed class Live
{
    /// <summary>A window says it is there every 25 seconds. One that fell silent, such as on a phone that lost its network, may leave its connection standing for a quarter of an hour.</summary>
    private static readonly TimeSpan Silent = TimeSpan.FromSeconds(70);
    /// <summary>Loading the page again, or changing networks, isn't going offline.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(8);

    private sealed class Line(string account, string device, DateTime heard)
    {
        public readonly string Account = account, Device = device;
        public DateTime Heard = heard;
    }

    private readonly ConcurrentDictionary<Channel<LiveNews>, Line> _open = new();
    private readonly Dictionary<string, DateTime> _online = [];
    private readonly Func<DateTime> _now;
    private readonly Timer? _timer;

    public Live(Func<DateTime>? now = null, bool tick = true)
    {
        _now = now ?? (() => DateTime.UtcNow);
        _timer = tick ? new Timer(_ => Tick(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2)) : null;
    }

    /// <summary>Someone came online or went offline.</summary>
    public event Action<string>? Changed;

    /// <summary>They have the site open and in view somewhere.</summary>
    public bool Online(string accountId)
    {
        lock (_online)
        {
            return _online.ContainsKey(accountId);
        }
    }

    /// <summary>A window on this device says it is still there.</summary>
    public void Here(string accountId, string device)
    {
        foreach (var l in _open.Values.Where(l => l.Account == accountId && l.Device == device))
        {
            l.Heard = _now();
        }
        Tick();
    }

    /// <summary>Works out who is online.</summary>
    public void Tick()
    {
        var now = _now();
        List<string> changed;
        lock (_online)
        {
            var there = _open.Values.Where(l => now - l.Heard < Silent).Select(l => l.Account).ToHashSet();
            changed = there.Where(a => !_online.ContainsKey(a)).ToList();
            foreach (var a in there)
            {
                _online[a] = now;
            }
            foreach (var a in _online.Where(x => now - x.Value >= Grace).Select(x => x.Key).ToList())
            {
                _online.Remove(a);
                changed.Add(a);
            }
        }
        foreach (var a in changed)
        {
            Changed?.Invoke(a);
        }
    }

    public Channel<LiveNews> Join(string accountId, string device = "")
    {
        // A window that stopped reading loses news instead of filling up memory; it asks again when it is back.
        var c = Channel.CreateBounded<LiveNews>(new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest });
        _open[c] = new Line(accountId, device, _now());
        Tick();
        return c;
    }

    public void Leave(Channel<LiveNews> c) => _open.TryRemove(c, out _);

    /// <summary>Sends it to all of someone's open windows.</summary>
    public void Send(string accountId, string name, Func<Account, object?> data)
    {
        var news = new LiveNews(name, data);
        foreach (var (c, who) in _open)
        {
            if (who.Account == accountId)
            {
                c.Writer.TryWrite(news);
            }
        }
    }
}

public static class LiveApi
{
    /// <summary>The site takes the connection for dead, and makes a new one, when it has heard nothing for a while longer than this.</summary>
    private static readonly TimeSpan Beat = TimeSpan.FromSeconds(15);

    public static void Map(WebApplication app, ServerContext s)
    {
        // Only between people who follow each other, as with messages.
        s.Live.Changed += who =>
        {
            foreach (var f in WatchingApi.Friends(s, who))
            {
                s.Live.Send(f, "online", _ => new { });
            }
        };

        // Your friends, and whether each is online.
        app.MapGet("/api/online", (HttpContext ctx) => Results.Ok(WatchingApi.Friends(s, ((Account)ctx.Items["account"]!).Id).ToDictionary(x => x, s.Live.Online)));

        app.MapPost("/api/live/here", (HttpContext ctx) =>
        {
            s.Live.Here(((Account)ctx.Items["account"]!).Id, ((PairedDevice)ctx.Items["device"]!).Id);
            return Results.Ok();
        });

        MapLine(app, s);
    }

    private static void MapLine(WebApplication app, ServerContext s) => app.MapGet("/api/live", async (HttpContext ctx, IOptions<JsonOptions> json) =>
    {
        var me = ((Account)ctx.Items["account"]!).Id;
        var device = ((PairedDevice)ctx.Items["device"]!).Id;
        // A server that is stopping doesn't wait for these.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, app.Lifetime.ApplicationStopping);
        ctx.Response.ContentType = "text/event-stream";
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers["X-Accel-Buffering"] = "no";
        var news = s.Live.Join(me, device);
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
                else if (n.Data(account) is { } data)
                {
                    await Write(n.Name, JsonSerializer.Serialize(data, json.Value.SerializerOptions));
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
