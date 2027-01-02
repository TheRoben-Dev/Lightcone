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

    public static void Watch() => _timer ??= new Timer(_ => Look(StorageCheck.ReadMounts().Where(m => m.Network).Select(m => m.Target), Ask, Every, Late), null, TimeSpan.Zero, TimeSpan.FromSeconds(2));

    /// <summary>The path is on a share that isn't answering. Never waits.</summary>
    public static bool Away(string? path) => _away is { Length: > 0 } away && path is { Length: > 0 } && away.Any(a => StorageCheck.Inside(path, a));

    /// <summary>The folder is there, and can be asked things.</summary>
    public static bool Folder(string? path) => !Away(path) && Directory.Exists(path);

    public static bool File(string? path) => !Away(path) && System.IO.File.Exists(path);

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
