using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>What a file name says it is: "Dune.Part.Two.2024.2160p.mkv", "The.Bear.S02E03.1080p.mkv".</summary>
public sealed record NameGuess(string Kind, string Title, int? Year, int? Season, int? Episode, int? EpisodeEnd, string? Quality);

public static partial class NameParser
{
    private static readonly string[] Junk =
    [
        "2160p", "1080p", "1080i", "720p", "576p", "480p", "4k", "uhd", "bluray", "blu-ray", "bdrip", "brrip", "bdremux", "remux", "web-dl", "webdl", "webrip", "web",
        "hdtv", "dvdrip", "dvd", "x264", "x265", "h264", "h265", "h.264", "h.265", "hevc", "avc", "av1", "10bit", "8bit", "hdr", "hdr10", "dv", "dovi", "dolby", "atmos",
        "truehd", "dts", "dts-hd", "ddp5", "dd5", "aac", "ac3", "eac3", "flac", "proper", "repack", "extended", "unrated", "remastered", "imax", "multi", "subs",
        "hybrid", "amzn", "nf", "dsnp", "hmax", "atvp", "criterion",
    ];

    [GeneratedRegex(@"[Ss](\d{1,2})[ ._-]?[Ee](\d{1,3})(?:[-_ ]?[Ee](\d{1,3})|-(\d{1,3})(?![\dpPiI]))?")]
    private static partial Regex SxxEyy();

    [GeneratedRegex(@"\b(\d{1,2})x(\d{2,3})\b")]
    private static partial Regex NxNN();

    [GeneratedRegex(@"(?:^|[\s(\[])((?:19|20)\d{2})(?:$|[\s)\]])")]
    private static partial Regex YearRx();

    [GeneratedRegex(@"\b(2160p|1080p|720p|4k|uhd)\b", RegexOptions.IgnoreCase)]
    private static partial Regex QualityRx();

    [GeneratedRegex(@"\[[^\]]*\]|\{[^}]*\}")]
    private static partial Regex Brackets();

    public static NameGuess Parse(string fileName, string? parentFolder = null)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var quality = QualityRx().Match(stem) is { Success: true } q ? q.Value.ToLowerInvariant() switch { "4k" or "uhd" => "2160p", var v => v } : null;
        var clean = Brackets().Replace(stem, " ");
        clean = Regex.Replace(clean, @"[._]+", " ").Trim();

        var ep = SxxEyy().Match(clean);
        Match? alt = ep.Success ? null : NxNN().Match(clean);
        if (ep.Success || alt is { Success: true })
        {
            var m = ep.Success ? ep : alt!;
            var show = Tidy(clean[..m.Index]);
            if (show.Length == 0 && parentFolder != null)
            {
                show = Tidy(Regex.Replace(Path.GetFileName(parentFolder), @"[._]+", " "));
                show = Regex.Replace(show, @"\s*[Ss]eason\s*\d+.*$|\s*[Ss]\d{1,2}$", "").Trim();
            }
            var year = YearRx().Match(show) is { Success: true } y ? int.Parse(y.Groups[1].Value, CultureInfo.InvariantCulture) : (int?)null;
            if (year != null)
            {
                show = Tidy(YearRx().Replace(show, " "));
            }
            var endGroup = ep.Success ? (ep.Groups[3].Success ? ep.Groups[3] : ep.Groups[4].Success ? ep.Groups[4] : null) : null;
            var end = endGroup != null ? int.Parse(endGroup.Value, CultureInfo.InvariantCulture) : (int?)null;
            return new NameGuess("episode", show, year, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), end, quality);
        }

        // Movie: the title runs up to the year (the last plausible one, for "2001 A Space Odyssey 1968") or the first junk word.
        int? movieYear = null;
        var cut = clean.Length;
        var years = YearRx().Matches(clean).Where(x => x.Groups[1].Index > 0).ToList();
        if (years.Count > 0)
        {
            var last = years[^1];
            movieYear = int.Parse(last.Groups[1].Value, CultureInfo.InvariantCulture);
            cut = last.Groups[1].Index;
        }
        var words = clean[..cut].Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var stop = words.FindIndex(w => Junk.Contains(w.Trim('(', ')', '-').ToLowerInvariant()));
        if (stop > 0)
        {
            words = words.Take(stop).ToList();
        }
        var title = Tidy(string.Join(' ', words));
        if (title.Length == 0 && parentFolder != null)
        {
            var parent = Parse(Path.GetFileName(parentFolder) + ".mkv");
            return parent with { Quality = quality ?? parent.Quality };
        }
        return new NameGuess("movie", title, movieYear, null, null, null, quality);
    }

    private static string Tidy(string s) => Regex.Replace(s.Replace('(', ' ').Replace(')', ' '), @"\s+", " ").Trim(' ', '-', '.');

    /// <summary>Folder and file names safe on Linux, Windows (Samba) and macOS.</summary>
    public static string Safe(string s)
    {
        var bad = "<>:\"/\\|?*";
        var sb = new StringBuilder();
        foreach (var c in s)
        {
            sb.Append(bad.Contains(c) || char.IsControl(c) ? ' ' : c);
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim().TrimEnd('.');
    }

    public static string Normalize(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in d)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }
        var n = sb.ToString();
        return n.StartsWith("the", StringComparison.Ordinal) && n.Length > 6 ? n[3..] : n;
    }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InboxStatus
{
    Waiting,   // still being copied, or not looked at yet
    Review,    // needs a person: unsure match, duplicate, or no library for it
    Filed,     // moved into a library
    Failed,
}

/// <summary>One file in the Inbox (or a watched folder) and what the sorter made of it.</summary>
public sealed record InboxEntry
{
    public required string Id { get; init; }
    public required string Path { get; init; }
    public long Size { get; init; }
    public DateTime Added { get; init; } = DateTime.UtcNow;
    public InboxStatus Status { get; init; } = InboxStatus.Waiting;
    public NameGuess? Guess { get; init; }
    public List<MatchCandidate> Candidates { get; init; } = [];
    public string? Message { get; init; }
    public string? Target { get; init; }
    public string? AddedBy { get; init; }
    public bool Duplicate { get; init; }

