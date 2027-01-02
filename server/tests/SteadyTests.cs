using System.Diagnostics;
using Lightcone.Web;
using Xunit;

public sealed class SteadyTests : IDisposable
{
    private readonly string _here = Directory.CreateTempSubdirectory("lc-steady-").FullName;
    private readonly string _far = Directory.CreateDirectory($"/dev/shm/lc-steady-{Guid.NewGuid():N}").FullName;   // another disk

    public void Dispose()
    {
        Directory.Delete(_here, true);
        Directory.Delete(_far, true);
    }

    private string Film(int size = 20_000_001)
    {
        var file = Path.Combine(_here, "film.mkv");
        var data = new byte[size];
        new Random(1).NextBytes(data);
        File.WriteAllBytes(file, data);
        return file;
    }

    /// <summary>Another program doesn't mind our locks, as a NAS that lost something doesn't.</summary>
    private static void Spoil(string file, long at)
    {
        using var p = Process.Start(new ProcessStartInfo("dd") { ArgumentList = { "if=/dev/zero", $"of={file}", "bs=1000", "count=1", $"seek={at / 1000}", "conv=notrunc", "status=none" } })!;
        p.WaitForExit();
    }

    [Fact]
    public async Task A_copy_is_read_back_and_what_differs_is_said()
    {
        var (from, to) = (Film(), Path.Combine(_far, "film.mkv"));
        Assert.Null(await Steady.CopyAsync(from, to, 20_000_001, null, null, default));
        Assert.Equal(File.ReadAllBytes(from), File.ReadAllBytes(to));

        long seen = 0;
        var holes = await Steady.CopyAsync(from, to, 20_000_001, n =>
        {
            if ((seen += n) == 20_000_001)
            {
                Spoil(to, 9_000_000);
            }
        }, null, default);
        Assert.StartsWith("it is as long as the original (20,000,001 bytes), and 1 of 3 parts of 8 MB differ, the first at 8,388,608 bytes", holes);

        seen = 0;
        var shorter = await Steady.CopyAsync(from, to, 20_000_001, n =>
        {
            if ((seen += n) == 20_000_001)
            {
                using var p = Process.Start("truncate", ["-s", "19000000", to])!;
                p.WaitForExit();
            }
        }, null, default);
        Assert.StartsWith("it is 19,000,000 bytes and the original 20,000,001", shorter);
        Assert.StartsWith("the original gave 20,000,001 bytes", await Steady.CopyAsync(from, to, 5, null, null, default));
        Assert.Equal(20_000_001, new FileInfo(from).Length);
    }

    [Fact]
    public async Task To_another_disk_the_original_goes_last_and_nothing_is_written_over()
    {
        var (from, to) = (Film(), Path.Combine(_far, "Film (2001).mkv"));
        File.WriteAllText(to, "older");
        await Assert.ThrowsAsync<IOException>(() => Steady.MoveAsync(from, to, null, default));
        Assert.Equal("older", File.ReadAllText(to));
        Assert.True(File.Exists(from));
        Assert.Single(Directory.EnumerateFileSystemEntries(_far));

        var ready = false;
        await Steady.MoveAsync(from, to, () =>
        {
            ready = File.Exists(from) && Directory.EnumerateFiles(_far, ".lightcone-*").Single() is var part && new FileInfo(part).Length == 20_000_001;
            File.Delete(to);
        }, default);
        Assert.True(ready);
        Assert.False(File.Exists(from));
        Assert.Equal([to], Directory.EnumerateFileSystemEntries(_far));

        // On the same disk it only gets another name.
        await Steady.MoveAsync(to, Path.Combine(_far, "b.mkv"), null, default);
        Assert.Equal([Path.Combine(_far, "b.mkv")], Directory.EnumerateFileSystemEntries(_far));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_here));
    }

    [Fact]
    public async Task A_full_disk_is_an_error_at_once()
    {
        using var full = File.OpenHandle("/dev/full", FileMode.Open, FileAccess.Write);
        var e = await Assert.ThrowsAsync<IOException>(() => Steady.WriteAsync(full, new byte[10], 0, default));
        Assert.Equal(28, Steady.Errno(e));
    }

    [Fact]
    public async Task Only_what_is_confirmed_counts_as_uploaded()
    {
        var part = Path.Combine(_here, "a.part");
        var data = new byte[9_000_000];
        new Random(2).NextBytes(data);
        File.Create(part).Dispose();
        var a = new Arriving();
        a.Started(part);
        Assert.Equal(5_000_000, await a.AppendAsync(part, 0, data.Length, new MemoryStream(data, 0, 5_000_000), () => new Exception(), default));
        await Assert.ThrowsAsync<IOException>(() => a.AppendAsync(part, 0, data.Length, new MemoryStream(data), () => new Exception(), default));

        // Bytes behind what was confirmed are written again.
        using (var f = new FileStream(part, FileMode.Append))
        {
            f.Write(new byte[1_000_000]);
        }
        Assert.Equal(5_000_000, a.Offset(part));

        // After a restart the last step isn't trusted.
        var b = new Arriving();
        var at = b.Offset(part);
        Assert.Equal(6_000_000 - 4 * 1024 * 1024, at);
        Assert.Equal(data.Length, await b.AppendAsync(part, at, data.Length, new MemoryStream(data, (int)at, data.Length - (int)at), () => new Exception(), default));
        Assert.Equal(data, File.ReadAllBytes(part));
        await Assert.ThrowsAsync<ArgumentException>(() => b.AppendAsync(part, data.Length, data.Length, new MemoryStream(new byte[1]), () => new ArgumentException(), default));
    }

    [Fact]
    public async Task A_share_that_hangs_is_left_alone_until_it_answers()
    {
        var (gate, asked) = (new ManualResetEventSlim(), 0);
        void Look() => Drives.Look(["/mnt/lc-hangs"], _ => { Interlocked.Increment(ref asked); gate.Wait(); }, TimeSpan.Zero, TimeSpan.FromMilliseconds(50));
        Look();
        Assert.False(Drives.Away("/mnt/lc-hangs/tv"));
        await Task.Delay(100);
        Look();
        Look();
        Assert.True(Drives.Away("/mnt/lc-hangs/tv"));
        Assert.False(Drives.Away("/mnt/lc-hangs-not"));
        Assert.Null(Ingest.FreeBytes("/mnt/lc-hangs"));
        Assert.Equal(1, asked);   // one thread waits, not one for every look
        gate.Set();
        for (var i = 0; i < 100 && Drives.Away("/mnt/lc-hangs"); i++)
        {
            await Task.Delay(20);
            Look();
        }
        Assert.False(Drives.Away("/mnt/lc-hangs"));
        Drives.Look([], _ => { }, TimeSpan.Zero, TimeSpan.Zero);
    }
}
