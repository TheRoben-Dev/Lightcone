using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Lightcone.Web;

/// <summary>A file system as this container has it mounted (a line of /proc/self/mountinfo).</summary>
public sealed record MountPoint(string Target, string Source, string Fs, bool ReadOnly, IReadOnlyDictionary<string, string> Options)
{
    public bool Smb => Fs is "cifs" or "smb3" or "smb2";
    public bool Nfs => Fs is "nfs" or "nfs4";
    public bool Network => Smb || Nfs || Fs.Contains("sshfs", StringComparison.Ordinal);
    /// <summary>NTFS, exFAT and FAT: everything on the disk has the access it was mounted with.</summary>
    public bool NoRights => Fs is "fuseblk" or "ntfs" or "ntfs3" or "exfat" or "vfat" or "msdos";
}

/// <summary>What the host helper knows about where a mount comes from.</summary>
/// <param name="By">"lightcone" (connected under Storage), "fstab", "unit" (someone's own systemd unit) or "other".</param>
/// <param name="Mounted">False when it should be there and isn't.</param>
/// <param name="ReadOnly">How the host has it mounted, which can differ from the container.</param>
/// <param name="Options">Its options in /etc/fstab, with passwords left out.</param>
public sealed record MountOrigin(string By, string? Name, string Target, bool Mounted, bool ReadOnly, string? Options, string? Unit);

/// <summary>What trying a folder came to. Errors are Linux error numbers; 0 is fine, -1 wasn't tried.</summary>
public sealed record FolderTrial(bool Exists, int Read, int Write, int Delete, bool TimedOut = false)
{
    public uint Uid { get; init; }
    public uint Gid { get; init; }
    public int Mode { get; init; }
    public int Inside { get; init; }
    /// <summary>Folders inside that couldn't be written to.</summary>
    public IReadOnlyList<string> Shut { get; init; } = [];
    public string? Left { get; init; }
}

/// <summary>The user Lightcone Server and Jellyfin run as.</summary>
public sealed record Runner(uint Uid, IReadOnlyList<uint> Groups, int? MediaGid, IReadOnlyList<string> Addresses);

public sealed record StorageStep(string Text, string? Cmd = null);
public sealed record StorageGuide(string Name, IReadOnlyList<StorageStep> Steps);
public sealed record StorageFix(string Do, string Label, string Ask);

/// <param name="State">"ok", "readonly", "partly", "blocked", "full", "slow" or "offline".</param>
/// <param name="Cause">Where it comes from, for the tests and the log.</param>
public sealed record StorageAdvice(string State, string Cause, string Title, string Text)
{
    public IReadOnlyList<StorageStep> Steps { get; init; } = [];
    public IReadOnlyList<StorageGuide> Guides { get; init; } = [];
    public StorageFix? Fix { get; init; }
}

/// <summary>Tries what Lightcone may do with a folder, and works out why it can't and what to do about it.</summary>
public static partial class StorageCheck
{
    public const int EPERM = 1, EIO = 5, EACCES = 13, EROFS = 30, ENOSPC = 28, ESTALE = 116, EHOSTDOWN = 112, EDQUOT = 122;
    public const string TrialName = ".lightcone-check-";

    // ------------------------------------------------------------------ mounts

