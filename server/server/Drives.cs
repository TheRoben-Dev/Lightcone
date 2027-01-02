using System.Collections.Concurrent;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>
/// Knows which NAS doesn't answer. Asking anything of a share whose NAS is off can take minutes, or last until it's back
/// (an NFS "hard" mount), and every page that asks would hang along. One thread per share asks now and then; everyone
/// else looks here first.
/// </summary>
public static class Drives
{
    private sealed class Share
    {
        public Task? Asking;
        public DateTime Since;
        public bool Away;
    }

    private static readonly TimeSpan Every = TimeSpan.FromSeconds(10), Late = TimeSpan.FromSeconds(8);
    private static readonly ConcurrentDictionary<string, Share> Shares = new();
    private static volatile string[] _away = [];
    private static Timer? _timer;

    public static void Watch() => _timer ??= new Timer(_ => Look(StorageCheck.ReadMounts().Where(Waits).Select(m => m.Target), Ask, Every, Late), null, TimeSpan.Zero, TimeSpan.FromSeconds(2));

    /// <summary>The path is on a share that isn't answering. Never waits.</summary>
    public static bool Away(string? path) => _away is { Length: > 0 } away && path is { Length: > 0 } && away.Any(a => StorageCheck.Inside(path, a));

    /// <summary>The folder is there, and can be asked things.</summary>
    public static bool Folder(string? path) => !Away(path) && Directory.Exists(path);

    public static bool File(string? path) => !Away(path) && System.IO.File.Exists(path);

    /// <summary>Looks at something on a disk, but not for longer than a few seconds: a NAS that just went quiet isn't known to be away yet. Null when it doesn't answer.</summary>
    public static async Task<T?> SoonAsync<T>(string path, Func<T> look) where T : class
    {
        if (Away(path))
        {
            return null;
        }
        var looking = Task.Factory.StartNew(look, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            return await looking.WaitAsync(TimeSpan.FromSeconds(4));
        }
        catch (TimeoutException)
        {
            _ = looking.ContinueWith(t => t.Exception, TaskScheduler.Default);
            return null;
        }
    }

    /// <summary>Shares, and pooled or mirrored folders (mergerfs, bindfs, rclone), which can have a share behind them.</summary>
    private static bool Waits(MountPoint m) => m.Network || m.Fs.StartsWith("fuse", StringComparison.Ordinal) && m.Fs is not ("fuseblk" or "fuse.lxcfs" or "fuse.portal" or "fuse.gvfsd-fuse");

    /// <summary>Some share doesn't answer.</summary>
    public static bool AnyAway => _away.Length > 0;

    /// <summary>Jellyfin looks at the files themselves for some questions, and then hangs along with a NAS. This gives up as soon as one is known to hang.</summary>
    public static async Task<T> AnswerAsync<T>(Func<CancellationToken, Task<T>> ask, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var answer = ask(stop.Token);
        while (await Task.WhenAny(answer, Task.Delay(1000, CancellationToken.None)) != answer)
        {
            if (AnyAway)
            {
                await Task.WhenAny(answer, Task.Delay(3000, CancellationToken.None));
                stop.Cancel();
                break;
            }
        }
        try
        {
            return await answer;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && stop.IsCancellationRequested)
        {
            throw new TimeoutException("A NAS or disk isn’t answering, so this can’t be looked up right now.");
        }
    }

    private static void Ask(string mount) => _ = new DriveInfo(mount).AvailableFreeSpace;

    internal static void Look(IEnumerable<string> mounts, Action<string> ask, TimeSpan every, TimeSpan late)
    {
        lock (Shares)
        {
            var now = mounts.ToHashSet();
            foreach (var gone in Shares.Keys.Where(k => !now.Contains(k)).ToList())
            {
                Shares.TryRemove(gone, out _);
            }
            foreach (var mount in now)
            {
                var s = Shares.GetOrAdd(mount, _ => new Share());
                if (s.Asking is { IsCompleted: false })
                {
                    if (!s.Away && DateTime.UtcNow - s.Since > late)
                    {
                        s.Away = true;
                        AppLog.Warn($"storage: {mount} doesn't answer; leaving it alone until it does");
                    }
                    continue;
                }
                if (s.Away && s.Asking is { IsCompletedSuccessfully: true })
                {
                    s.Away = false;
                    AppLog.Info($"storage: {mount} answers again");
                }
                _ = s.Asking?.Exception;
                if (s.Asking == null || s.Away || DateTime.UtcNow - s.Since > every)
                {
                    s.Since = DateTime.UtcNow;
                    s.Asking = Task.Factory.StartNew(() => ask(mount), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                }
            }
            _away = Shares.Where(s => s.Value.Away).Select(s => s.Key).ToArray();
        }
    }
}
