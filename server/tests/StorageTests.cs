using Lightcone.Web;
using Xunit;

public class StorageTests
{
    private static readonly Runner Me = new(998, [998, 1001], 1001, ["192.168.1.10"]);
    private static FolderTrial Trial(int read = 0, int write = 0, int delete = 0) => new(true, read, write, delete) { Uid = 998, Gid = 1001, Mode = Convert.ToInt32("2775", 8), Inside = 6 };
    private static MountPoint Smb(bool ro, string extra = "username=media") => StorageCheck.ParseMounts([$"90 30 0:50 / /mnt/nas {(ro ? "ro" : "rw")},relatime shared:1 - cifs //nas/My\\040Media {(ro ? "ro" : "rw")},{extra}"])[0];
    private static MountPoint Nfs(bool ro) => StorageCheck.ParseMounts([$"90 30 0:50 / /mnt/nas {(ro ? "ro" : "rw")} - nfs4 nas:/volume1/media rw,vers=4.1"])[0];
    private static MountPoint Disk(string fs = "ext4", bool ro = false) => new("/mnt/disk", "/dev/sdb1", fs, ro, new Dictionary<string, string>());
    private static MountOrigin From(string by, bool ro = true, string? options = null, bool mounted = true) => new(by, by == "lightcone" ? "nas" : null, "/mnt/nas", mounted, ro, options, by == "unit" ? "mnt-nas.mount" : null);
    private static StorageAdvice Ask(FolderTrial t, MountPoint? m, MountOrigin? o = null) => StorageCheck.Explain("/mnt/nas/Movies", t, m, o, Me);

    [Fact]
    public void ReadsMountsWithOddNames()
    {
        var m = Smb(ro: true);
        Assert.Equal(("/mnt/nas", "//nas/My Media", "cifs", true, "media"), (m.Target, m.Source, m.Fs, m.ReadOnly, m.Options["username"]));
        var root = StorageCheck.ParseMounts(["1 0 8:1 / / rw - ext4 /dev/sda1 rw", "2 1 8:2 / /mnt rw master:3 - ext4 /dev/sdb rw"]);
        Assert.Equal("/mnt", StorageCheck.MountOf("/mnt/nas/Movies", root)!.Target);
        Assert.Equal("/", StorageCheck.MountOf("/mntx", root)!.Target);
    }

    [Fact]
    public void AReadOnlyShareFromLightconeHasAButton()
    {
        var a = Ask(Trial(write: StorageCheck.EROFS), Smb(ro: true), From("lightcone"));
        Assert.Equal(("readonly", "mount-lightcone", "share-write"), (a.State, a.Cause, a.Fix?.Do));
    }

    [Fact]
    public void AReadOnlyLineInFstabIsRewritten()
    {
        var a = Ask(Trial(write: StorageCheck.EROFS), Smb(ro: true), From("fstab", options: "credentials=/root/.nas,ro,uid=1000,_netdev"));
        Assert.Equal("mount-fstab", a.Cause);
        Assert.Null(a.Fix);
        Assert.Contains(a.Steps, s => s.Cmd == "credentials=/root/.nas,uid=1000,_netdev,rw");
    }

    [Fact]
    public void AShareMountedForSomeoneElseGetsTheGroupToo()
    {
        var t = Trial(write: StorageCheck.EACCES) with { Uid = 1000, Gid = 1000, Mode = Convert.ToInt32("755", 8) };
        var a = Ask(t, Smb(ro: false), From("fstab", ro: false, options: "credentials=/root/.nas,uid=1000,gid=1000"));
        Assert.Equal("mount-owner", a.Cause);
        Assert.Contains(a.Steps, s => s.Cmd == "credentials=/root/.nas,uid=1000,rw,gid=1001,file_mode=0664,dir_mode=02775");
    }

    [Theory]
    [InlineData("username=media", "media")]
    [InlineData("sec=none", "guest")]
    public void ANasThatSaysNoGetsGuides(string options, string who)
    {
        var a = Ask(Trial(write: StorageCheck.EACCES), Smb(ro: false, options), From("lightcone", ro: false));
        Assert.Equal(("readonly", "nas-denies"), (a.State, a.Cause));
        Assert.Null(a.Fix);
        Assert.Contains(who, a.Text);
        Assert.Contains(a.Guides, g => g.Name == "ReadyNAS");
    }

    [Fact]
    public void NfsExportThatIsReadOnly()
    {
        var a = Ask(Trial(write: StorageCheck.EROFS), Nfs(ro: false), From("lightcone", ro: false));
        Assert.Equal("nas-export", a.Cause);
        Assert.Contains(a.Guides.SelectMany(g => g.Steps), s => s.Cmd?.StartsWith("/volume1/media 192.168.1.10(rw") == true);
    }

