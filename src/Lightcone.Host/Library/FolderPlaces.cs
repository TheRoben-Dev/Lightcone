using Lightcone.Core;

namespace Lightcone.Host.Library;

/// <summary>A starting point in the folder browser: home, a drive, an SD card, a mounted network share.</summary>
/// <param name="Kind">"home", "drive", "removable", "network", "computer" or "practice" (for the icon and the order).</param>
public sealed record FolderPlace(string Name, string Path, string Detail, string Kind);

/// <summary>One subfolder in the folder browser.</summary>
public sealed record FolderEntry(string Name, string Path);

/// <summary>
/// What the folder browser lists, on every OS: the places to start from (home and its video
/// folders, drives and SD cards, network shares the OS has mounted) and the subfolders of a
/// folder. No Godot here, so it's unit tested; everything that touches the disk copes with
/// folders that vanish or can't be read (an unplugged drive, a share that went offline).
/// </summary>
public static class FolderPlaces
{
    /// <summary>File systems that are network shares (from /proc/mounts on Linux).</summary>
    private static readonly HashSet<string> NetworkFs = new(StringComparer.OrdinalIgnoreCase)
    {
        "cifs", "smb3", "smbfs", "nfs", "nfs4", "fuse.sshfs", "sshfs", "fuse.rclone", "9p", "afpfs", "davfs", "fuse.davfs2", "fuse.kio-fuse",
    };

    /// <summary>Folders not worth offering as places (system mounts).</summary>
    private static readonly string[] SystemPrefixes = ["/proc", "/sys", "/dev", "/run/user/", "/snap", "/boot", "/var/lib", "/tmp", "/run/credentials"];

    /// <summary>The places to start browsing from, home first.</summary>
    /// <param name="mounts">/proc/mounts (tests pass their own; null reads the real one on Linux).</param>
    public static IReadOnlyList<FolderPlace> List(AppPaths paths, string? practiceDir = null, string? mounts = null)
    {
        var list = new List<FolderPlace>();
        var home = paths.Home;
        void Add(string name, string path, string detail, string kind)
        {
            if (list.All(p => !SamePath(p.Path, path)) && Exists(path))
            {
                list.Add(new FolderPlace(name, path, detail, kind));
            }
        }
        Add("Home", home, home, "home");
        foreach (var sub in new[] { "Videos", "Movies", "TV", "TV Shows", "Downloads" })
        {
            var p = System.IO.Path.Combine(home, sub);
            Add(sub, p, p, "home");
        }
        if (OperatingSystem.IsWindows())
        {
            foreach (var d in Drives())
            {
                Add(d.Name, d.Path, d.Detail, d.Kind);
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            foreach (var v in Children("/Volumes"))
            {
                Add(v.Name, v.Path, v.Path, "drive");
            }
            Add("This Mac", "/", "Every folder on this Mac", "computer");
        }
        else
        {
            var user = System.IO.Path.GetFileName(home.TrimEnd('/'));
            // SD cards and USB drives (SteamOS mounts the SD card straight in /run/media).
            foreach (var root in new[] { $"/run/media/{user}", "/run/media", $"/media/{user}", "/media" })
            {
                foreach (var m in Children(root).Where(c => c.Name != user))
                {
                    Add(m.Name, m.Path, m.Path, "removable");
                }
            }
            // Shares mounted by fstab, autofs, mount.cifs or sshfs, wherever they are.
            foreach (var (path, fs) in NetworkMounts(mounts ?? ReadMounts()))
            {
                Add(System.IO.Path.GetFileName(path.TrimEnd('/')) is { Length: > 0 } n ? n : path, path, $"{path}  ·  {fs}", "network");
            }
            foreach (var m in Children("/mnt"))
            {
                Add(m.Name, m.Path, m.Path, "drive");
            }
            // Shares opened in GNOME Files (gvfs) and Dolphin (kio-fuse).
            if (Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } run)
            {
                foreach (var g in Children(System.IO.Path.Combine(run, "gvfs")))
                {
                    Add(GvfsName(g.Name), g.Path, g.Path, "network");
                }
                foreach (var kio in Children(run).Where(c => c.Name.StartsWith("kio-fuse-", StringComparison.Ordinal)))
                {
                    foreach (var proto in Children(kio.Path))
                    {
                        foreach (var host in Children(proto.Path))
                        {
                            Add($"{host.Name} ({proto.Name})", host.Path, host.Path, "network");
                        }
                    }
                }
            }
            Add("This computer", "/", "Every folder on this computer", "computer");
        }
        if (practiceDir != null)
        {
            list.Add(new FolderPlace("Practice folder", practiceDir,
                Directory.Exists(practiceDir) ? practiceDir : "Lightcone makes a few tiny sample movies and episodes to try folders with", "practice"));
        }
        return list;
    }