    /// <summary>What the uploader said it is ("movie" or "episode"); null lets the sorter decide.</summary>
    public string? WantKind { get; init; }

    /// <summary>The library folder the uploader picked; null means the best one for the kind.</summary>
    public string? WantLibrary { get; init; }
}

/// <summary>A library folder media can go to, with room left on its drive.</summary>
public sealed record Destination(string Type, string Library, string Path, long? Free, long? Total, bool Network, bool Writable);

public sealed record MatchCandidate(string Name, int? Year, string? Overview, string? Image, string? TmdbId, string? TvdbId, string? ImdbId);

/// <summary>
/// The one place uploads go, picked by an admin: an Uploads folder with a folder for movies and one for shows, each
/// of them in the library for its kind. Mount is the disk or share it was on then, to tell when that is gone.
/// </summary>
public sealed record UploadHome(string Folder, string Movies, string Shows, string? Mount)
{
    public string For(string type) => type == "tvshows" ? Shows : Movies;
}

public sealed record IngestSettings
{
    /// <summary>Where uploads go; null lets the uploader pick a library folder.</summary>
    public UploadHome? Home { get; init; }

    /// <summary>Extra folders the sorter watches like the Inbox (files there are moved into libraries).</summary>
    public List<string> Watched { get; init; } = [];

    /// <summary>File confident matches without asking.</summary>
    public bool AutoFile { get; init; } = true;

    public List<InboxEntry> Entries { get; init; } = [];

    /// <summary>Hidden staging folders inside library folders that uploads have used (watched like the Inbox).</summary>
    public List<string> Staging { get; init; } = [];
}

/// <summary>An upload in progress (resumable: the client asks for the offset and continues).</summary>
/// <remarks>
/// Name may keep up to two parent folders ("Show/Season 1/01.mkv"). Dir is where the bytes go: a hidden
/// staging folder on the drive of the chosen library folder, so a big upload never fills the system disk
/// and filing it is a rename. Old uploads without Dir used the Inbox.
/// </remarks>
public sealed record UploadInfo(string Id, string Name, long Size, string AccountId, DateTime Started,
    string? Dir = null, string? Kind = null, string? Library = null, string? Type = null);

/// <summary>
/// Getting media onto the server: resumable uploads into the Inbox, and the sorter that names each
/// file the way Jellyfin likes (Movies/Title (Year) [tmdbid-N]/…, Shows/Show/Season 01/…), moves it
/// into a library and asks Jellyfin to scan only that folder. Unsure matches wait for a person.
/// </summary>
public sealed class Ingest
{
    public static readonly HashSet<string> VideoExt = new(StringComparer.OrdinalIgnoreCase)
        { ".mkv", ".mp4", ".m4v", ".avi", ".mov", ".ts", ".m2ts", ".webm", ".wmv", ".mpg", ".mpeg", ".iso" };
    public static readonly HashSet<string> SubExt = new(StringComparer.OrdinalIgnoreCase)
        { ".srt", ".ass", ".ssa", ".vtt", ".sub", ".idx", ".sup" };

    /// <summary>The hidden folder inside a library folder that uploads are written to (Jellyfin skips it).</summary>
    public const string StagingName = ".lightcone-incoming";

    private readonly ServerOptions _opts;
    private readonly JellyfinAdmin _jellyfin;
    private readonly Households _households;
    private readonly string _file;
    private readonly object _gate = new();
    private IngestSettings _settings;
    private readonly ConcurrentDictionary<string, UploadInfo> _uploads = new();
    private readonly ConcurrentDictionary<string, (long Size, DateTime Seen)> _settle = new();
    private readonly SemaphoreSlim _pass = new(1, 1);
    private readonly List<FileSystemWatcher> _watchers = [];
    private Timer? _timer;
    private int _kick;

    public Ingest(ServerOptions opts, JellyfinAdmin jellyfin, Households households, string file)
    {
        _opts = opts;
        _jellyfin = jellyfin;
        _households = households;
        _file = file;
        _settings = Load(file);
        TryCreate(InboxDir);
        TryCreate(UploadsDir);
    }

    public string InboxDir => _opts.InboxDir;
    private string UploadsDir => Path.Combine(_opts.InboxDir, ".uploads");

    public IngestSettings Settings
    {
        get
        {
            lock (_gate)
            {
                return _settings;
            }
        }
    }

    public IReadOnlyList<InboxEntry> Entries => Settings.Entries;

    /// <summary>Starts the sorter (once Jellyfin is ready): a pass every 20 s, sooner when files appear.</summary>
    public void Start()
    {
        if (_timer != null)
        {
            return;
        }
        Rewatch();
        _timer = new Timer(_ => _ = PassAsync(), null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(20));
    }

    private void Rewatch()
    {
        lock (_watchers)
        {
            foreach (var w in _watchers)
            {
                w.Dispose();
            }
            _watchers.Clear();
            foreach (var dir in Roots().Where(Directory.Exists))
            {
                try
                {
                    var w = new FileSystemWatcher(dir) { IncludeSubdirectories = true, EnableRaisingEvents = true };
                    w.Created += (_, _) => Kick();
                    w.Renamed += (_, _) => Kick();
                    _watchers.Add(w);
                }
                catch (Exception e) when (e is IOException or ArgumentException or PlatformNotSupportedException)
                {
                    AppLog.Warn($"server: can't watch {dir}: {e.Message}");
                }
            }
        }
    }

