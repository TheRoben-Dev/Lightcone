using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>
/// Writing media so that nothing gets lost unnoticed. A write over NFS or SMB is only on its way when it returns: what
/// the NAS didn't take comes back as an error from a later write, from fsync, or from close, and .NET leaves out the
/// last one. So everything is written in small steps, each confirmed before the next one, which also never leaves a slow
/// NAS with gigabytes to put away at once.
/// </summary>
public static class Steady
{
    /// <summary>Confirmed at a time.</summary>
    public const int Step = 8 * 1024 * 1024;

    /// <summary>The first wait before a step is written again; twice as long after each try.</summary>
    internal static TimeSpan Pause = TimeSpan.FromSeconds(2);

    private const int Tries = 5;

    /// <summary>Linux's error number, or 0.</summary>
    public static int Errno(Exception e) => e.HResult & 0xFFFF;

    /// <summary>A connection that hung or dropped something, which can be fine again in a moment.</summary>
    private static bool Passing(Exception e) => Errno(e) is 5 or 11 or 110 or 112 or 113;

    /// <summary>Returns when the disk or NAS has all that was written to the file. Throws what went wrong since it was opened, also if the writing was done by another program.</summary>
    public static void Confirm(SafeFileHandle file)
    {
        if (OperatingSystem.IsWindows())
        {
            RandomAccess.FlushToDisk(file);
            return;
        }
        while (fsync(file) != 0)
        {
            var error = Marshal.GetLastPInvokeError();
            if (error is 22 or 95)
            {
                return;   // a file system that has nothing to confirm
            }
            if (error != 4)
            {
                throw new IOException(Marshal.GetPInvokeErrorMessage(error), error);
            }
        }
    }

    /// <summary>Lets go of what Linux remembers of a file, so that reading it asks the disk or NAS.</summary>
    public static void Forget(SafeFileHandle file)
    {
        if (OperatingSystem.IsLinux())
        {
            _ = posix_fadvise(file, 0, 0, 4);
        }
    }

    /// <summary>Puts this in the file at this place, confirmed. A step that gets lost on the way is written again a few times.</summary>
    public static async Task WriteAsync(SafeFileHandle file, ReadOnlyMemory<byte> data, long at, CancellationToken ct)
    {
        for (var n = 0; ; n++)
        {
            try
            {
                await RandomAccess.WriteAsync(file, data, at, ct);
                Confirm(file);
                return;
            }
            catch (IOException e) when (Passing(e) && n < Tries - 1)
            {
                AppLog.Warn($"write: {e.Message} at {Ingest.Gb(at)}, writing that part again");
                await Task.Delay(Pause * (1 << n), ct);
            }
            catch (IOException e) when (Passing(e))
            {
                throw new IOException($"writing at {Ingest.Gb(at)} failed {Tries} times: {e.Message}", e.HResult);
            }
        }
    }

