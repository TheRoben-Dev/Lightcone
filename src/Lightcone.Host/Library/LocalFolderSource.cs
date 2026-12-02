using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lightcone.Core;

namespace Lightcone.Host.Library;

/// <summary>A folder on this device the library lists (added on the Sources page, settings.json "LocalFolders", or the system's defaults.json).</summary>
/// <param name="Path">Absolute path ("~" is expanded when read from defaults.json).</param>
/// <param name="Name">What Home and search call it ("Clips").</param>
/// <param name="Kind">"movies" (one movie per file), "shows" (episodes grouped into shows and seasons) or "videos" (clips: their own Home row).</param>
public sealed record LocalFolder(string Path, string Name, string Kind = LocalFolder.Videos)
{
    public const string Videos = "videos";
    public const string Movies = "movies";
    public const string Shows = "shows";

    /// <summary>Every kind, in the order the folder page offers them.</summary>
    public static readonly IReadOnlyList<string> Kinds = [Movies, Shows, Videos];

    /// <summary>A kind from settings or defaults.json ("TV", "Films"...); anything unknown lists as videos.</summary>
    public static string NormalizeKind(string? kind) => kind?.Trim().ToLowerInvariant().Replace(" ", "") switch
    {
        Movies or "movie" or "films" or "film" => Movies,
        Shows or "show" or "tv" or "tvshows" or "series" or "episodes" => Shows,
        _ => Videos,
    };

    /// <summary>"Movies", "TV shows", "Videos".</summary>
    public static string KindLabel(string kind) => kind switch { Movies => "Movies", Shows => "TV shows", _ => "Videos" };

    /// <summary>What a kind does with the files, for the folder page.</summary>
    public static string KindHelp(string kind) => kind switch
    {
        Movies => "One movie per file, listed under Movies. “Heat (1995).mkv” or a folder “Heat (1995)” gives the title and year; poster.jpg or folder.jpg next to it is its poster.",
        Shows => "Episodes grouped into shows and seasons, listed under Shows. Works with “Show/Season 1/Show S01E02.mkv”, “Show - 1x02.mkv” and similar names.",
        _ => "Clips and recordings in their own row on Home, newest first. Subfolders (one per game) are kept as groups.",
    };
}

/// <summary>
/// A local folder as a library source: every video file in it (and its subfolders) is an item, named
/// after the file. Scan only, no online lookups: a "videos" folder lists clips, a "movies" folder
/// lists movies with the year taken from the file name when it has one. What was found is saved to
/// an index file, so the library (and `lightcone search`) shows it at once without walking the disk.
/// A folder that doesn't exist (yet) is kept and lists nothing until it appears.
/// </summary>
public sealed partial class LocalFolderSource : IMediaSource, IDisposable
{
    public const string TypeName = "Folder";
    public const string IdPrefix = "local-";

    /// <summary>How deep subfolders are scanned.</summary>
    private const int MaxDepth = 6;

    private readonly string _indexFile;
    private volatile IReadOnlyList<MediaItem> _items = [];
    private FileSystemWatcher? _watcher;
    private Timer? _poll;
    private Timer? _debounce;
    private int _scanning;
    private bool _disposed;

    public LocalFolderSource(LocalFolder folder, string indexDir)
    {
        Folder = folder;
        Id = IdFor(folder.Path);
        _indexFile = System.IO.Path.Combine(indexDir, Id + ".json");
        LoadIndex();
    }

    public LocalFolder Folder { get; }

    public string Id { get; }

    public string Name => Folder.Name;

    public string Type => TypeName;

    public bool Exists => Directory.Exists(Folder.Path);

    public string Status
    {
        get
        {
            if (!Exists)
            {
                return "Folder not found yet";
            }
            var items = _items;
            if (items.Count == 0 && Volatile.Read(ref _scanning) == 1)
            {
                return "Looking…";
            }
            static string N(int n, string one) => $"{n} {one}{(n == 1 ? "" : "s")}";
            return Folder.Kind switch
            {
                LocalFolder.Movies => N(items.Count, "movie"),
                LocalFolder.Shows => $"{N(items.Count(i => i.Kind == MediaKind.Show), "show")}, {N(items.Count(i => i.Kind == MediaKind.Episode), "episode")}",
                _ => N(items.Count, "video"),
            };
        }
    }

