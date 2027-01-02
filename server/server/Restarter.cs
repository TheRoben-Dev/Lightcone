using System.Text.Json;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>
/// Restarts Jellyfin alone and keeps an eye on it until it is back. It asks Jellyfin itself first; when that
/// doesn't answer, or stays as it was, the host helper restarts its container.
/// </summary>
public sealed class Restarter(JellyfinAdmin jellyfin, HostHelper helper)
{
    private readonly object _gate = new();
    private bool _busy;

    /// <summary>How often it looks.</summary>
    public TimeSpan Beat { get; init; } = TimeSpan.FromSeconds(1);
    /// <summary>How long Jellyfin may take to go down after it was asked.</summary>
    public TimeSpan Going { get; init; } = TimeSpan.FromSeconds(40);
    /// <summary>How long it may take to come back.</summary>
    public TimeSpan Coming { get; init; } = TimeSpan.FromMinutes(5);

    public bool Busy { get { lock (_gate) { return _busy; } } }
    public DateTime? Since { get; private set; }
    /// <summary>When the last restart was over.</summary>
    public DateTime? Ended { get; private set; }
    /// <summary>Why the last one didn't work.</summary>
    public string? Error { get; private set; }

    /// <summary>False when one is under way already.</summary>
    public bool Start()
    {
        lock (_gate)
        {
            if (_busy)
            {
                return false;
            }
            (_busy, Since, Ended, Error) = (true, DateTime.UtcNow, null, null);
        }
        _ = Task.Run(async () =>
        {
            string? error;
            try
            {
                error = await RestartAsync();
            }
            catch (Exception e)
            {
                AppLog.Warn($"server: restarting Jellyfin: {e.GetType().Name}: {e.Message}");
                error = "Restarting didn’t work. Lightcone’s log says more.";
            }
            lock (_gate)
            {
                (_busy, Ended, Error) = (false, DateTime.UtcNow, error);
            }
            AppLog.Info(error == null ? "server: Jellyfin is back after its restart" : $"server: Jellyfin’s restart: {error}");
        });
        return true;
    }

    private async Task<string?> RestartAsync()
    {
        var asked = false;
        if (await UpAsync())
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                await jellyfin.RestartAsync(cts.Token);
                asked = true;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
            {
                AppLog.Warn($"server: Jellyfin didn't take the restart: {e.Message}");
            }
        }
        if (!asked || !await WaitAsync(false, Going))
        {
            if (!helper.Available)
            {
                return "Jellyfin doesn’t react, and the host helper that could restart it isn’t installed.";
            }
            try
            {
                await helper.CallAsync("jellyfin.restart", timeout: TimeSpan.FromMinutes(3));
            }
            catch (HostHelperException e)
            {
                return e.Message == "Unknown command." ? "Jellyfin doesn’t react, and the host helper is too old to restart it. Update Lightcone Server first." : e.Message;
            }
        }
        return await WaitAsync(true, Coming) ? null : "Jellyfin hasn’t come back yet. Its log says what it is doing.";
    }

    private async Task<bool> WaitAsync(bool up, TimeSpan patience)
    {
        for (var until = DateTime.UtcNow + patience; DateTime.UtcNow < until; await Task.Delay(Beat))
        {
            if (await UpAsync() == up)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>While it starts, Jellyfin answers everything with 503.</summary>
    private async Task<bool> UpAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await jellyfin.SystemInfoAsync(cts.Token);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            return false;
        }
    }
}