    /// <summary>
    /// Makes a copy, then reads it back from the disk or NAS and compares it with what was read from the original.
    /// Null when every byte is the same, otherwise what differs. The original is only read.
    /// </summary>
    public static async Task<string?> CopyAsync(string from, string to, long size, Action<int>? did, Func<Task>? pause, CancellationToken ct)
    {
        var buffer = new byte[Step];
        var sums = new List<byte[]>();
        long read = 0;
        using (var src = File.OpenHandle(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan))
        using (var dst = File.OpenHandle(to, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            for (int n; (n = await FillAsync(src, buffer, read, ct)) > 0; read += n)
            {
                sums.Add(SHA256.HashData(buffer.AsSpan(0, n)));
                await WriteAsync(dst, buffer.AsMemory(0, n), read, ct);
                did?.Invoke(n);
                if (pause != null)
                {
                    await pause();
                }
            }
            Forget(dst);
        }
        if (read != size)
        {
            return $"the original gave {read:N0} bytes instead of {size:N0}";
        }
        using var back = File.OpenHandle(to, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.SequentialScan);
        Forget(back);
        var length = RandomAccess.GetLength(back);
        long at = 0, first = -1;
        var (wrong, was, now) = (0, "", "");
        for (var i = 0; ; i++)
        {
            var n = await FillAsync(back, buffer, at, ct);
            if (n == 0)
            {
                if (at == size && length == size && wrong == 0 && i == sums.Count)
                {
                    return null;
                }
                break;
            }
            var sum = SHA256.HashData(buffer.AsSpan(0, n));
            if (i >= sums.Count || !sum.AsSpan().SequenceEqual(sums[i]))
            {
                if (wrong++ == 0)
                {
                    (first, was, now) = (at, i < sums.Count ? Hex(sums[i]) : "nothing", Hex(sum));
                }
            }
            at += n;
            did?.Invoke(n);
            if (pause != null)
            {
                await pause();
            }
        }
        return (length != size || at != size ? $"it is {Math.Min(length, at):N0} bytes and the original {size:N0}" : $"it is as long as the original ({size:N0} bytes)")
            + (wrong > 0 ? $", and {wrong} of {sums.Count} parts of 8 MB differ, the first at {first:N0} bytes (checksum {now}… instead of {was}…)" : "");
    }

    private static string Hex(byte[] sum) => Convert.ToHexString(sum)[..12].ToLowerInvariant();

    private static async Task<int> FillAsync(SafeFileHandle file, Memory<byte> buffer, long at, CancellationToken ct)
    {
        var have = 0;
        while (have < buffer.Length && await RandomAccess.ReadAsync(file, buffer[have..], at + have, ct) is > 0 and var n)
        {
            have += n;
        }
        return have;
    }

    /// <summary>
    /// Gives a file another name. Where that is on another disk, it's copied and compared first, and only then does the
    /// original go. <paramref name="ready"/> runs when nothing can go wrong with the copy any more, just before the new name is taken.
    /// </summary>
    public static async Task MoveAsync(string from, string to, Action? ready, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
        {
            ready?.Invoke();
            File.Move(from, to, overwrite: false);
            return;
        }
        var dir = Path.GetDirectoryName(to)!;
        var part = Path.Combine(dir, $".lightcone-{Hex(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(to)))}.part");
        // File.Move would quietly copy to another disk itself, without looking at the result.
        if (Together(Path.GetDirectoryName(from)!, part))
        {
            Place(from);
            return;
        }
        try
        {
            var look = new FileInfo(from);
            var (size, written) = (look.Length, look.LastWriteTimeUtc);
            string? differs = null;
            for (var n = 0; n < 2 && (n == 0 || differs != null); n++)
            {
                differs = await CopyAsync(from, part, size, null, null, ct);
                if (differs != null)
                {
                    AppLog.Warn($"copy: {from} to {part}: {differs}");
                }
            }
            if (differs != null)
            {
                throw new IOException($"the copy isn’t the same as the original: {differs}");
            }
            File.SetLastWriteTimeUtc(part, written);
            Place(part);
        }
        catch
        {
            TryDelete(part);
            throw;
        }
        File.Delete(from);

        void Place(string file)
        {
            ready?.Invoke();
            if (Path.Exists(to))
            {
                throw new IOException($"there’s already a {Path.GetFileName(to)}");
            }
            if (rename(file, to) != 0)
            {
                var error = Marshal.GetLastPInvokeError();
                throw new IOException(Marshal.GetPInvokeErrorMessage(error), error);
            }
        }
    }

    /// <summary>Can a file go from the one folder to the other just by another name? Tried with an empty one.</summary>
    private static bool Together(string dir, string part)
    {
        var empty = Path.Combine(dir, $".lightcone-{Guid.NewGuid().ToString("N")[..12]}.part");
        try
        {
            File.Create(empty).Dispose();
            if (rename(empty, part) == 0)
            {
                TryDelete(part);
                return true;
            }
            var error = Marshal.GetLastPInvokeError();
            return error == 18 ? false : throw new IOException(Marshal.GetPInvokeErrorMessage(error), error);
        }
        finally
        {
            TryDelete(empty);
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int fsync(SafeFileHandle file);

    [DllImport("libc")]
    private static extern int posix_fadvise(SafeFileHandle file, long offset, long length, int advice);

    [DllImport("libc", SetLastError = true)]
    private static extern int rename([MarshalAs(UnmanagedType.LPUTF8Str)] string from, [MarshalAs(UnmanagedType.LPUTF8Str)] string to);
}

/// <summary>Files that come in over the web in pieces. Only what the disk or NAS has confirmed counts as received; the sender sends the rest again.</summary>
public sealed class Arriving
{
    private const int Step = 4 * 1024 * 1024;
    private readonly ConcurrentDictionary<string, long> _solid = new();

    /// <summary>How much of it is safely here. After a restart, the last step may not have been confirmed.</summary>
    public long Offset(string part)
    {
        var length = new FileInfo(part) is { Exists: true } f ? f.Length : 0;
        return Math.Min(length, _solid.GetOrAdd(part, _ => Math.Max(0, length - Step)));
    }

    public void Started(string part) => _solid[part] = 0;

    public void Gone(string part) => _solid.TryRemove(part, out _);

    /// <summary>Adds what comes in behind what is there. Whatever stops it, what was confirmed stays counted.</summary>
    public async Task<long> AppendAsync(string part, long from, long size, Stream body, Func<Exception> tooMuch, CancellationToken ct)
    {
        var at = Offset(part);
        if (at != from)
        {
            throw new IOException("the place to go on from has changed; try again");
        }
        using var file = File.OpenHandle(part, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        if (RandomAccess.GetLength(file) > at)
        {
            RandomAccess.SetLength(file, at);
        }
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(Step);
        try
        {
            for (var more = true; more;)
            {
                var have = 0;
                try
                {
                    while (have < Step)
                    {
                        var n = await body.ReadAsync(buffer.AsMemory(have, Step - have), ct);
                        if (n == 0)
                        {
                            more = false;
                            break;
                        }
                        if (at + have + n > size)
                        {
                            throw tooMuch();
                        }
                        have += n;
                    }
                }
                finally
                {
                    if (have > 0)
                    {
                        await Steady.WriteAsync(file, buffer.AsMemory(0, have), at, CancellationToken.None);
                        _solid[part] = at += have;
                    }
                }
            }
            return at;
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