    private void Kick()
    {
        if (Interlocked.Exchange(ref _kick, 1) == 0)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(12));
                Interlocked.Exchange(ref _kick, 0);
                await PassAsync();
            });
        }
    }

    private IEnumerable<string> Roots() => new[] { InboxDir }.Concat(Settings.Watched).Concat(Settings.Staging);

    // ------------------------------------------------------------------ uploads

    public static bool Allowed(string name)
    {
        var ext = Path.GetExtension(name);
        return VideoExt.Contains(ext) || SubExt.Contains(ext);
    }

    /// <summary>
    /// Starts an upload. kind is "auto", "movie" or "episode"; picks maps a library type
    /// ("movies", "tvshows") to the library folder the person chose for it. The bytes are
    /// written on that folder's drive, never on the system disk unless a library lives there.
    /// </summary>
    public async Task<UploadInfo> StartUploadAsync(string name, long size, string accountId, string? kind, IReadOnlyDictionary<string, string?> picks, CancellationToken ct)
    {
        var rel = SafeRelative(name);
        var file = Path.GetFileName(rel);
        if (file.Length == 0 || !Allowed(file))
        {
            throw new InvalidOperationException("Only video and subtitle files can be added.");
        }
        if (size <= 0 || size > 512L * 1024 * 1024 * 1024)
        {
            throw new InvalidOperationException("That file size doesn't look right.");
        }
        var want = kind is "movie" or "episode" ? kind : null;
        var parent = Path.GetDirectoryName(rel) is { Length: > 0 } d ? d : null;
        var guess = NameParser.Parse(file, parent);
        var type = (want ?? guess.Kind) == "episode" ? "tvshows" : "movies";
        var dests = await DestinationsAsync(ct);
        picks.TryGetValue(type, out var picked);
        var (dest, why) = Place(dests, type, picked, type == "tvshows" ? guess.Title : null);
        if (why != null)
        {
            throw new InvalidOperationException(why);
        }
        if (dest == null)
        {
            throw new InvalidOperationException(NoLibrary(type));
        }
        if (Settings.Home == null && picked is { Length: > 0 } && !SamePath(dest.Path, picked))
        {
            throw new InvalidOperationException($"{picked} isn't a {TypeName(type)} library folder any more. Pick another one.");
        }
        if (!dest.Writable)
        {
            throw new InvalidOperationException($"Lightcone can only read {dest.Path}. Settings › Storage shows why and how to change it. Or pick another folder.");
        }
        var staging = Path.Combine(dest.Path, StagingName);
        var parts = Path.Combine(staging, ".parts");
        try
        {
            Directory.CreateDirectory(parts);
            OwnDir(staging);
            // Jellyfin skips dot-folders already; .ignore makes sure (10.9+), so half-sorted files never show up.
            var ignore = Path.Combine(staging, ".ignore");
            if (!File.Exists(ignore))
            {
                File.WriteAllText(ignore, "");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Couldn't write to {dest.Path}. Settings › Storage shows why and how to change it. Or pick another folder.");
        }
        var free = FreeBytes(staging);
        if (free != null && free < size + 512L * 1024 * 1024)
        {
            throw new InvalidOperationException($"Not enough space on {dest.Path} for this file ({Gb(size)} needed, {Gb(free.Value)} free).{(Settings.Home == null ? " Pick another drive." : "")}");
        }
        if (!Settings.Staging.Contains(staging))
        {
            Mutate(s => s with { Staging = s.Staging.Append(staging).Distinct().ToList() });
            Rewatch();
        }
        var info = new UploadInfo(Guid.NewGuid().ToString("N"), rel, size, accountId, DateTime.UtcNow, parts, want, dest.Path, type);
        _uploads[info.Id] = info;
        File.WriteAllText(MetaPath(info.Id), JsonSerializer.Serialize(info, Json.Options));
        File.Create(PartPath(info)).Dispose();
        AppLog.Info($"server: upload started: {rel} ({Gb(size)}) to {dest.Path}");
        return info;
    }

    /// <summary>Every library folder, with free space, for the upload picker.</summary>
    public async Task<List<Destination>> DestinationsAsync(CancellationToken ct)
    {
        var libs = await _jellyfin.LibrariesAsync(ct);
        var list = new List<Destination>();
        foreach (var l in libs.EnumerateArray())
        {
            var type = l.TryGetProperty("CollectionType", out var t) ? t.GetString() : null;
            if (type is not ("movies" or "tvshows") || !l.TryGetProperty("Locations", out var locs))
            {
                continue;
            }
            var lib = l.TryGetProperty("Name", out var n) ? n.GetString() ?? type : type;
            foreach (var p in locs.EnumerateArray())
            {
                if (p.GetString() is not { Length: > 0 } path || !Directory.Exists(path) || list.Any(x => x.Type == type && SamePath(x.Path, path)))
                {
                    continue;
                }
                long? total = null;
                try
                {
                    total = new DriveInfo(Path.GetFullPath(path)).TotalSize;
                }
                catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
                {
                }
                list.Add(new Destination(type, lib, path, FreeBytes(path), total, ServerApi.IsNetwork(path), Writable(path)));
            }
        }
        return list;
    }

    /// <summary>
    /// The folder a file of this type goes to: the one picked (if it still is one), else the folder that
    /// already has this show, else the writable folder with the most room.
    /// </summary>
    public static Destination? Choose(IReadOnlyList<Destination> dests, string type, string? picked, string? show)
    {
        var ofType = dests.Where(d => d.Type == type).ToList();
        if (picked is { Length: > 0 } && ofType.FirstOrDefault(d => SamePath(d.Path, picked)) is { } p)
        {
            return p;
        }
        return WithShow(ofType.Where(d => d.Writable), show) ?? ofType.OrderByDescending(d => d.Writable).ThenByDescending(d => d.Free ?? -1).FirstOrDefault();
    }

    private static Destination? WithShow(IEnumerable<Destination> dests, string? show)
    {
        if (show is not { Length: > 0 })
        {
            return null;
        }
        var want = NameParser.Normalize(show);
        foreach (var d in dests)
        {
            try
            {
                if (Directory.EnumerateDirectories(d.Path).Any(x => NameParser.Normalize(ShowFolderTitle(Path.GetFileName(x))) == want))
                {
                    return d;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return null;
    }

    // ------------------------------------------------------------------ the upload location

    /// <summary>Where a file goes: the upload location when there is one (or why it can't go there), else <see cref="Choose"/>.</summary>
    private (Destination? Dest, string? Why) Place(IReadOnlyList<Destination> dests, string type, string? picked, string? show)
    {
        if (Settings.Home is not { } home)
        {
            return (Choose(dests, type, picked, show), null);
        }
        return HomeTrouble(home, dests, type) is { } t ? (null, t.Text) : (AtHome(dests, home, type, show, ClipsApi.Device), null);
    }

    /// <summary>
    /// The upload location's folder for this type. An episode of a show that already has a folder in another library
    /// folder on the same disk or share goes there instead, so a show isn't spread over two folders.
    /// </summary>
    internal static Destination? AtHome(IReadOnlyList<Destination> dests, UploadHome home, string type, string? show, Func<string, string?> drive)
    {
        var at = dests.FirstOrDefault(d => d.Type == type && SamePath(d.Path, home.For(type)));
        if (at == null || show is not { Length: > 0 })
        {
            return at;
        }
        var on = drive(at.Path);
        return WithShow([at], show) ?? WithShow(dests.Where(d => d.Type == type && d.Writable && d != at && on != null && drive(d.Path) == on), show) ?? at;
    }

    /// <summary>Why nothing can go to the upload location now, or null. Nothing goes anywhere else instead.</summary>
    public (string State, string Text)? HomeTrouble(UploadHome home, IReadOnlyList<Destination> dests, string type)
    {
        // Without its share, the path can still be there as an empty folder on the system disk.
        if (home.Mount is { } m && OperatingSystem.IsLinux() && StorageCheck.ReadMounts().All(x => x.Target != m) || !Directory.Exists(home.Folder))
        {
            return ("offline", $"The place for uploads, {home.Folder}, can’t be reached right now. Check that the NAS or disk is on and connected.");
        }
        var folder = home.For(type);
        if (!Directory.Exists(folder) || dests.FirstOrDefault(d => d.Type == type && SamePath(d.Path, folder)) is not { } dest)
        {
            return ("gone", $"{folder} is gone or not in the {TypeName(type)} library any more. An admin can choose the place for uploads again under Settings › Storage.");
        }
        return dest.Writable ? null : ("readonly", $"Lightcone can only read {folder}. Settings › Storage shows why and how to change it.");
    }

    public void SetHome(UploadHome? home)
    {
        Mutate(s => s with { Home = home });
        Kick();
    }

    private static string? NoRoom(string folder, long size) =>
        FreeBytes(folder) is { } free && free < size + 512L * 1024 * 1024 ? $"Not enough space on {folder} for this file ({Gb(size)} needed, {Gb(free)} free)." : null;

    /// <summary>The show's own folder and season folder when it has them ("The Bear/Season 1"), else the ones Lightcone names itself.</summary>
    internal static string SeasonFolder(string library, string showFolder, string title, int? year, int season)
    {
        static List<string> In(string dir) => Directory.Exists(dir) ? Directory.EnumerateDirectories(dir).Select(d => Path.GetFileName(d)).Where(d => !d.StartsWith('.')).ToList() : [];
        var want = NameParser.Normalize(title);
        var show = In(library).Where(d => NameParser.Normalize(ShowFolderTitle(d)) == want)
            .Where(d => Regex.Match(d, @"\(((?:19|20)\d{2})\)") is not { Success: true } m || year == null || m.Groups[1].Value == $"{year}")
            .OrderByDescending(d => d == showFolder).ThenByDescending(d => year != null && d.Contains($"({year})", StringComparison.Ordinal)).FirstOrDefault() ?? showFolder;
        var at = Path.Combine(library, show);
        var own = In(at).FirstOrDefault(d => season == 0 ? d.Equals("Specials", StringComparison.OrdinalIgnoreCase)
            : Regex.Match(d, @"^(?:Season|S)\s*0*(\d{1,2})$", RegexOptions.IgnoreCase) is { Success: true } m && int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) == season);
        return Path.Combine(at, own ?? (season == 0 ? "Specials" : $"Season {season:00}"));
    }

    /// <summary>
    /// Copies of the same film or episode in the other library folders, whatever those call it: "Heat.1995.1080p/…",
    /// "Heat (1995).mkv", "The Bear/S02/The.Bear.S02E03.mkv".
    /// </summary>
    internal static List<string> Elsewhere(IEnumerable<Destination> dests, string dir, NameGuess g, string title, int? year)
    {
        var found = new List<string>();
        var want = NameParser.Normalize(title);
        var series = g.Kind == "episode";
        foreach (var d in dests.Where(d => d.Type == (series ? "tvshows" : "movies")))
        {
            try
            {
                foreach (var x in new DirectoryInfo(d.Path).EnumerateFileSystemInfos())
                {
                    var folder = x is DirectoryInfo;
                    if (x.Name.StartsWith('.') || !folder && (series || !VideoExt.Contains(x.Extension)))
                    {
                        continue;
                    }
                    var p = NameParser.Parse(folder ? x.Name + ".mkv" : x.Name);
                    var name = series ? ShowFolderTitle(x.Name) : p.Title;
                    if (NameParser.Normalize(name) != want || p.Year != null && year != null && p.Year != year)
                    {
                        continue;
                    }
                    if (!folder)
                    {
                        found.Add(x.FullName);
                        continue;
                    }
                    var deep = new EnumerationOptions { RecurseSubdirectories = series, MaxRecursionDepth = 2, IgnoreInaccessible = true };
                    var files = Directory.EnumerateFiles(x.FullName, "*", deep).Where(f => VideoExt.Contains(Path.GetExtension(f)) && Path.GetDirectoryName(f) != dir);
                    if (series)
                    {
                        found.AddRange(files.Where(f => NameParser.Parse(f) is { Kind: "episode" } e && e.Season == (g.Season ?? 1) && e.Episode <= (g.Episode ?? 1) && (e.EpisodeEnd ?? e.Episode) >= (g.Episode ?? 1)));
                    }
                    else if (files.OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault() is { } film)
                    {
                        found.Add(film);   // the others are trailers and the like
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return found;
    }

    /// <summary>"The Bear (2022) [tvdbid-1]" → "The Bear".</summary>
    public static string ShowFolderTitle(string folder) =>
        Regex.Replace(folder, @"\s*(\[[^\]]*\]|\((?:19|20)\d{2}\))\s*", " ").Trim();

    private static bool SamePath(string a, string b) =>
        string.Equals(a.TrimEnd('/'), b.TrimEnd('/'), StringComparison.Ordinal);

    private static string TypeName(string type) => type switch { "tvshows" => "TV shows", _ => "Movies" };

    private static string NoLibrary(string type) =>
        $"Add a {TypeName(type)} library first (Settings › Server › Libraries).";

    /// <summary>"Show/Season 1/01.mkv" with each part made safe; at most the last two folders are kept.</summary>
    public static string SafeRelative(string name)
    {
        var parts = name.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(NameParser.Safe).Where(x => x.Length > 0 && x != "." && x != ".." && !x.StartsWith('.')).ToList();
        if (parts.Count == 0)
        {
            return "";
        }
        return string.Join('/', parts.Skip(Math.Max(0, parts.Count - 3)));
    }

    [System.Runtime.InteropServices.DllImport("libc", SetLastError = true, EntryPoint = "access")]
    private static extern int AccessNative(string path, int mode);

    internal static bool Writable(string path) => May(path, 2);

    /// <summary>What the system says we may do, without trying: 4 read, 2 write, 1 enter.</summary>
    internal static bool May(string path, int what)
    {
        if (OperatingSystem.IsWindows())
        {
            return true;
        }
        try
        {
            return AccessNative(path, what) == 0;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return true;
        }
    }

    public UploadInfo? Upload(string id)
    {
        if (!IsId(id))
        {
            return null;
        }
        if (_uploads.TryGetValue(id, out var u))
        {
            return u;
        }
        try
        {
            if (File.Exists(MetaPath(id)) && JsonSerializer.Deserialize<UploadInfo>(File.ReadAllText(MetaPath(id)), Json.Options) is { } m)
            {
                return _uploads[id] = m;
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }

    public long Offset(string id) => Upload(id) is { } u && File.Exists(PartPath(u)) ? new FileInfo(PartPath(u)).Length : 0;

    /// <summary>Appends a chunk at the given offset; returns the new offset and, when complete, the Inbox path.</summary>
    public async Task<(long Offset, string? Done)> AppendAsync(UploadInfo u, long offset, Stream body, CancellationToken ct)
    {
        var part = PartPath(u);
        var have = Offset(u.Id);
        if (offset != have)
        {
            return (have, null);   // the client resumes from what we really have
        }
        await using (var fs = new FileStream(part, FileMode.Append, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true))
        {
            var buf = new byte[1 << 20];
            int n;
            while ((n = await body.ReadAsync(buf, ct)) > 0)
            {
                if (fs.Length + n > u.Size)
                {
                    throw new InvalidOperationException("More data than the file's size.");
                }
                await fs.WriteAsync(buf.AsMemory(0, n), ct);
            }
        }
        have = Offset(u.Id);
        if (have < u.Size)
        {
            return (have, null);
        }
        var root = u.Dir != null ? Path.GetDirectoryName(u.Dir)! : InboxDir;
        var dest = Unique(Path.Combine(root, u.Dir != null ? u.Name : Path.GetFileName(u.Name)));
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Move(part, dest);
        FinishUpload(u);
        Own(dest);
        AppLog.Info($"server: upload finished: {u.Name} ({Gb(u.Size)}) in {root}");
        lock (_gate)
        {
            if (Settings.Entries.All(e => e.Path != dest))
            {
                Mutate(s => s with
                {
                    Entries = s.Entries.Append(new InboxEntry { Id = NewId(), Path = dest, Size = u.Size, AddedBy = u.AccountId, WantKind = u.Kind, WantLibrary = u.Library }).ToList(),
                });
            }
        }
        Kick();
        return (have, dest);
    }

    public void CancelUpload(string id)
    {
        if (!IsId(id))
        {
            return;
        }
        if (Upload(id) is { } u)
        {
            TryDelete(PartPath(u));
        }
        _uploads.TryRemove(id, out _);
        TryDelete(MetaPath(id));
    }

    private void FinishUpload(UploadInfo u)
    {
        TryDelete(MetaPath(u.Id));
        _uploads.TryRemove(u.Id, out _);
    }

    private string PartPath(UploadInfo u) => Path.Combine(u.Dir ?? UploadsDir, u.Id + ".part");
    private string MetaPath(string id) => Path.Combine(UploadsDir, id + ".json");
    private static bool IsId(string id) => id.Length == 32 && id.All(Uri.IsHexDigit);

    // ------------------------------------------------------------------ the sorter

    /// <summary>One look at the Inbox and watched folders: new settled files get matched and filed.</summary>
    public async Task PassAsync()
    {
        if (!_jellyfin.Ready || !await _pass.WaitAsync(0))
        {
            return;
        }
        try
        {
            var known = Settings.Entries.ToDictionary(e => e.Path);
            var seen = new HashSet<string>();
            foreach (var root in Roots().Where(Directory.Exists))
            {
                foreach (var f in SafeEnumerate(root))
                {
                    if (!VideoExt.Contains(Path.GetExtension(f)))
                    {
                        continue;
                    }
                    seen.Add(f);
                    if (known.TryGetValue(f, out var existing) && existing.Status != InboxStatus.Waiting)
                    {
                        continue;
                    }
                    if (!Settled(f))
                    {
                        continue;
                    }
                    var entry = existing ?? new InboxEntry { Id = NewId(), Path = f, Size = new FileInfo(f).Length };
                    entry = await SortAsync(entry, CancellationToken.None);
                    Put(entry);
                }
            }
            // Forget entries whose file is gone (filed long ago, or removed by hand), keeping recent filings for the list.
            Mutate(s => s with
            {
                Entries = s.Entries.Where(e => seen.Contains(e.Path) || e.Status == InboxStatus.Filed && DateTime.UtcNow - e.Added < TimeSpan.FromDays(3)).ToList(),
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException)
        {
            AppLog.Warn($"server: sorter pass: {e.Message}");
        }
        finally
        {
            _pass.Release();
        }
    }

    private bool Settled(string f)
    {
        try
        {
            var size = new FileInfo(f).Length;
            var now = DateTime.UtcNow;
            if (_settle.TryGetValue(f, out var s) && s.Size == size && size > 0 && now - s.Seen > TimeSpan.FromSeconds(10))
            {
                _settle.TryRemove(f, out _);
                return true;
            }
            if (!_settle.TryGetValue(f, out s) || s.Size != size)
            {
                _settle[f] = (size, now);
            }
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private async Task<InboxEntry> SortAsync(InboxEntry e, CancellationToken ct)
    {
        var parent = Path.GetDirectoryName(e.Path);
        var isRoot = Roots().Any(r => Path.GetFullPath(r).TrimEnd('/') == Path.GetFullPath(parent ?? "").TrimEnd('/'));
        var guess = NameParser.Parse(e.Path, isRoot ? null : parent);
        if (e.WantKind is "movie" or "episode" && guess.Kind != e.WantKind)
        {
            // The person said what it is; trust that over the file name.
            guess = e.WantKind == "movie"
                ? guess with { Kind = "movie", Season = null, Episode = null, EpisodeEnd = null }
                : AsEpisode(guess, e.Path, isRoot ? null : parent);
        }
        e = e with { Guess = guess };
        if (guess.Kind == "episode" && guess.Episode == null)
        {
            return e with { Status = InboxStatus.Review, Message = "Which season and episode is this?" };
        }
        if (guess.Title.Length == 0)
        {
            return e with { Status = InboxStatus.Review, Message = "Couldn't read a title from the file name." };
        }
        if (Settings.Home != null)
        {
            // It waits where it is until the upload location is back, rather than going somewhere nobody picked.
            var type = guess.Kind == "episode" ? "tvshows" : "movies";
            var (at, why) = Place(await DestinationsAsync(ct), type, null, null);
            why ??= at == null || ClipsApi.Device(at.Path) == ClipsApi.Device(e.Path) ? null : NoRoom(at.Path, e.Size);
            if (why != null)
            {
                return e with { Status = InboxStatus.Waiting, Message = why };
            }
            e = e with { Message = null };
        }
        List<MatchCandidate> candidates;
        try
        {
            candidates = await SearchAsync(guess.Kind == "episode" ? "Series" : "Movie", guess.Title, guess.Kind == "movie" ? guess.Year : null, ct);
        }
        catch (HttpRequestException ex)
        {
            AppLog.Warn($"server: match search failed for {guess.Title}: {ex.Message}");
            candidates = [];
        }
        e = e with { Candidates = candidates.Take(8).ToList() };
        var pick = Confident(guess, candidates);
        if (pick == null)
        {
            // No online match at all (no internet, or an obscure title): a clean "Title (Year)" can still be filed by name.
            if (candidates.Count == 0 && (guess.Kind == "movie" && guess.Year != null || guess.Kind == "episode"))
            {
                pick = new MatchCandidate(guess.Title, guess.Year, null, null, null, null, null);
            }
            else
            {
                return e with { Status = InboxStatus.Review, Message = candidates.Count == 0 ? "No match found. Check the title and year." : "More than one possible match." };
            }
        }
        if (!Settings.AutoFile)
        {
            return e with { Status = InboxStatus.Review, Message = "Ready to file." };
        }
        return await FileAsync(e, guess, pick, replace: false, keepBoth: false, ct);
    }

    /// <summary>A file the uploader called an episode that has no S01E02 in its name: "Season 1/03.mkv" still works.</summary>
    public static NameGuess AsEpisode(NameGuess g, string path, string? parent)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        int? season = null, episode = null;
        if (parent != null && Regex.Match(Path.GetFileName(parent), @"^(?:Season|Series|Staffel|Saison|S)\s*(\d{1,2})$", RegexOptions.IgnoreCase) is { Success: true } sm)
        {
            season = int.Parse(sm.Groups[1].Value, CultureInfo.InvariantCulture);
            parent = Path.GetDirectoryName(parent);
        }
        if (Regex.Match(stem, @"^(?:E|Ep|Episode)?\s*(\d{1,3})\b", RegexOptions.IgnoreCase) is { Success: true } em)
        {
            episode = int.Parse(em.Groups[1].Value, CultureInfo.InvariantCulture);
        }
        var title = g.Title;
        if ((episode != null || title.Length == 0) && parent is { Length: > 0 })
        {
            var p = NameParser.Parse(Path.GetFileName(parent) + ".mkv");
            title = p.Title.Length > 0 ? p.Title : title;
        }
        return g with { Kind = "episode", Title = title, Season = episode != null ? season ?? 1 : null, Episode = episode, EpisodeEnd = null };
    }

    private static MatchCandidate? Confident(NameGuess g, List<MatchCandidate> c)
    {
        if (c.Count == 0)
        {
            return null;
        }
        var want = NameParser.Normalize(g.Title);
        var exact = c.Where(x => NameParser.Normalize(x.Name) == want).ToList();
        if (g.Kind == "movie")
        {
            if (g.Year != null)
            {
                exact = exact.Where(x => x.Year == null || Math.Abs(x.Year.Value - g.Year.Value) <= 1).ToList();
            }
            return exact.Count == 1 || exact.Count > 1 && g.Year != null && exact.Count(x => x.Year == g.Year) == 1
                ? exact.FirstOrDefault(x => x.Year == g.Year) ?? exact[0]
                : null;
        }
        if (g.Year != null)
        {
            exact = exact.Where(x => x.Year == g.Year).ToList();
        }
        return exact.Count >= 1 ? exact.OrderBy(x => x.Year ?? 9999).First() : null;
    }

    public async Task<List<MatchCandidate>> SearchAsync(string kind, string name, int? year, CancellationToken ct)
    {
        var res = await _jellyfin.RemoteSearchAsync(kind, name, year, null, ct);
        var list = new List<MatchCandidate>();
        foreach (var r in res.EnumerateArray())
        {
            string? Pid(string k) => r.TryGetProperty("ProviderIds", out var p) && p.TryGetProperty(k, out var v) ? v.GetString() : null;
            list.Add(new MatchCandidate(
                r.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "",
                r.TryGetProperty("ProductionYear", out var y) && y.ValueKind == JsonValueKind.Number ? y.GetInt32() : null,
                r.TryGetProperty("Overview", out var o) ? o.GetString() : null,
                r.TryGetProperty("ImageUrl", out var i) ? i.GetString() : null,
                Pid("Tmdb"), Pid("Tvdb"), Pid("Imdb")));
        }
        return list;
    }

    /// <summary>Moves a file (and its subtitles) into the right library folder under a clean name, then has Jellyfin scan just that.</summary>
    public async Task<InboxEntry> FileAsync(InboxEntry e, NameGuess g, MatchCandidate pick, bool replace, bool keepBoth, CancellationToken ct)
    {
        var type = g.Kind == "episode" ? "tvshows" : "movies";
        var dests = await DestinationsAsync(ct);
        var (dest, why) = Place(dests, type, e.WantLibrary, g.Kind == "episode" ? pick.Name.Length > 0 ? pick.Name : g.Title : null);
        var library = dest?.Path;
        if (why != null)
        {
            return e with { Status = InboxStatus.Review, Message = why };
        }
        if (library == null)
        {
            return e with { Status = InboxStatus.Review, Message = NoLibrary(type) };
        }
        var ext = Path.GetExtension(e.Path).ToLowerInvariant();
        var title = NameParser.Safe(pick.Name.Length > 0 ? pick.Name : g.Title);
        var year = pick.Year ?? g.Year;
        string dir, baseName;
        if (g.Kind == "episode")
        {
            var showFolder = year != null ? $"{title} ({year})" : title;
            if (pick.TvdbId is { Length: > 0 } tv)
            {
                showFolder += $" [tvdbid-{tv}]";
            }
            else if (pick.TmdbId is { Length: > 0 } tm)
            {
                showFolder += $" [tmdbid-{tm}]";
            }
            var season = g.Season ?? 1;
            dir = SeasonFolder(library, showFolder, title, year, season);
            baseName = $"{title} - S{season:00}E{g.Episode ?? 1:00}" + (g.EpisodeEnd is { } end && end != g.Episode ? $"-E{end:00}" : "");
        }
        else
        {
            var folder = year != null ? $"{title} ({year})" : title;
            var tag = pick.TmdbId is { Length: > 0 } t ? $" [tmdbid-{t}]" : pick.ImdbId is { Length: > 0 } im ? $" [imdbid-{im}]" : "";
            dir = Path.Combine(library, folder + tag);
            baseName = folder;
        }
        var target = Path.Combine(dir, baseName + ext);
        var existing = Directory.Exists(dir) ? Directory.EnumerateFiles(dir).Where(f => VideoExt.Contains(Path.GetExtension(f)) && Path.GetFileNameWithoutExtension(f).StartsWith(baseName, StringComparison.Ordinal)).ToList() : [];
        // With one place for uploads, what's already there is often in another folder.
        var elsewhere = Settings.Home != null ? Elsewhere(dests, dir, g, title, year) : [];
        if (existing.Count + elsewhere.Count > 0 && !replace && !keepBoth)
        {
            return e with { Status = InboxStatus.Review, Duplicate = true, Target = target, Message = existing.Count > 0 ? $"Already in your library: {Path.GetFileName(existing[0])}." : $"Already in your library: {elsewhere[0]}." };
        }
        if (Settings.Home != null && ClipsApi.Device(library) != ClipsApi.Device(e.Path) && NoRoom(library, e.Size) is { } full)
        {
            return e with { Status = InboxStatus.Review, Message = full };
        }
        if (keepBoth && existing.Count > 0)
        {
            // Jellyfin groups "Title (Year) - 2160p.mkv" next to "Title (Year).mkv" as versions of one film.
            var label = g.Quality ?? "copy";
            target = Unique(Path.Combine(dir, $"{baseName} - {label}{ext}"));
        }
        // Jellyfin skips (and doesn't watch) a library folder that was empty when it last scanned, so the
        // first file in a library needs a full scan; after that a targeted "this folder changed" is enough.
        // (Our hidden upload staging folder doesn't count: Jellyfin ignores it, so the library still looks empty to it.)
        var firstInLibrary = !Directory.Exists(library) || !Directory.EnumerateFileSystemEntries(library).Any(x => !Path.GetFileName(x).StartsWith('.'));
        try
        {
            Directory.CreateDirectory(dir);
            OwnDir(dir);
            if (replace)
            {
                foreach (var old in existing)
                {
                    TryDelete(old);
                }
            }
            MoveFile(e.Path, target);
            Own(target);
            // Subtitles that belong to the file: "Movie.2019.en.srt" → "Movie (2019).en.srt".
            var srcDir = Path.GetDirectoryName(e.Path)!;
            var stem = Path.GetFileNameWithoutExtension(e.Path);
            foreach (var sub in Directory.EnumerateFiles(srcDir).Where(f => SubExt.Contains(Path.GetExtension(f)) && Path.GetFileName(f).StartsWith(stem, StringComparison.Ordinal)))
            {
                var rest = Path.GetFileName(sub)[stem.Length..];
                var subTarget = Path.Combine(dir, Path.GetFileNameWithoutExtension(target) + rest);
                MoveFile(sub, subTarget);
                Own(subTarget);
            }
            CleanEmpty(srcDir);
            if (replace)
            {
                foreach (var old in elsewhere)
                {
                    TryDelete(old);
                    AppLog.Info($"server: {(File.Exists(old) ? "couldn't delete" : "deleted")} {old}, replaced by {target}");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return e with { Status = InboxStatus.Failed, Message = $"Couldn't move the file: {ex.Message}" };
        }
        AppLog.Info($"server: filed {Path.GetFileName(e.Path)} as {target}");
        try
        {
            if (firstInLibrary)
            {
                await _jellyfin.ScanAllAsync(ct);
            }
            else
            {
                await _jellyfin.MediaUpdatedAsync([dir], ct);
            }
            if (replace && elsewhere.Count > 0)
            {
                await _jellyfin.MediaUpdatedAsync(elsewhere, ct, "Deleted");
            }
        }
        catch (HttpRequestException ex)
        {
            AppLog.Warn($"server: couldn't tell Jellyfin about {dir}: {ex.Message}");
        }
        _ = Task.Run(async () =>
        {
            // Jellyfin batches folder changes for about a minute before it scans them.
            await Task.Delay(TimeSpan.FromSeconds(firstInLibrary ? 20 : 75));
            _households.RefreshAll();
        });
        return e with { Status = InboxStatus.Filed, Path = target, Target = target, Duplicate = false, Message = null };
    }

    // ------------------------------------------------------------------ actions from the web UI

    public InboxEntry? Entry(string id) => Settings.Entries.FirstOrDefault(e => e.Id == id);

    /// <summary>A person chose what a file is (or confirmed a duplicate): file it.</summary>
    public async Task<InboxEntry?> ResolveAsync(string id, string kind, string title, int? year, int? season, int? episode, MatchCandidate? pick, string mode, string? library, CancellationToken ct)
    {
        if (Entry(id) is not { } e || !File.Exists(e.Path))
        {
            return null;
        }
        // A folder of the other type (the kind changed here) is ignored by Choose, which then picks the best one.
        if (library is { Length: > 0 })
        {
            e = e with { WantLibrary = library };
        }

        var g = (e.Guess ?? NameParser.Parse(e.Path)) with
        {
            Kind = kind == "episode" ? "episode" : "movie",
            Title = title.Trim(),
            Year = year,
            Season = kind == "episode" ? season ?? e.Guess?.Season ?? 1 : null,
            Episode = kind == "episode" ? episode ?? e.Guess?.Episode ?? 1 : null,
        };
        pick ??= new MatchCandidate(g.Title, year, null, null, null, null, null);
        var done = await FileAsync(e, g, pick, replace: mode == "replace", keepBoth: mode == "keep", ct);
        Put(done, e.Id);
        return done;
    }

    public bool Discard(string id)
    {
        if (Entry(id) is not { } e)
        {
            return false;
        }
        if (Settings.Watched.Any(w => e.Path.StartsWith(w.TrimEnd('/') + "/", StringComparison.Ordinal)))
        {
            // Never delete from someone's watched folder; just stop asking about it.
            Put(e with { Status = InboxStatus.Filed, Message = "Ignored" });
            return true;
        }
        TryDelete(e.Path);
        CleanEmpty(Path.GetDirectoryName(e.Path)!);
        Mutate(s => s with { Entries = s.Entries.Where(x => x.Id != id).ToList() });
        return true;
    }

    public void SetWatched(IEnumerable<string> folders, bool autoFile)
    {
        var list = folders.Select(f => Path.GetFullPath(f.Trim()).TrimEnd('/')).Where(f => f.Length > 1 && _opts.MayBrowse(f)).Distinct().ToList();
        Mutate(s => s with { Watched = list, AutoFile = autoFile });
        Rewatch();
        Kick();
    }

    // ------------------------------------------------------------------ helpers

    private void Put(InboxEntry e, string? id = null) => Mutate(s =>
    {
        var list = s.Entries.Where(x => x.Id != (id ?? e.Id) && x.Path != e.Path).ToList();
        list.Add(e);
        return s with { Entries = list };
    });

    private void Mutate(Func<IngestSettings, IngestSettings> f)
    {
        lock (_gate)
        {
            _settings = f(_settings);
            Json.Save(_file, _settings);
        }
    }

    private static IngestSettings Load(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<IngestSettings>(File.ReadAllText(file), Json.Options) ?? new() : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    private static IEnumerable<string> SafeEnumerate(string root)
    {
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4, AttributesToSkip = FileAttributes.Hidden };
        try
        {
            // Hidden files and folders are skipped below the root (a staging root is itself a dot-folder).
            return Directory.EnumerateFiles(root, "*", opts).Where(f => !f[root.Length..].Contains("/.", StringComparison.Ordinal)).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static void MoveFile(string from, string to)
    {
        try
        {
            File.Move(from, to, overwrite: false);
        }
        catch (IOException) when (File.Exists(from) && !File.Exists(to))
        {
            // Across file systems (Inbox on one disk, library on the NAS): copy, then remove.
            File.Copy(from, to);
            File.Delete(from);
        }
    }

    private void CleanEmpty(string dir)
    {
        var roots = Roots().Select(r => Path.GetFullPath(r).TrimEnd('/')).ToHashSet();
        var d = Path.GetFullPath(dir).TrimEnd('/');
        while (!roots.Contains(d) && roots.Any(r => d.StartsWith(r + "/", StringComparison.Ordinal)))
        {
            try
            {
                // Leftovers from a release folder (nfo, sample, txt) don't keep it alive.
                var left = Directory.EnumerateFileSystemEntries(d).ToList();
                if (left.Any(f => Directory.Exists(f) || VideoExt.Contains(Path.GetExtension(f)) || SubExt.Contains(Path.GetExtension(f))))
                {
                    return;
                }
                if (Settings.Watched.Any(w => d.StartsWith(w.TrimEnd('/') + "/", StringComparison.Ordinal)) && left.Count > 0)
                {
                    return;
                }
                foreach (var f in left)
                {
                    File.Delete(f);
                }
                Directory.Delete(d);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return;
            }
            d = Path.GetDirectoryName(d)!;
        }
    }

    internal void Own(string file)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        try
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead);
            if (_opts.MediaGid is { } gid)
            {
                Chown(file, gid);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    internal void OwnDir(string dir)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        try
        {
            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupWrite |
                UnixFileMode.GroupExecute | UnixFileMode.SetGroup | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            if (_opts.MediaGid is { } gid)
            {
                Chown(dir, gid);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    [System.Runtime.InteropServices.DllImport("libc", SetLastError = true, EntryPoint = "chown")]
    private static extern int ChownNative(string path, int owner, int group);

    private static void Chown(string path, int gid)
    {
        try
        {
            _ = ChownNative(path, -1, gid);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    public static long? FreeBytes(string path)
    {
        try
        {
            return new DriveInfo(Path.GetFullPath(path)).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string Gb(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.#} GB" : $"{bytes / (double)(1 << 20):0} MB";

    private static string Unique(string path)
    {
        if (!File.Exists(path))
        {
            return path;
        }
        var dir = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 2; ; i++)
        {
            var p = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(p))
            {
                return p;
            }
        }
    }

    private static string NewId() => Guid.NewGuid().ToString("N")[..12];

    private static void TryCreate(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"server: can't create {dir}: {e.Message}");
        }
    }

    private static void TryDelete(string f)
    {
        try
        {
            File.Delete(f);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