    /// <summary>"smb-share:server=nas,share=films" → "films on nas".</summary>
    public static string GvfsName(string name)
    {
        var parts = name[(name.IndexOf(':') + 1)..].Split(',')
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        return parts.TryGetValue("share", out var share) && parts.TryGetValue("server", out var server) ? $"{share} on {server}"
            : parts.TryGetValue("host", out var host) ? host
            : name;
    }

    /// <summary>Mount points of network shares in /proc/mounts ("\040" is a space).</summary>
    public static IEnumerable<(string Path, string Fs)> NetworkMounts(string mounts)
    {
        foreach (var line in mounts.Split('\n'))
        {
            var f = line.Split(' ');
            if (f.Length >= 3 && NetworkFs.Contains(f[2]))
            {
                var path = f[1].Replace("\\040", " ").Replace("\\011", "\t").Replace("\\134", "\\");
                if (!SystemPrefixes.Any(p => path.StartsWith(p, StringComparison.Ordinal)))
                {
                    yield return (path, f[2] switch { "cifs" or "smb3" or "smbfs" => "SMB share", "nfs" or "nfs4" => "NFS share", _ => "network share" });
                }
            }
        }
    }

    private static string ReadMounts()
    {
        try
        {
            return OperatingSystem.IsLinux() && File.Exists("/proc/mounts") ? File.ReadAllText("/proc/mounts") : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private static IEnumerable<FolderPlace> Drives()
    {
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            yield break;
        }
        foreach (var d in drives)
        {
            string label;
            try
            {
                if (!d.IsReady)
                {
                    continue;
                }
                label = d.VolumeLabel;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            var letter = d.Name.TrimEnd('\\');
            var (kind, what) = d.DriveType switch
            {
                DriveType.Network => ("network", "Network drive"),
                DriveType.Removable => ("removable", "Removable drive"),
                DriveType.CDRom => ("removable", "Disc"),
                _ => ("drive", "Drive"),
            };
            yield return new FolderPlace(label.Length > 0 ? $"{label} ({letter})" : $"{what} ({letter})", d.Name, $"{what}  ·  {d.Name}", kind);
        }
    }

    /// <summary>The subfolders of <paramref name="dir"/>, in natural order, hidden and system ones left out. Empty when it can't be read.</summary>
    public static IReadOnlyList<FolderEntry> Children(string dir)
    {
        try
        {
            if (!Directory.Exists(dir))
            {
                return [];
            }
            var opts = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, RecurseSubdirectories = false };
            return Directory.EnumerateDirectories(dir, "*", opts)
                .Select(d => new FolderEntry(System.IO.Path.GetFileName(d.TrimEnd('/', '\\')), d))
                .Where(e => e.Name.Length > 0 && !e.Name.StartsWith('.') && !e.Name.StartsWith('$') && e.Name != "lost+found" && e.Name != "System Volume Information")
                .OrderBy(e => e.Name, NaturalComparer.Instance)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return [];
        }
    }

    /// <summary>The folder above <paramref name="dir"/>, or null at the top ("/", "C:\", "\\server\share").</summary>
    public static string? Parent(string dir)
    {
        var trimmed = dir.Length > 1 ? dir.TrimEnd('/', '\\') : dir;
        if (trimmed.Length == 0 || trimmed.Length == 2 && trimmed[1] == ':')
        {
            return null;
        }
        try
        {
            var p = System.IO.Path.GetDirectoryName(trimmed);
            return string.IsNullOrEmpty(p) ? null : p;
        }
        catch (Exception e) when (e is ArgumentException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>
    /// A path typed on the keyboard, tidied: "~" is home, "smb://nas/films" and "\\nas\films" are
    /// the UNC path on Windows, quotes around a pasted path are dropped. Null when it isn't a full path.
    /// </summary>
    public static string? Normalize(string typed, string home)
    {
        var t = typed.Trim().Trim('"', '\'').Trim();
        if (t.Length == 0)
        {
            return null;
        }
        if (t.StartsWith("file://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(t, UriKind.Absolute, out var file))
        {
            t = file.LocalPath;
        }
        if (OperatingSystem.IsWindows() && t.StartsWith("smb://", StringComparison.OrdinalIgnoreCase))
        {
            t = @"\\" + t[6..].Replace('/', '\\');
        }
        if (t == "~")
        {
            return home;
        }
        if (t.StartsWith("~/", StringComparison.Ordinal) || t.StartsWith("~\\", StringComparison.Ordinal))
        {
            t = System.IO.Path.Combine(home, t[2..]);
        }
        if (!System.IO.Path.IsPathRooted(t) || t.Contains("://", StringComparison.Ordinal))
        {
            return null;
        }
        return t.Length > 3 ? t.TrimEnd('/', '\\') : t;
    }

    /// <summary>Counts the videos in a folder and its subfolders (stops at <paramref name="cap"/>, or when cancelled: a big share takes a while).</summary>
    public static int CountVideos(string dir, int cap, CancellationToken ct)
    {
        var count = 0;
        var pending = new Stack<(string Dir, int Depth)>();
        pending.Push((dir, 0));
        var opts = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        while (pending.Count > 0 && count < cap && !ct.IsCancellationRequested)
        {
            var (d, depth) = pending.Pop();
            try
            {
                foreach (var e in Directory.EnumerateFileSystemEntries(d, "*", opts))
                {
                    if (ct.IsCancellationRequested || count >= cap)
                    {
                        break;
                    }
                    if (OpenArgs.VideoExtensions.Contains(System.IO.Path.GetExtension(e)))
                    {
                        count++;
                    }
                    else if (depth < 6 && Directory.Exists(e) && !System.IO.Path.GetFileName(e).StartsWith('.'))
                    {
                        pending.Push((e, depth + 1));
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return count;
    }

    /// <summary>A name for a new folder source: the folder's own name, "Home" for home.</summary>
    public static string SuggestName(string path, string home)
    {
        if (SamePath(path, home))
        {
            return "Home";
        }
        var leaf = System.IO.Path.GetFileName(path.TrimEnd('/', '\\'));
        return leaf.Length > 0 ? leaf : path;
    }

    /// <summary>A guess at what a folder holds from its name ("TV Shows" → shows), else movies.</summary>
    public static string GuessKind(string path)
    {
        var leaf = System.IO.Path.GetFileName(path.TrimEnd('/', '\\')).ToLowerInvariant();
        if (leaf.Contains("tv") || leaf.Contains("show") || leaf.Contains("series") || leaf.Contains("serie") || leaf.Contains("anime"))
        {
            return LocalFolder.Shows;
        }
        if (leaf.Contains("clip") || leaf.Contains("recording") || leaf.Contains("capture") || leaf == "videos")
        {
            return LocalFolder.Videos;
        }
        return LocalFolder.Movies;
    }

    private static bool Exists(string path)
    {
        try
        {
            return Directory.Exists(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(a.TrimEnd('/', '\\'), b.TrimEnd('/', '\\'), OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
}
