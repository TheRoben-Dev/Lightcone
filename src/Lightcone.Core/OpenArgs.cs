using System.Text;

namespace Lightcone.Core;

/// <summary>What a command line asks Lightcone to open (`lightcone movie.mkv`, `Lightcone.x86_64 --enqueue a.flac`).</summary>
/// <param name="Items">Local paths (absolute) and http(s) URLs, in the order given. Folders are not expanded yet.</param>
/// <param name="Enqueue">Add to the running queue instead of replacing it.</param>
/// <param name="QuitOnEnd">Quit when this playback ends instead of going to Home.</param>
public sealed record OpenRequest(IReadOnlyList<string> Items, bool Enqueue = false, bool QuitOnEnd = false)
{
    public bool HasItems => Items.Count > 0;
}

/// <summary>
/// Turns command-line arguments into things to play: local paths (relative or absolute), file://
/// URIs (percent-decoded) and http(s) URLs. A folder plays its media files in natural sort order.
/// Pure functions, so the tests cover them without starting playback.
/// </summary>
public static class OpenArgs
{
    public const string EnqueueFlag = "--enqueue";
    public const string QuitOnEndFlag = "--quit-on-end";

    /// <summary>Video containers the bundled libmpv plays.</summary>
    public static readonly IReadOnlySet<string> VideoExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mkv", ".mp4", ".m4v", ".webm", ".mov", ".avi", ".mpg", ".mpeg", ".m2v", ".ts", ".m2ts", ".mts", ".wmv", ".flv",
        ".ogv", ".3gp", ".vob", ".divx", ".asf", ".y4m",
    };

    /// <summary>Audio files: these open in the music player.</summary>
    public static readonly IReadOnlySet<string> AudioExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".ogg", ".oga", ".opus", ".wav", ".m4a", ".m4b", ".aac", ".wma", ".aiff", ".aif", ".ape", ".wv",
        ".mka", ".alac", ".dsf", ".mpc", ".tta",
    };

    /// <summary>Godot's own options that take a value (`--rendering-driver opengl3`): the value is not a file.</summary>
    private static readonly HashSet<string> GodotValueOptions = new(StringComparer.Ordinal)
    {
        "--path", "--main-pack", "--render-thread", "--remote-fs", "--remote-fs-password", "--audio-driver", "--display-driver",
        "--rendering-method", "--rendering-driver", "--gpu-index", "--text-driver", "--tablet-driver", "--xr-mode", "--log-file",
        "--resolution", "--position", "--screen", "-s", "--script", "--main-loop", "--frame-delay", "--time-scale", "--max-fps",
        "--fixed-fps", "--quit-after", "--remote-debug", "--write-movie", "--scene", "--language", "-l", "--accessibility",
        "--wid", "--export-release", "--export-debug", "--export-pack", "--display-screen", "--profile-gpu",
    };

    /// <summary>Lightcone's own user arguments (after `--`) that take a value (`--smoke &lt;dir&gt;`).</summary>
    private static readonly string[] AppValueOptions = ["--smoke", "--render-sounds", "--ui-bench"];

    public static bool IsUrl(string s) =>
        s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    public static bool IsAudio(string pathOrUrl) => AudioExtensions.Contains(Extension(pathOrUrl));

    public static bool IsMedia(string pathOrUrl) => IsAudio(pathOrUrl) || VideoExtensions.Contains(Extension(pathOrUrl));

    /// <summary>The extension of a path, or of a URL's path (query and fragment ignored).</summary>
    public static string Extension(string pathOrUrl)
    {
        var s = pathOrUrl;
        if (IsUrl(s) && Uri.TryCreate(s, UriKind.Absolute, out var u))
        {
            s = u.AbsolutePath;
        }
        return Path.GetExtension(s);
    }

    /// <summary>
    /// Parses the CLI's arguments (`lightcone a.mkv --enqueue b.mkv`). Flags may come anywhere;
    /// "--" ends flags (a file called "--x" can follow it). Unknown flags are returned in <paramref name="unknown"/>.
    /// </summary>
    public static OpenRequest Parse(IEnumerable<string> args, string cwd, out IReadOnlyList<string> unknown, Func<string, bool>? exists = null)
    {
        var items = new List<string>();
        var bad = new List<string>();
        bool enqueue = false, quit = false, literal = false;
        foreach (var a in args)
        {
            if (!literal && a == "--")
            {
                literal = true;
            }
            else if (!literal && a == EnqueueFlag)
            {
                enqueue = true;
            }
            else if (!literal && a == QuitOnEndFlag)
            {
                quit = true;
            }
            else if (!literal && a.StartsWith('-') && a.Length > 1)
            {
                bad.Add(a);
            }
            else if (Normalize(a, cwd, exists) is { } item)
            {
                items.Add(item);
            }
        }
        unknown = bad;
        return new OpenRequest(items, enqueue, quit);
    }

    /// <summary>
    /// What the Godot app was started with: positional arguments Godot passed through
    /// (<c>OS.GetCmdlineArgs</c>, its own options and their values skipped) and Lightcone's user
    /// arguments after "--" (where the CLI puts them, and the legacy <c>--play=&lt;url&gt;</c>).
    /// </summary>
    public static OpenRequest FromApp(IReadOnlyList<string> engineArgs, IReadOnlyList<string> userArgs, string cwd, Func<string, bool>? exists = null)
    {
        var items = new List<string>();
        bool enqueue = false, quit = false;
        for (var i = 0; i < engineArgs.Count; i++)
        {
            var a = engineArgs[i];
            if (a == EnqueueFlag)
            {
                enqueue = true;
            }
            else if (a == QuitOnEndFlag)
            {
                quit = true;
            }
            else if (GodotValueOptions.Contains(a))
            {
                i++;
            }
            else if (!a.StartsWith('-') && a.Length > 0 && !IsGodotProjectArg(a) && Normalize(a, cwd, exists) is { } item)
            {
                items.Add(item);
            }
        }
        for (var i = 0; i < userArgs.Count; i++)
        {
            var a = userArgs[i];
            if (a == EnqueueFlag)
            {
                enqueue = true;
            }
            else if (a == QuitOnEndFlag)
            {
                quit = true;
            }
            else if (a.StartsWith("--play=", StringComparison.Ordinal) && Normalize(a["--play=".Length..], cwd, exists) is { } played)
            {
                items.Add(played);
            }
            else if (AppValueOptions.Any(o => a == o || a.StartsWith(o + "=", StringComparison.Ordinal)))
            {
                i++;  // its value (a folder) is not something to play
            }
            else if (!a.StartsWith('-') && a.Length > 0 && Normalize(a, cwd, exists) is { } item)
            {
                items.Add(item);
            }
        }
        return new OpenRequest(items, enqueue, quit);
    }

    /// <summary>Arguments Godot itself acts on (a scene or project file): never media.</summary>
    private static bool IsGodotProjectArg(string a) =>
        a.EndsWith("project.godot", StringComparison.Ordinal) || a.EndsWith(".tscn", StringComparison.Ordinal) || a.EndsWith(".scn", StringComparison.Ordinal);

    /// <summary>
    /// The arguments to restart the app with, minus the media it was opened with (a restart for a
    /// theme or an update must not play the file again) and the open flags.
    /// </summary>
    public static string[] WithoutItems(IReadOnlyList<string> args, string cwd)
    {
        var kept = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a is EnqueueFlag or QuitOnEndFlag || a.StartsWith("--play=", StringComparison.Ordinal))
            {
                continue;
            }
            if (GodotValueOptions.Contains(a) || AppValueOptions.Contains(a))
            {
                kept.Add(a);
                if (i + 1 < args.Count)
                {
                    kept.Add(args[++i]);
                }
                continue;
            }
            if (!a.StartsWith('-') && a.Length > 0 && !IsGodotProjectArg(a) && Normalize(a, cwd) != null)
            {
                continue;
            }
            kept.Add(a);
        }
        return [.. kept];
    }

    /// <summary>
    /// One argument as something mpv can open: an absolute local path, or an http(s) URL as given
    /// (or a library item's lightcone://play/ URI, see <see cref="ItemUri"/>).
    /// Relative paths resolve against <paramref name="cwd"/>; file:// URIs are percent-decoded
    /// (Godot already decodes them in its own argument list, so a path that exists as given wins).
    /// Null for what isn't a path or URL (other schemes).
    /// </summary>
    public static string? Normalize(string arg, string cwd, Func<string, bool>? exists = null)
    {
        if (string.IsNullOrWhiteSpace(arg))
        {
            return null;
        }
        if (IsUrl(arg))
        {
            return arg;
        }
        if (ItemUri.Is(arg))
        {
            return ItemUri.IdOf(arg) != null ? arg : null;  // a library item: played from the library
        }
        if (arg.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            var rest = arg[5..];
            if (rest.StartsWith("//", StringComparison.Ordinal))
            {
                rest = rest[2..];
                // file://host/path: only the local host (empty or "localhost") is ours.
                var slash = rest.IndexOf('/');
                if (slash < 0)
                {
                    return null;
                }
                var host = rest[..slash];
                if (host.Length > 0 && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                rest = rest[slash..];
            }
            var cut = rest.IndexOfAny(['?', '#']);
            var raw = cut >= 0 ? rest[..cut] : rest;
            if (exists != null && exists(raw))
            {
                return raw;  // already decoded (Godot does that to file:// arguments)
            }
            var decoded = PercentDecode(raw);
            if (OperatingSystem.IsWindows() && decoded.Length > 2 && decoded[0] == '/' && decoded[2] == ':')
            {
                decoded = decoded[1..];  // file:///C:/x -> C:/x
            }
            return decoded;
        }
        if (arg.Contains("://", StringComparison.Ordinal))
        {
            return null;  // smb://, ftp:// ...: not handled here
        }
        var expanded = arg == "~" || arg.StartsWith("~/", StringComparison.Ordinal)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), arg.Length > 2 ? arg[2..] : "")
            : arg;
        return Path.GetFullPath(Path.IsPathRooted(expanded) ? expanded : Path.Combine(cwd, expanded));
    }

    /// <summary>%XX escapes decoded as UTF-8 bytes; a stray '%' stays as it is.</summary>
    public static string PercentDecode(string s)
    {
        if (!s.Contains('%'))
        {
            return s;
        }
        var bytes = new List<byte>(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '%' && i + 2 < s.Length && IsHex(s[i + 1]) && IsHex(s[i + 2]))
            {
                bytes.Add(Convert.ToByte(s.Substring(i + 1, 2), 16));
                i += 2;
            }
            else
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(s[i].ToString()));
            }
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private static bool IsHex(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';

    /// <summary>Items with folders replaced by the media files in them (not recursive, hidden files skipped), in natural order.</summary>
    public static IReadOnlyList<string> Expand(IEnumerable<string> items)
    {
        var list = new List<string>();
        foreach (var item in items)
        {
            if (!IsUrl(item) && !ItemUri.Is(item) && Directory.Exists(item))
            {
                IEnumerable<string> files;
                try
                {
                    files = Directory.EnumerateFiles(item);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
                list.AddRange(files.Where(f => !Path.GetFileName(f).StartsWith('.') && IsMedia(f))
                    .OrderBy(f => Path.GetFileName(f), NaturalComparer.Instance));
            }
            else
            {
                list.Add(item);
            }
        }
        return list;
    }

    /// <summary>A title for an opened item: the file name without extension, or the URL's last path segment.</summary>
    public static string TitleOf(string item)
    {
        if (IsUrl(item) && Uri.TryCreate(item, UriKind.Absolute, out var u))
        {
            var seg = PercentDecode(u.AbsolutePath.TrimEnd('/'));
            var name = Path.GetFileNameWithoutExtension(seg);
            return name.Length > 0 ? name : u.Host;
        }
        return Path.GetFileNameWithoutExtension(item.TrimEnd('/', '\\'));
    }
}

/// <summary>"Episode 2" before "Episode 10": runs of digits compare as numbers, the rest without case.</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }
        if (x == null || y == null)
        {
            return x == null ? -1 : 1;
        }
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                var si = i;
                var sj = j;
                while (i < x.Length && char.IsAsciiDigit(x[i]))
                {
                    i++;
                }
                while (j < y.Length && char.IsAsciiDigit(y[j]))
                {
                    j++;
                }
                var a = x[si..i].TrimStart('0');
                var b = y[sj..j].TrimStart('0');
                var c = a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
                if (c != 0)
                {
                    return c;
                }
            }
            else
            {
                var c = char.ToLowerInvariant(x[i]).CompareTo(char.ToLowerInvariant(y[j]));
                if (c != 0)
                {
                    return c;
                }
                i++;
                j++;
            }
        }
        var rest = (x.Length - i).CompareTo(y.Length - j);
        return rest != 0 ? rest : string.CompareOrdinal(x, y);
    }
}
