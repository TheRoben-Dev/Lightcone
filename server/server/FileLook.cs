using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Lightcone.Web;

/// <summary>What the disk says about a path. Two paths with the same <paramref name="Key"/> are one and the same file, for example through a folder that is shared twice.</summary>
/// <param name="Links">How many names the file has on its disk. More than one is a hard link, as download programs make them.</param>
public sealed record FileLook(bool Here, string Key = "", long Size = 0, uint Links = 1)
{
    /// <summary>Null when it can't be told: a NAS that is off, a folder that is closed.</summary>
    public static FileLook? At(string path)
    {
        if (Drives.Away(path))
        {
            return null;
        }
        if (!OperatingSystem.IsLinux())
        {
            return new FileInfo(path) is { Exists: true } f ? new FileLook(true, path, f.Length) : Directory.Exists(path) ? new FileLook(true, path) : new FileLook(false);
        }
        var b = new byte[256];   // struct statx, which is laid out the same everywhere
        if (statx(-100, path, 0, 0x7ff, b) != 0)
        {
            return Marshal.GetLastPInvokeError() is 2 or 20 ? new FileLook(false) : null;
        }
        long N(int at) => BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(at));
        return new FileLook(true, $"{N(32):x}:{N(40)}:{N(112)}.{BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(120))}", N(40), BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(16)));
    }

    /// <summary>Looks at all of these, for as long as it may take. What a hanging NAS doesn't answer in time is left out.</summary>
    public static async Task<IReadOnlyDictionary<string, FileLook>> AtAsync(IEnumerable<string> paths, TimeSpan patience)
    {
        var found = new System.Collections.Concurrent.ConcurrentDictionary<string, FileLook>();
        var all = paths.Where(p => p.StartsWith('/')).Distinct().ToList();
        using var late = new CancellationTokenSource(patience);
        var stop = late.Token;
        await Task.WhenAny(Task.Delay(patience), Task.Factory.StartNew(() =>
        {
            foreach (var p in all.TakeWhile(_ => !stop.IsCancellationRequested))
            {
                if (At(p) is { } look)
                {
                    found[p] = look;
                }
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
        return new Dictionary<string, FileLook>(found);
    }

    /// <summary>
    /// Leaves out paths whose file is gone while others are there, and second paths to the same file. A second name
    /// of its own on the disk (a hard link) stays: that one doesn't change along with the first.
    /// </summary>
    public static List<string> Once(IReadOnlyList<string> paths)
    {
        var looks = paths.Distinct().Select(p => (Path: p, Look: At(p))).ToList();
        if (looks.Any(x => x.Look is { Here: true }))
        {
            looks.RemoveAll(x => x.Look is { Here: false });
        }
        var seen = new HashSet<string>();
        return looks.Where(x => x.Look is not { Here: true } l || !Directory.Exists(x.Path) && l.Links > 1 || seen.Add(l.Key)).Select(x => x.Path).ToList();
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int statx(int dir, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, byte[] to);
}