    public bool Online => Exists;

    public IReadOnlyList<MediaItem> Items => Exists ? _items : [];

    public event Action? Changed;

    /// <summary>A stable source id for a folder path ("local-" and a short hash).</summary>
    public static string IdFor(string path) =>
        IdPrefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.TrimEnd('/', '\\')))).ToLowerInvariant()[..12];

    public Task RefreshAsync(CancellationToken ct = default) => Task.Run(() => Scan(ct), ct);

    /// <summary>Whether the folder has been scanned before (its index file is there).</summary>
    public bool Indexed => File.Exists(_indexFile);

    /// <summary>Scans on this thread, giving up when <paramref name="ct"/> fires (the CLI, for a folder never scanned).</summary>
    public void ScanNow(CancellationToken ct = default)
    {
        try
        {
            Scan(ct);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// Keeps the list up to date while the app runs: inotify (FileSystemWatcher) on the folder, and
    /// while it doesn't exist, a look every 30 seconds for it to appear. Not used by the CLI.
    /// </summary>
    public void Watch()
    {
        if (_disposed)
        {
            return;
        }
        _poll ??= new Timer(_ => OnPoll(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
        StartWatcher();
    }

    private void OnPoll()
    {
        if (_watcher == null && Exists)
        {
            StartWatcher();
            _ = RefreshAsync();
        }
        else if (_watcher != null && !Exists)
        {
            StopWatcher();
            Changed?.Invoke();
        }
    }

    private void StartWatcher()
    {
        if (_watcher != null || !Exists)
        {
            return;
        }
        try
        {
            var w = new FileSystemWatcher(Folder.Path) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
            w.Created += (_, _) => Soon();
            w.Deleted += (_, _) => Soon();
            w.Renamed += (_, _) => Soon();
            w.Error += (_, _) => Soon();
            w.EnableRaisingEvents = true;
            _watcher = w;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            AppLog.Warn($"folder {Folder.Path}: can't watch for changes ({e.Message}); rescans every 30 s instead");
        }
    }

    private void StopWatcher()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    /// <summary>A burst of changes (a clip being written) is scanned once, two seconds after it settles.</summary>
    private void Soon()
    {
        if (_disposed)
        {
            return;
        }
        _debounce ??= new Timer(_ => _ = RefreshAsync());
        _debounce.Change(TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
    }

    private void Scan(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _scanning, 1) == 1)
        {
            Soon();  // one scan at a time; look again once this one is done
            return;
        }
        try
        {
            if (!Exists)
            {
                return;
            }
            var before = _items.ToDictionary(i => i.Id);
            var images = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var files = new List<(string File, DateTime Added)>();
            foreach (var file in Walk(Folder.Path, 0, Folder.Kind != LocalFolder.Videos, images, ct))
            {
                try
                {
                    files.Add((file, File.GetLastWriteTimeUtc(file)));
                }
                catch (IOException)
                {
                }
            }
            var found = BuildItems(Folder, Id, files, images, before);
            var changed = found.Count != before.Count || found.Any(f => !before.TryGetValue(f.Id, out var b) || !Same(b, f));
            _items = found;
            if (changed || !File.Exists(_indexFile))
            {
                SaveIndex();
            }
            if (changed)
            {
                AppLog.Info($"folder {Folder.Name} ({Folder.Path}): {found.Count} item(s)");
                Changed?.Invoke();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"folder {Folder.Path}: scan failed ({e.Message})");
        }
        finally
        {
            Volatile.Write(ref _scanning, 0);
        }
    }

    /// <summary>Folders inside a movies or shows folder that hold extras and samples, not the films themselves.</summary>
    private static readonly HashSet<string> ExtraFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "extras", "extra", "featurettes", "behind the scenes", "deleted scenes", "interviews", "scenes", "shorts", "trailers",
        "sample", "samples", "other", "@eadir", "#recycle", "$recycle.bin", "lost+found",
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

    /// <summary>The video files under <paramref name="dir"/> (hidden ones skipped); poster-like images go into <paramref name="images"/>.</summary>
    private static IEnumerable<string> Walk(string dir, int depth, bool skipExtras, HashSet<string> images, CancellationToken ct)
    {
        IEnumerable<string> entries;
        try
        {
            entries = Directory.EnumerateFileSystemEntries(dir).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            yield break;
        }
        foreach (var e in entries)
        {
            ct.ThrowIfCancellationRequested();
            var name = System.IO.Path.GetFileName(e);
            if (name.StartsWith('.'))
            {
                continue;
            }
            var ext = System.IO.Path.GetExtension(name);
            if (OpenArgs.VideoExtensions.Contains(ext))
            {
                // "-sample.mkv" files that come with releases aren't films.
                if (!(skipExtras && System.IO.Path.GetFileNameWithoutExtension(name).EndsWith("sample", StringComparison.OrdinalIgnoreCase)))
                {
                    yield return e;
                }
            }
            else if (ImageExtensions.Contains(ext))
            {
                images.Add(e);
            }
            else if (Directory.Exists(e) && depth < MaxDepth && !(skipExtras && ExtraFolders.Contains(name)))
            {
                foreach (var f in Walk(e, depth + 1, skipExtras, images, ct))
                {
                    yield return f;
                }
            }
        }
    }

    /// <summary>Whether a rescan changed anything shown about an item.</summary>
    private static bool Same(MediaItem a, MediaItem b) =>
        a.Title == b.Title && a.Kind == b.Kind && a.Added == b.Added && a.Poster == b.Poster && a.Season == b.Season && a.Index == b.Index
        && a.ParentId == b.ParentId && a.Subtitle == b.Subtitle && a.Year == b.Year && a.PlayUrl == b.PlayUrl;

    /// <summary>
    /// The library items for the files found in a folder: clips, movies, or shows with their episodes.
    /// <paramref name="known"/> (the last scan) keeps clips that didn't change as they were.
    /// </summary>
    public static List<MediaItem> BuildItems(LocalFolder folder, string sourceId, IReadOnlyList<(string File, DateTime Added)> files,
        IReadOnlySet<string>? images = null, IReadOnlyDictionary<string, MediaItem>? known = null)
    {
        images ??= new HashSet<string>();
        var found = new List<MediaItem>();
        if (folder.Kind == LocalFolder.Shows)
        {
            found.AddRange(ShowItems(folder, sourceId, files, images));
        }
        else
        {
            var perDir = files.GroupBy(f => Norm(System.IO.Path.GetDirectoryName(f.File))).ToDictionary(g => g.Key ?? "", g => g.Count());
            foreach (var (file, added) in files)
            {
                var id = $"{sourceId}:{Relative(folder.Path, file)}";
                if (folder.Kind == LocalFolder.Videos && known != null && known.TryGetValue(id, out var k) && k != null && k.Added == added)
                {
                    found.Add(k);
                    continue;
                }
                var alone = perDir.GetValueOrDefault(Norm(System.IO.Path.GetDirectoryName(file)) ?? "") == 1;
                found.Add(ItemFor(folder, sourceId, id, file, added, alone, images));
            }
        }
        found.Sort((a, b) => b.Added.CompareTo(a.Added));
        return found;
    }

    /// <summary>A path inside the folder with '/' between its parts (ids are the same on every OS).</summary>
    private static string Relative(string root, string file) => System.IO.Path.GetRelativePath(root, file).Replace('\\', '/');

    // Windows' GetDirectoryName turns '/' into '\', so compare with one kind of separator.
    private static string? Norm(string? p) => (System.IO.Path.DirectorySeparatorChar == '\\' ? p?.Replace('\\', '/') : p)?.TrimEnd('/');

    [GeneratedRegex(@"^(?<title>.+?)[\s._\-]*[\(\[]?(?<year>(19|20)\d{2})[\)\]]?([\s._\-].*)?$")]
    private static partial Regex TitleYear();

    /// <summary>"Blade.Runner.1982.1080p" → ("Blade Runner", 1982); a name without a year comes back tidied.</summary>
    public static (string Title, int? Year) SplitTitleYear(string name)
    {
        if (TitleYear().Match(name) is { Success: true } m && m.Groups["title"].Value.Trim() is { Length: > 0 } t)
        {
            return (Tidy(t), int.Parse(m.Groups["year"].Value, System.Globalization.CultureInfo.InvariantCulture));
        }
        return (Tidy(name), null);
    }

    /// <summary>Dots and underscores used as spaces ("Blade.Runner") become spaces; names with spaces are left alone.</summary>
    private static string Tidy(string s)
    {
        s = s.Trim().TrimEnd('-', '.', '_', ' ', '(', '[').Trim();
        return s.Contains(' ') ? s : s.Replace('.', ' ').Replace('_', ' ').Trim();
    }

    /// <summary>The first of poster.jpg / folder.jpg / cover.jpg (any image type) in <paramref name="dir"/>, or <paramref name="own"/>'s "name-poster.jpg" / "name.jpg".</summary>
    private static string? PosterIn(string dir, IReadOnlySet<string> images, string? own = null)
    {
        if (images.Count == 0)
        {
            return null;
        }
        var names = own == null ? ["poster", "folder", "cover"] : new[] { own + "-poster", own, "poster", "folder", "cover" };
        foreach (var n in names)
        {
            foreach (var ext in ImageExtensions)
            {
                if (Image(images, System.IO.Path.Combine(dir, n + ext)) is { } path)
                {
                    return path;
                }
            }
        }
        return null;
    }

    /// <summary>
    /// <paramref name="path"/> as the walk saw it, or null. Windows mixes separators ("C:/x\\y" from
    /// Path.Combine on a path typed with '/'), so both spellings are tried.
    /// </summary>
    private static string? Image(IReadOnlySet<string> images, string path)
    {
        if (images.Contains(path))
        {
            return path;
        }
        foreach (var alt in new[] { path.Replace('\\', '/'), path.Replace('/', '\\') })
        {
            if (images.Contains(alt))
            {
                return alt;
            }
        }
        return null;
    }

    /// <summary>The library item for one file: a clip, or (in a movies folder) a movie with the year from its name.</summary>
    /// <param name="alone">The only video in its own subfolder ("Heat (1995)/heat.mkv"): the folder names the movie.</param>
    public static MediaItem ItemFor(LocalFolder folder, string sourceId, string id, string file, DateTime added, bool alone = false, IReadOnlySet<string>? images = null)
    {
        var title = OpenArgs.TitleOf(file);
        int? year = null;
        var movie = folder.Kind == LocalFolder.Movies;
        var dir = System.IO.Path.GetDirectoryName(file) ?? "";
        var parent = System.IO.Path.GetFileName(dir);
        var inSub = !string.Equals(Norm(dir), Norm(folder.Path), StringComparison.Ordinal);
        string? poster = null;
        if (movie)
        {
            var (t, y) = SplitTitleYear(title);
            // A movie in a folder of its own is named by the folder ("Heat (1995)/HEAT_disc1.mkv"), as Plex and Jellyfin do.
            if (inSub && parent is { Length: > 0 } && (alone || (y == null && SplitTitleYear(parent).Year != null)))
            {
                (t, y) = SplitTitleYear(parent);
            }
            (title, year) = (t, y);
            poster = images == null ? null : PosterIn(dir, images, OpenArgs.TitleOf(file)) is { } p && (inSub || p.Contains(OpenArgs.TitleOf(file), StringComparison.Ordinal)) ? p : null;
        }
        return new MediaItem
        {
            Id = id,
            Title = title,
            Kind = movie ? MediaKind.Movie : MediaKind.Clip,
            // A clip says where it is: the game's folder inside Clips, else the date it was made.
            Subtitle = movie ? year?.ToString(System.Globalization.CultureInfo.InvariantCulture) : inSub ? parent : added.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture),
            Year = year,
            // A clip in a subfolder (Clips/Hollow Knight/...) belongs to it, like an episode to its show: search finds it by that name too.
            ParentTitle = !movie && inSub ? parent : null,
            Added = added,
            SourceId = sourceId,
            SourceName = folder.Name,
            PlayUrl = file,
            Poster = poster,
        };
    }

    // ---- TV shows ----

    // "S01E02", "s1e2", "S01.E02", "S01 E02"
    [GeneratedRegex(@"(?<![a-z0-9])s(?<s>\d{1,2})[\s._\-]*e(?<e>\d{1,3})(?:[\s._\-]*e\d{1,3})*(?![0-9])", RegexOptions.IgnoreCase)]
    private static partial Regex SxE();

    // "1x02"
    [GeneratedRegex(@"(?<![a-z0-9])(?<s>\d{1,2})x(?<e>\d{2,3})(?![0-9])", RegexOptions.IgnoreCase)]
    private static partial Regex NxN();

    // "Episode 3", "Ep. 3", "E03", "Part 2"
    [GeneratedRegex(@"(?<![a-z0-9])(?:episode|ep\.?|e|part)[\s._\-]*(?<e>\d{1,3})(?![0-9])", RegexOptions.IgnoreCase)]
    private static partial Regex EpOnly();

    // "03 - Title", "03. Title" (only inside a season folder)
    [GeneratedRegex(@"^(?<e>\d{1,3})(?:[\s._\-]+|$)")]
    private static partial Regex Leading();

    // "Season 1", "Series 2", "S01", "Staffel 3", "Säsong 4"
    [GeneratedRegex(@"^(?:season|series|staffel|saison|temporada|s[aä]song|s)[\s._\-]*(?<s>\d{1,3})$", RegexOptions.IgnoreCase)]
    private static partial Regex SeasonFolder();

    // Where release tags start in a file name: "1080p", "WEB-DL", "x264", "[group]"...
    [GeneratedRegex(@"(?:^|[\s._\-\[(])(?:\d{3,4}p|4k|uhd|hdr|web[\s._\-]?dl|webrip|web|bluray|blu[\s._\-]ray|bdrip|brrip|dvdrip|hdtv|x26[45]|h\.?26[45]|hevc|avc|aac|ac3|dts|10bit|remux|proper|repack|amzn|nf|dsnp|hmax|atvp)(?![a-z0-9])", RegexOptions.IgnoreCase)]
    private static partial Regex ReleaseTags();

    /// <summary>What an episode's file name and folders say about it.</summary>
    public sealed record EpisodeName(string Show, int? Season, int? Episode, string? Title);

    /// <summary>
    /// Reads an episode from its path inside a shows folder: the show is the first subfolder (or,
    /// for files straight in the folder, the name before "S01E02"), the season comes from the
    /// name or a "Season 2"/"Specials" folder, the title is what follows the episode number.
    /// </summary>
    public static EpisodeName ParseEpisode(string relative, string fallbackShow)
    {
        var parts = relative.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var name = System.IO.Path.GetFileNameWithoutExtension(parts[^1]);
        int? folderSeason = null;
        foreach (var dir in parts[..^1].Skip(1))
        {
            if (SeasonFolder().Match(dir.Trim()) is { Success: true } sf)
            {
                folderSeason = int.Parse(sf.Groups["s"].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
            else if (dir.Trim().Equals("specials", StringComparison.OrdinalIgnoreCase) || dir.Trim().Equals("season 0", StringComparison.OrdinalIgnoreCase))
            {
                folderSeason = 0;
            }
        }
        int? season = null, episode = null;
        string before = name, after = "";
        var m = SxE().Match(name) is { Success: true } sxe ? sxe : NxN().Match(name);
        if (m.Success)
        {
            season = int.Parse(m.Groups["s"].Value, System.Globalization.CultureInfo.InvariantCulture);
            episode = int.Parse(m.Groups["e"].Value, System.Globalization.CultureInfo.InvariantCulture);
            before = name[..m.Index];
            after = name[(m.Index + m.Length)..];
        }
        else if (EpOnly().Match(name) is { Success: true } e)
        {
            episode = int.Parse(e.Groups["e"].Value, System.Globalization.CultureInfo.InvariantCulture);
            before = name[..e.Index];
            after = name[(e.Index + e.Length)..];
        }
        else if ((folderSeason != null || parts.Length > 1) && Leading().Match(name) is { Success: true } l)
        {
            episode = int.Parse(l.Groups["e"].Value, System.Globalization.CultureInfo.InvariantCulture);
            before = "";
            after = name[l.Length..];
        }
        season ??= folderSeason ?? (episode != null ? 1 : null);
        string show;
        if (parts.Length > 1)
        {
            show = parts[0];
        }
        else
        {
            show = Tidy(before) is { Length: > 0 } b && episode != null ? b : fallbackShow;
        }
        var title = after.TrimStart(' ', '.', '_', '-', '–', '—');
        if (ReleaseTags().Match(title) is { Success: true } junk)
        {
            title = title[..junk.Index];  // "Title.1080p.WEB-DL.x264" → "Title"
        }
        title = Tidy(title);
        // A bare repeat of the show's name, or release tags, isn't a title.
        if (title.Length == 0 || episode == null && title == Tidy(name))
        {
            title = episode == null ? Tidy(name) : "";
        }
        return new EpisodeName(show.Trim(), season, episode, title.Length > 0 ? title : null);
    }

    private static IEnumerable<MediaItem> ShowItems(LocalFolder folder, string sourceId, IReadOnlyList<(string File, DateTime Added)> files, IReadOnlySet<string> images)
    {
        var shows = new Dictionary<string, (string Title, int? Year, string? Dir, List<MediaItem> Episodes)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (file, added) in files)
        {
            var rel = Relative(folder.Path, file);
            var ep = ParseEpisode(rel, folder.Name);
            var (showTitle, showYear) = SplitTitleYear(ep.Show);
            var key = showTitle.ToLowerInvariant();
            var showDir = rel.Contains('/') ? System.IO.Path.Combine(folder.Path, rel[..rel.IndexOf('/')]) : null;
            if (!shows.TryGetValue(key, out var show))
            {
                show = (showTitle, showYear, showDir, []);
                shows[key] = show;
            }
            var showId = $"{sourceId}:show:{key}";
            var label = ep.Season is { } s && ep.Episode is { } e ? $"S{s} · E{e}" : ep.Episode is { } e2 ? $"E{e2}" : null;
            var dir = System.IO.Path.GetDirectoryName(file) ?? "";
            show.Episodes.Add(new MediaItem
            {
                Id = $"{sourceId}:{rel}",
                Title = ep.Title ?? (ep.Season == 0 ? $"Special {ep.Episode}" : $"Episode {ep.Episode}"),
                Kind = MediaKind.Episode,
                Subtitle = label == null ? showTitle : $"{showTitle} · {label}",
                ParentId = showId,
                ParentTitle = showTitle,
                Index = ep.Episode,
                Season = ep.Season,
                Added = added,
                SourceId = sourceId,
                SourceName = folder.Name,
                PlayUrl = file,
                // A thumbnail saved next to the episode ("Show S01E02.jpg", "-thumb.jpg").
                Poster = images.Count == 0 ? null : new[] { "-thumb", "" }
                    .SelectMany(suffix => ImageExtensions.Select(x => System.IO.Path.Combine(dir, OpenArgs.TitleOf(file) + suffix + x)))
                    .Select(p => Image(images, p)).FirstOrDefault(p => p != null),
            });
        }
        foreach (var (key, show) in shows)
        {
            var count = show.Episodes.Count;
            var seasons = show.Episodes.Select(e => e.Season).Where(s => s is > 0).Distinct().Count();
            yield return new MediaItem
            {
                Id = $"{sourceId}:show:{key}",
                Title = show.Title,
                Kind = MediaKind.Show,
                Year = show.Year,
                Subtitle = seasons > 1 ? $"{seasons} seasons" : $"{count} episode{(count == 1 ? "" : "s")}",
                Added = show.Episodes.Max(e => e.Added),
                SourceId = sourceId,
                SourceName = folder.Name,
                Poster = show.Dir == null ? null : PosterIn(show.Dir, images),
            };
            foreach (var e in show.Episodes)
            {
                yield return e;
            }
        }
    }

    private sealed record IndexModel(string Path, string Kind, List<MediaItem> Items);

    private void LoadIndex()
    {
        try
        {
            if (File.Exists(_indexFile) && JsonSerializer.Deserialize<IndexModel>(File.ReadAllText(_indexFile)) is { } m
                && m.Path == Folder.Path && m.Kind == Folder.Kind)
            {
                _items = m.Items.Select(i => i with { SourceName = Folder.Name }).ToList();
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            AppLog.Warn($"folder index {_indexFile}: {e.Message}");
        }
    }

    private void SaveIndex()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_indexFile)!);
            var tmp = _indexFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new IndexModel(Folder.Path, Folder.Kind, [.. _items])));
            File.Move(tmp, _indexFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"folder index {_indexFile}: {e.Message}");
        }
    }

    public void Dispose()
    {
        _disposed = true;
        StopWatcher();
        _poll?.Dispose();
        _debounce?.Dispose();
    }
}