    public static List<MountPoint> ReadMounts()
    {
        try
        {
            return ParseMounts(File.ReadLines("/proc/self/mountinfo"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static List<MountPoint> ParseMounts(IEnumerable<string> lines)
    {
        var list = new List<MountPoint>();
        foreach (var line in lines)
        {
            // id parent major:minor root target options [tags] - fs source super-options
            var f = line.Split(' ');
            var dash = Array.IndexOf(f, "-");
            if (f.Length < 7 || dash < 6 || dash + 3 > f.Length)
            {
                continue;
            }
            var mine = f[5].Split(',');
            var super = dash + 3 < f.Length ? Unescape(f[dash + 3]).Split(',') : [];
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var o in super)
            {
                var eq = o.IndexOf('=');
                options[eq < 0 ? o : o[..eq]] = eq < 0 ? "" : o[(eq + 1)..];
            }
            list.Add(new MountPoint(Unescape(f[4]), Unescape(f[dash + 2]), f[dash + 1], mine.Contains("ro") || super.Contains("ro"), options));
        }
        return list;
    }

    private static string Unescape(string s) =>
        OctalRegex().Replace(s, m => ((char)Convert.ToInt32(m.Groups[1].Value, 8)).ToString());

    [GeneratedRegex(@"\\([0-7]{3})")]
    private static partial Regex OctalRegex();

    /// <summary>The mount a path is on. Of two on the same place, the later one is on top.</summary>
    public static MountPoint? MountOf(string path, IEnumerable<MountPoint> mounts)
    {
        MountPoint? best = null;
        foreach (var m in mounts)
        {
            if (Inside(path, m.Target) && m.Target.Length >= (best?.Target.Length ?? 0))
            {
                best = m;
            }
        }
        return best;
    }

    public static bool Inside(string path, string root) =>
        path == root || path.StartsWith(root.TrimEnd('/') + "/", StringComparison.Ordinal);

    // ------------------------------------------------------------------ trying

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task<FolderTrial>> _trying = new();

    /// <summary>Tries a folder for real. A NAS that hangs is given up on; it isn't asked again until the first try ends.</summary>
    public static async Task<FolderTrial> TryAsync(string path, bool inside, TimeSpan patience)
    {
        var t = _trying.GetOrAdd(path, p => Task.Factory.StartNew(() => Try(p, inside), TaskCreationOptions.LongRunning));
        if (await Task.WhenAny(t, Task.Delay(patience)) != t)
        {
            _ = t.ContinueWith(_ => _trying.TryRemove(path, out Task<FolderTrial>? _), TaskScheduler.Default);
            return new FolderTrial(true, -1, -1, -1, TimedOut: true);
        }
        _trying.TryRemove(path, out _);
        return await t;
    }

    private static FolderTrial Try(string path, bool inside)
    {
        if (!Directory.Exists(path))
        {
            return new FolderTrial(false, -1, -1, -1);
        }
        var (uid, gid, mode) = Owner(path);
        var folders = new List<string>();
        var read = Attempt(() =>
        {
            foreach (var d in Directory.EnumerateDirectories(path).Take(400))
            {
                if (!Path.GetFileName(d).StartsWith('.') && !IsLink(d))
                {
                    folders.Add(d);
                }
            }
        });
        var (write, delete, left) = WriteTo(path);
        var shut = new List<string>();
        var tried = 0;
        if (inside && write == 0)
        {
            // A handful spread over the folder: titles that came from somewhere else often have rights of their own.
            var step = Math.Max(1, folders.Count / 6);
            for (var i = 0; i < folders.Count && tried < 6; i += step)
            {
                tried++;
                var (w, d, l) = WriteTo(folders[i]);
                left ??= l;
                if (w != 0 || d != 0)
                {
                    shut.Add(folders[i]);
                }
            }
        }
        return new FolderTrial(true, read, write, delete) { Uid = uid, Gid = gid, Mode = mode, Inside = tried, Shut = shut, Left = left };
    }

    /// <summary>Makes a small file, reads it back and takes it away again.</summary>
    private static (int Write, int Delete, string? Left) WriteTo(string dir)
    {
        var file = Path.Combine(dir, TrialName + Guid.NewGuid().ToString("N")[..10]);
        DateTime? was = null;
        Attempt(() => was = Directory.GetLastWriteTimeUtc(dir));
        var write = Attempt(() =>
        {
            var words = "Lightcone Server was here to see if it can write. This file can go."u8.ToArray();
            using (var f = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
            {
                f.Write(words);
                f.Flush(true);
            }
            if (!File.ReadAllBytes(file).AsSpan().SequenceEqual(words))
            {
                throw new IOException("what was written didn't come back", EIO);
            }
        });
        var delete = -1;
        string? left = null;
        if (write == 0 || File.Exists(file))
        {
            delete = Attempt(() => File.Delete(file));
            left = delete == 0 ? null : file;
        }
        if (was is { } t)
        {
            Attempt(() => Directory.SetLastWriteTimeUtc(dir, t));   // only where the folder is ours
        }
        return (write, delete, left);
    }

    private static int Attempt(Action a)
    {
        try
        {
            a();
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Errno(e);
        }
    }

    /// <summary>The Linux error number behind a .NET file error.</summary>
    public static int Errno(Exception e) => e switch
    {
        UnauthorizedAccessException { InnerException: IOException { HResult: > 0 and < 4096 } i } => i.HResult,
        UnauthorizedAccessException => EACCES,
        { HResult: > 0 and < 4096 } => e.HResult,
        _ => EIO,
    };

    public static bool IsLink(string path)
    {
        try
        {
            return File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static (uint Uid, uint Gid, int Mode) Owner(string path)
    {
        try
        {
            var psi = new ProcessStartInfo("stat") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in new[] { "-c", "%u %g %a", "--", path })
            {
                psi.ArgumentList.Add(a);
            }
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEnd().Trim().Split(' ');
            p.WaitForExit();
            return p.ExitCode == 0 && o.Length == 3 ? (uint.Parse(o[0]), uint.Parse(o[1]), Convert.ToInt32(o[2], 8)) : default;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FormatException or OverflowException)
        {
            return default;
        }
    }

    public static Runner Me(int? mediaGid, IReadOnlyList<string> addresses)
    {
        uint uid = 0;
        var groups = new List<uint>();
        try
        {
            foreach (var l in File.ReadLines("/proc/self/status"))
            {
                var v = l.Split((char[])['\t', ' '], StringSplitOptions.RemoveEmptyEntries);
                if (l.StartsWith("Uid:", StringComparison.Ordinal))
                {
                    uid = uint.Parse(v[2]);
                }
                else if (l.StartsWith("Gid:", StringComparison.Ordinal))
                {
                    groups.Add(uint.Parse(v[2]));
                }
                else if (l.StartsWith("Groups:", StringComparison.Ordinal))
                {
                    groups.AddRange(v.Skip(1).Select(uint.Parse));
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
        }
        return new Runner(uid, groups, mediaGid, addresses);
    }

    // ------------------------------------------------------------------ why, and what to do

    public static StorageAdvice Explain(string path, FolderTrial t, MountPoint? m, MountOrigin? o, Runner me)
    {
        var ours = o is { By: "lightcone", Name: not null };
        var reconnect = ours ? new StorageFix("reconnect", "Reconnect", $"Disconnect {o!.Name} and connect it again? Anything playing from it stops.") : null;
        if (o is { Mounted: false })
        {
            return new("offline", "offline", "Not connected", "The share this folder is on isn’t connected right now, so Lightcone sees nothing in it.")
            {
                Fix = reconnect,
                Steps = ours
                    ? [new("Check that the NAS is on and on the network, then reconnect.")]
                    : [new("Check that the NAS or disk is on, then mount it on the server."), new("If that gives an error, the error says what is wrong.", $"sudo mount {Quote(o.Target)}"), Restart],
            };
        }
        if (t.TimedOut || t.Read is ESTALE or EHOSTDOWN || t.Write is ESTALE or EHOSTDOWN)
        {
            return new("slow", "slow", "Doesn’t answer", "The server asked for this folder and got no usable answer.")
            {
                Fix = reconnect,
                Steps = [new(m?.Network == false ? "Check the disk: it may be asleep, unplugged or failing." : "Check that the NAS is on, awake and on the network, then check again."),
                    .. ours || m?.Network == false ? Array.Empty<StorageStep>() : Remount(m, o)],
            };
        }
        if (!t.Exists)
        {
            return new("offline", "missing", "Missing", "There is no folder here, or Lightcone isn’t allowed into the folder around it.")
            {
                Steps = [new("If it was moved or renamed, take it out under Settings, Libraries, and add the new place.")],
            };
        }
        if (t.Read != 0)
        {
            return NoRead(path, t, m, o, me);
        }
        if (t.Write != 0)
        {
            return NoWrite(path, t, m, o, me);
        }
        if (t.Delete != 0)
        {
            return Denied("partly", "nodelete", "Can add, but not delete", $"Lightcone can put files here but not take them away. A small test file stayed behind: {Path.GetFileName(t.Left)}.", path, t, m, o, me);
        }
        if (t.Shut.Count > 0)
        {
            var some = string.Join(", ", t.Shut.Take(3).Select(Path.GetFileName));
            return Denied("partly", "inside", "Some folders are read-only",
                $"New files can be added, but {t.Shut.Count} of the {t.Inside} folders tried inside are closed to changes ({some}{(t.Shut.Count > 3 ? "…" : "")}). Titles in them can’t be deleted or shrunk.", path, t, m, o, me);
        }
        if (m is { Nfs: true } && Patience(m) is { } secs and < 120)
        {
            return Loses(secs, m, o, ours);
        }
        return new("ok", "ok", "Reads and writes", "Lightcone can read, add and delete files here.");
    }

    /// <summary>After how many seconds Linux gives up on a NAS that is busy and drops what it was writing. Null when it never does.</summary>
    public static int? Patience(MountPoint m)
    {
        if (!m.Nfs || !m.Options.ContainsKey("soft") && !m.Options.ContainsKey("softerr"))
        {
            return null;
        }
        int N(string name, int or) => m.Options.TryGetValue(name, out var v) && int.TryParse(v, out var n) ? n : or;
        var (tenths, again) = (N("timeo", 600), N("retrans", 2));
        // Over TCP each wait is one timeo longer than the one before, 10 minutes at most.
        return Enumerable.Range(1, again + 1).Sum(i => Math.Min(tenths * i, 6000)) / 10;
    }

    /// <summary>The same options, but waiting for the NAS for as long as it takes.</summary>
    public static string PatientOptions(string? options)
    {
        var drop = new HashSet<string>(StringComparer.Ordinal) { "soft", "softerr", "softreval", "hard", "timeo", "retrans" };
        return string.Join(',', Split(options).Where(x => !drop.Contains(x.Split('=')[0])).Concat(["hard", "timeo=600"]));
    }

    private static StorageAdvice Loses(int secs, MountPoint m, MountOrigin? o, bool ours)
    {
        var text = $"Lightcone can read, add and delete files here, but this connection gives up when the NAS is busy for about {secs} seconds and then drops what was being written. Large files can end up damaged. “hard” makes the server wait instead.";
        var steps = new List<StorageStep>();
        if (o?.By == "fstab")
        {
            steps.Add(new($"Open /etc/fstab and find the line with {o.Target}.", "sudo nano /etc/fstab"));
            steps.Add(new("Make the options, the fourth part of the line, read like this.", PatientOptions(o.Options)));
        }
        else if (o is { By: "unit", Unit: not null })
        {
            steps.Add(new("Open the unit and, in the line that starts with Options=, take out soft, timeo and retrans and add hard,timeo=600.", $"sudo systemctl edit --full {Quote(o.Unit)}"));
        }
        else
        {
            steps.Add(new("Where this share is mounted on the server, take out soft, timeo and retrans and add these options.", "hard,timeo=600"));
        }
        steps.AddRange(Remount(m, o));
        return new("risky", "nfs-soft", "Can lose data", text)
        {
            Steps = ours ? [] : steps,
            Fix = ours ? new("reconnect", "Connect it the safe way", $"Disconnect {o!.Name} and connect it again? Anything playing from it stops.") : null,
        };
    }

    private static StorageAdvice NoRead(string path, FolderTrial t, MountPoint? m, MountOrigin? o, Runner me)
    {
        if (t.Read is not (EACCES or EPERM))
        {
            return new("blocked", "error", "Can’t be read", $"Reading the folder failed (error {t.Read}). This is usually the disk or the connection, not access rights.")
            {
                Steps = [Dmesg],
            };
        }
        return Denied("blocked", "noread", "No access", "Lightcone isn’t allowed to open this folder.", path, t, m, o, me);
    }

    private static StorageAdvice NoWrite(string path, FolderTrial t, MountPoint? m, MountOrigin? o, Runner me)
    {
        const string can = "Lightcone can read and play what is here, but not add, shrink or delete anything.";
        if (t.Write is ENOSPC or EDQUOT)
        {
            return new("full", "full", "Full", "There is no room left here, so nothing can be added. Reading and playing still work.")
            {
                Steps = [new(t.Write == EDQUOT ? "The user has reached its storage limit (quota) on this disk or NAS. Raise it, or make room." : "Make room, for instance under Settings, Free up space.")],
            };
        }
        if (t.Write is EACCES or EPERM)
        {
            return Denied("readonly", "nowrite", "Read-only", can, path, t, m, o, me);
        }
        if (t.Write != EROFS)
        {
            return new("blocked", "error", "Can’t be written to", $"Writing failed (error {t.Write}). This is usually the disk or the connection, not access rights.") { Steps = [Dmesg] };
        }

        // The file system itself says "read-only". Is that the connection on this server, or the other side?
        if (m?.ReadOnly != true)
        {
            return m?.Nfs == true
                ? Nas("nas-export", "The NAS only offers this share read-only.", can, path, t, m, me)
                : new("readonly", "fs", "Read-only", can) { Steps = [Dmesg] };
        }
        if (o is { ReadOnly: false, Mounted: true })
        {
            return new("readonly", "stale", "Read-only", $"{can} The server itself has write access by now, but Lightcone still has the old connection.") { Steps = [Restart] };
        }
        if (o is { By: "lightcone", Name: not null })
        {
            return new("readonly", "mount-lightcone", "Read-only", $"{can} The share was connected with “Read only” on.")
            {
                Fix = new("share-write", "Allow writing", $"Connect {o.Name} again with write access? It’s gone for a few seconds, and anything playing from it has to be stopped first."),
            };
        }
        if (o?.By == "fstab")
        {
            var has = Split(o.Options).Contains("ro");
            if (!has && !m.Network)
            {
                return new("readonly", "disk-error", "Read-only", $"{can} The disk is set up for writing, so Linux most likely made it read-only after an error on the disk.")
                {
                    Steps = [Dmesg, new("Back up what matters, check the disk, then restart the server.")],
                };
            }
            return new("readonly", "mount-fstab", "Read-only", $"{can} The server mounts it read-only, in /etc/fstab.") { Steps = Fstab(m, o, t, me) };
        }
        if (o?.By == "unit")
        {
            return new("readonly", "mount-unit", "Read-only", $"{can} The server mounts it read-only, in the systemd unit {o.Unit}.")
            {
                Steps = [new("Open the unit and change ro to rw in the line that starts with Options=.", $"sudo systemctl edit --full {Quote(o.Unit ?? "")}"), .. Remount(m, o)],
            };
        }
        return new("readonly", "mount-other", "Read-only", $"{can} The server has it mounted read-only.")
        {
            Steps = [new("Find what mounts it: the command shows the options in use. It is often a line in /etc/fstab or a setting in the tool you added the share with. Change ro to rw there.", $"findmnt -T {Quote(path)}"), .. Remount(m, o)],
        };
    }

    /// <summary>Someone said no: this server's own rights, how the share is mounted, or the NAS.</summary>
    private static StorageAdvice Denied(string state, string cause, string title, string text, string path, FolderTrial t, MountPoint? m, MountOrigin? o, Runner me)
    {
        var reading = cause == "noread";
        if (m?.Smb == true && !Allows(t, me, reading ? 5 : 3) && cause != "inside" && !m.Options.ContainsKey("noperm"))
        {
            // Linux decides this one before the NAS is asked: by the owner the share was mounted with.
            if (o is { By: "lightcone", Name: not null })
            {
                return new(state, "mount-owner", title, $"{text} The share was connected with access rights that leave Lightcone out. Connecting it again puts that right.")
                {
                    Fix = new("reconnect", "Reconnect", $"Disconnect {o.Name} and connect it again? Anything playing from it stops."),
                };
            }
            return new(state, "mount-owner", title, $"{text} The share is mounted for another user on this server (owner {t.Uid}, group {t.Gid}), so Linux stops it before the NAS is asked.")
            {
                Steps = o?.By == "fstab" ? Fstab(m, o, t, me)
                    : [new($"Mount it with these options: {Owners(me)}. The command shows the ones in use."), new("Look at the mount.", $"findmnt -T {Quote(path)}"), .. Remount(m, o)],
            };
        }
        if (m is { Smb: true } or { Nfs: true })
        {
            return Nas(cause switch { "noread" => "nas-noread", "inside" => "nas-inside", "nodelete" => "nas-nodelete", _ => "nas-denies" }, title, text, path, t, m, me) with { State = state };
        }
        if (m?.Network == true)
        {
            return new(state, "nas-other", title, $"{text} It’s on another machine, which decides who may do what.") { Steps = [new("Give the user this share is connected with write access on that machine.")] };
        }
        if (m?.NoRights == true)
        {
            return new(state, "norights", title, $"{text} The disk is formatted as {FsName(m.Fs)}, which has no access rights of its own: what counts is how it’s mounted.")
            {
                Steps = o?.By == "fstab" ? Fstab(m, o, t, me)
                    : [new($"Mount it with these options, in /etc/fstab or the tool that mounts it: uid={me.Uid},gid={Group(me)},umask=002"), .. Remount(m, o)],
            };
        }
        return new(state, reading ? "local-noread" : "local-nowrite", title, $"{text} That is up to the folder’s rights on this server, and Lightcone can change them for you.")
        {
            Fix = reading
                ? new("folder-read", "Allow reading", $"Give Lightcone read access to {path} and everything in it?")
                : new("folder-write", "Allow writing", $"Give Lightcone write access to {path} and everything in it? Who owns the files stays the same."),
        };
    }

    private static StorageAdvice Nas(string cause, string title, string text, string path, FolderTrial t, MountPoint m, Runner me)
    {
        var user = m.Options.TryGetValue("username", out var u) && u.Length > 0 ? u : null;
        var guest = m.Smb && (user is null || user.Equals("guest", StringComparison.OrdinalIgnoreCase));
        var share = m.Source.TrimEnd('/').Split('/').Last();
        var ip = me.Addresses.Count > 0 ? string.Join(" or ", me.Addresses) : "this server’s address";
        if (cause == "nas-export")
        {
            (title, text) = ("Read-only", $"{text} {title}");
        }
        else
        {
            text += m.Nfs ? " The connection on this server is fine: the NAS says no." : $" The connection on this server is fine: the NAS says no to the user it’s connected with ({(guest ? "guest, so no user at all" : user)}).";
        }
        List<StorageStep> first = [];
        if (guest)
        {
            first.Add(new("Guests rarely get write access. Best is a user on the NAS with write access: disconnect the share below and connect it again with that user’s name and password."));
        }
        first.Add(new("Change it on the NAS, then come back and press Check again. Pick yours:"));
        return new("readonly", cause, title, text) { Steps = first, Guides = m.Nfs ? NfsGuides(share, m.Source, ip, t) : SmbGuides(share, guest ? "the user" : user!) };
    }

    private static List<StorageGuide> SmbGuides(string share, string user) =>
    [
        new("Synology", [new($"Control Panel, Shared Folder: pick {share}, then Edit."), new($"On the Permissions tab, tick Read/Write for {user} and save. No access on one of the user’s groups wins over it."), new("If only some folders stay closed: File Station, Properties of the folder, Permission, and tick “Apply to this folder, sub-folders and files”.")]),
        new("QNAP", [new("Control Panel, Privilege, Shared Folders."), new($"Edit Shared Folder Permission for {share}, tick RW for {user} and apply.")]),
        new("TrueNAS", [new($"Shares, Windows (SMB) Shares: check in the advanced options of {share} that it isn’t exported read-only."), new($"Edit Filesystem ACL: give {user} Modify, tick the option to apply it to everything inside, and save."), new($"Edit Share ACL: it must not limit {user} to Read.")]),
        new("Unraid", [new($"Shares, {share}, SMB Security Settings."), new($"With Security on Secure or Private, set {user} to Read/Write and apply.")]),
        new("ReadyNAS", [new($"Shares: click the icon of {share}, then Settings, and the Network Access tab."), new($"Pick SMB, then Security, tick Read/Write for {user}, Apply and OK."), new("If it still says no, the File Access tab has to allow the same user to write too.")]),
        new("Windows", [new($"Right-click the folder behind {share}, Properties, Sharing, Advanced Sharing, Permissions: allow Change for {user}."), new($"On the Security tab, allow Modify for {user}. Both have to allow it.")]),
        new("Other", [new($"In the Samba settings of {share}, writing has to be on for {user}.", "read only = no"), new($"The folder itself also has to be writable for {user} on that machine.")]),
    ];

    private static List<StorageGuide> NfsGuides(string share, string source, string ip, FolderTrial t)
    {
        var export = source.Contains(":/", StringComparison.Ordinal) ? source[(source.IndexOf(":/", StringComparison.Ordinal) + 1)..] : "/" + share;
        return
        [
            new("Synology", [new($"Control Panel, Shared Folder: pick {share}, Edit, NFS Permissions."), new($"Edit the rule for {ip}: Privilege Read/Write, and Squash “Map all users to admin”. Save.")]),
            new("QNAP", [new($"Control Panel, Privilege, Shared Folders: Edit Shared Folder Permission for {share}."), new($"Set the permission type to NFS host access, add {ip} with read/write, and let it squash all users to one that may write. Apply.")]),
            new("TrueNAS", [new($"Shares, Unix (NFS) Shares: open {share}, Advanced Options."), new("Turn Read-Only off, and set Mapall User to the user who owns the dataset. Save."), new($"If Hosts or Networks are filled in, {ip} has to be among them.")]),
            new("Unraid", [new($"Shares, {share}, NFS Security Settings: Security Private, with this rule.", $"{ip.Split(' ')[0]}(sec=sys,rw,all_squash,anonuid=99,anongid=100)")]),
            new("ReadyNAS", [new($"Shares: click the icon of {share}, then Settings, and the Network Access tab."), new($"Pick NFS, then Hosts, add {ip} and tick Read/Write, Apply and OK."), new("If it still says no, the File Access tab has to allow everyone to write too: NFS has no user names.")]),
            new("Other", [new("In /etc/exports on that machine, allow writing and map every user to the folder’s owner.", $"{export.Replace(" ", "\\040")} {ip.Split(' ')[0]}(rw,sync,all_squash,anonuid={t.Uid},anongid={t.Gid})"), new("Then load it.", "sudo exportfs -ra")]),
        ];
    }

    // ------------------------------------------------------------------ steps

    private static readonly StorageStep Restart = new("Let Lightcone pick it up. It’s away for a few seconds.", "sudo lightcone-server restart");
    private static readonly StorageStep Dmesg = new("See what Linux says about the disk or the connection.", "sudo dmesg | grep -iE 'error|read-only|nfs|cifs' | tail -20");

    private static List<StorageStep> Fstab(MountPoint m, MountOrigin o, FolderTrial t, Runner me) =>
    [
        new($"Open /etc/fstab and find the line with {o.Target}.", "sudo nano /etc/fstab"),
        new(Split(o.Options).Any(x => x.StartsWith("password=", StringComparison.Ordinal) || x.StartsWith("pass=", StringComparison.Ordinal))
            ? "Make the options, the fourth part of the line, read like this. Leave your own password in place." : "Make the options, the fourth part of the line, read like this.", BetterOptions(m, o.Options, t, me)),
        .. Remount(m, o),
    ];

    /// <summary>Mounted again rather than "remounted": containers keep the old read-only flag through a remount.</summary>
    private static StorageStep[] Remount(MountPoint? m, MountOrigin? o) =>
        (o?.Target ?? m?.Target) is not { } target ? [Restart] :
        [new("Mount it again. Lightcone stops for a moment, so nothing holds on to it.",
            $"sudo systemctl daemon-reload\nsudo docker stop lightcone-server lightcone-jellyfin\nsudo umount {Quote(target)}\nsudo mount {Quote(target)}\nsudo lightcone-server restart")];

    private static string Owners(Runner me) => $"uid={me.Uid},gid={Group(me)},file_mode=0664,dir_mode=02775";

    /// <summary>The same options with writing on. Where the mount decides who may write, Lightcone's group gets in too; the owner stays.</summary>
    public static string BetterOptions(MountPoint m, string? options, FolderTrial t, Runner me)
    {
        var now = Split(options);
        var drop = new HashSet<string>(StringComparer.Ordinal) { "ro", "rw" };
        List<string> add = ["rw"];
        if ((m.Smb || m.NoRights) && !Allows(t, me, 7))
        {
            drop.UnionWith(["gid", "file_mode", "dir_mode", "umask", "fmask", "dmask"]);
            if (!now.Any(x => x.StartsWith("uid=", StringComparison.Ordinal)))
            {
                add.Add($"uid={me.Uid}");
            }
            add.Add($"gid={Group(me)}");
            add.AddRange(m.Smb ? ["file_mode=0664", "dir_mode=02775"] : ["umask=002"]);
        }
        return string.Join(',', now.Where(x => !drop.Contains(x.Split('=')[0])).Concat(add));
    }

    private static long Group(Runner me) => me.MediaGid ?? (long)me.Groups.FirstOrDefault();

    private static string[] Split(string? options) => (options ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Do the folder's own bits let us do this? 4 read, 2 write, 1 enter.</summary>
    private static bool Allows(FolderTrial t, Runner me, int want)
    {
        if (me.Uid == 0)
        {
            return true;
        }
        var bits = t.Uid == me.Uid ? t.Mode >> 6 : me.Groups.Contains(t.Gid) ? t.Mode >> 3 : t.Mode;
        return (bits & want) == want;
    }

    private static string FsName(string fs) => fs switch { "exfat" => "exFAT", "vfat" or "msdos" => "FAT", _ => "NTFS" };

    /// <summary>A path as one word in a shell.</summary>
    public static string Quote(string s) => PlainRegex().IsMatch(s) ? s : "'" + s.Replace("'", "'\\''") + "'";

    [GeneratedRegex(@"^[A-Za-z0-9_./@:+\-]+$")]
    private static partial Regex PlainRegex();
}