    [Fact]
    public void NfsThatGivesUpOnABusyNasIsARisk()
    {
        static MountPoint M(string o) => StorageCheck.ParseMounts([$"90 30 0:50 / /mnt/nas rw - nfs 192.168.0.2:/home/media rw,vers=3,{o}"])[0];
        var a = Ask(Trial(), M("soft,proto=tcp,timeo=30,retrans=3"), From("fstab", ro: false, options: "rw,soft,nfsvers=3,timeo=30,retrans=3,_netdev,nofail"));
        Assert.Equal(("risky", "nfs-soft"), (a.State, a.Cause));
        Assert.Contains("about 30 seconds", a.Text);
        Assert.Contains(a.Steps, s => s.Cmd == "rw,nfsvers=3,_netdev,nofail,hard,timeo=600");
        Assert.Equal("reconnect", Ask(Trial(), M("soft,timeo=150,retrans=2"), From("lightcone", ro: false)).Fix?.Do);
        Assert.Equal("ok", Ask(Trial(), M("hard,timeo=600,retrans=2"), From("fstab", ro: false)).State);
        Assert.Equal("ok", Ask(Trial(), M("soft,timeo=600,retrans=2"), From("fstab", ro: false)).State);
        Assert.Equal("readonly", Ask(Trial(write: StorageCheck.EROFS), M("soft,timeo=30,retrans=3"), From("fstab")).State);   // the bigger trouble first
    }

    [Fact]
    public void TheServersOwnFolders()
    {
        Assert.Equal("folder-write", Ask(Trial(write: StorageCheck.EACCES), Disk()).Fix?.Do);
        Assert.Equal("folder-read", Ask(Trial(read: StorageCheck.EACCES, write: StorageCheck.EACCES), Disk()).Fix?.Do);
        Assert.Equal("norights", Ask(Trial(write: StorageCheck.EACCES), Disk("exfat")).Cause);
        Assert.Equal("disk-error", Ask(Trial(write: StorageCheck.EROFS), Disk(ro: true), From("fstab", options: "defaults")).Cause);
        Assert.Equal("full", Ask(Trial(write: StorageCheck.ENOSPC), Disk()).State);
        Assert.Equal(("partly", "folder-write"), Ask(Trial() with { Shut = ["/mnt/nas/Movies/Heat"] }, Disk()) is var p ? (p.State, p.Fix?.Do) : default);
        Assert.Equal("ok", Ask(Trial(), Disk()).State);
    }

    [Fact]
    public void GoneOrOutOfDate()
    {
        Assert.Equal(("offline", "reconnect"), Ask(Trial(), null, From("lightcone", mounted: false)) is var a ? (a.State, a.Fix?.Do) : default);
        Assert.Equal("stale", Ask(Trial(write: StorageCheck.EROFS), Smb(ro: true), From("fstab", ro: false)).Cause);
        Assert.Equal("slow", Ask(new FolderTrial(true, -1, -1, -1, TimedOut: true), Nfs(false)).State);
    }

    [Fact]
    public async Task TriesForRealAndLeavesNothing()
    {
        var dir = Directory.CreateTempSubdirectory("lc-storage").FullName;
        Directory.CreateDirectory(Path.Combine(dir, "Heat (1995)"));
        var was = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        Directory.SetLastWriteTimeUtc(dir, was);
        var t = await StorageCheck.TryAsync(dir, true, TimeSpan.FromSeconds(10));
        Assert.Equal((true, 0, 0, 0, 1, 0), (t.Exists, t.Read, t.Write, t.Delete, t.Inside, t.Shut.Count));
        Assert.Empty(Directory.GetFiles(dir, "*", SearchOption.AllDirectories));
        Assert.Equal(was, Directory.GetLastWriteTimeUtc(dir));
        Assert.False((await StorageCheck.TryAsync(dir + "/nothing", true, TimeSpan.FromSeconds(10))).Exists);
        Directory.Delete(dir, true);
    }

    [Fact]
    public void TheBrowserStaysInside()
    {
        var dir = Directory.CreateTempSubdirectory("lc-browse").FullName;
        var root = Path.Combine(dir, "Movies");
        Directory.CreateDirectory(Path.Combine(root, "Heat"));
        Directory.CreateSymbolicLink(Path.Combine(root, "out"), "/etc");
        Assert.Equal(root + "/Heat", StorageApi.Locate(root + "/Heat/", [root]));
        Assert.Null(StorageApi.Locate(root + "/../secret", [root]));
        Assert.Null(StorageApi.Locate(root + "x", [root]));
        Assert.Null(StorageApi.Locate(root + "/out/passwd", [root]));
        Assert.Equal(root + "/out", StorageApi.Locate(root + "/out", [root]));   // the link itself may go
        Directory.Delete(dir, true);
    }
}

public class LibraryFoldersTests
{
    [Fact]
    public void AFolderAddedTwiceIsListedOnce()
    {
        using var d = System.Text.Json.JsonDocument.Parse("""[{"Name":"Movies","Locations":["/mnt/a","/mnt/b","/mnt/b/"]},{"Name":"Empty"}]""");
        var l = JellyfinAdmin.Once(d.RootElement);
        Assert.Equal(["/mnt/a", "/mnt/b"], l[0].GetProperty("Locations").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal("Empty", l[1].GetProperty("Name").GetString());
    }
}

public class OwnShareTests
{
    [Fact]
    public void AShareLightconeConnectedWithTheWrongRightsIsMendedByReconnecting()
    {
        var m = new MountPoint("/mnt/lightcone/nas", "//nas/Media", "cifs", true, new Dictionary<string, string>());
        var o = new MountOrigin("lightcone", "nas", "/mnt/lightcone/nas", true, true, null, null);
        var t = new FolderTrial(true, 13, -1, -1) { Uid = 999, Gid = 986, Mode = 0b011_010_111 };
        var a = StorageCheck.Explain("/mnt/lightcone/nas/Movies", t, m, o, new Runner(999, [986], 986, []));
        Assert.Equal("reconnect", a.Fix?.Do);
        Assert.Empty(a.Steps);
    }
}
