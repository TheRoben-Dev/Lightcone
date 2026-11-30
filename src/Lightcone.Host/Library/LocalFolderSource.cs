using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lightcone.Core;

namespace Lightcone.Host.Library;

/// <summary>A folder on this device the library lists (settings.json "LocalFolders", or the system's defaults.json).</summary>
/// <param name="Path">Absolute path ("~" is expanded when read from defaults.json).</param>
/// <param name="Name">What Home and search call it ("Clips").</param>
/// <param name="Kind">"videos" (clips: their own Home row, never under Movies) or "movies" (one movie per file).</param>
public sealed record LocalFolder(string Path, string Name, string Kind = LocalFolder.Videos)
{
    public const string Videos = "videos";
    public const string Movies = "movies";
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

    public string Status => Exists ? $"{_items.Count} video{(_items.Count == 1 ? "" : "s")}" : "Folder not found yet";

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
            var found = new List<MediaItem>();
            foreach (var file in Files(Folder.Path, 0, ct))
            {
                var id = $"{Id}:{System.IO.Path.GetRelativePath(Folder.Path, file).Replace('\\', '/')}";
                DateTime added;
                try
                {
                    added = File.GetLastWriteTimeUtc(file);
                }
                catch (IOException)
                {
                    continue;
                }
                found.Add(before.TryGetValue(id, out var known) && known.Added == added ? known : ItemFor(Folder, Id, id, file, added));
            }
            found.Sort((a, b) => b.Added.CompareTo(a.Added));
            var changed = found.Count != before.Count || found.Any(f => !before.ContainsKey(f.Id));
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

    private static IEnumerable<string> Files(string dir, int depth, CancellationToken ct)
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
            if (Directory.Exists(e))
            {
                if (depth < MaxDepth)
                {
                    foreach (var f in Files(e, depth + 1, ct))
                    {
                        yield return f;
                    }
                }
            }
            else if (OpenArgs.VideoExtensions.Contains(System.IO.Path.GetExtension(name)))
            {
                yield return e;
            }
        }
    }

    [GeneratedRegex(@"^(?<title>.+?)[\s._\-]*[\(\[]?(?<year>(19|20)\d{2})[\)\]]?([\s._\-].*)?$")]
    private static partial Regex TitleYear();

    /// <summary>The library item for one file: a clip, or (in a movies folder) a movie with the year from its name.</summary>
    public static MediaItem ItemFor(LocalFolder folder, string sourceId, string id, string file, DateTime added)
    {
        var title = OpenArgs.TitleOf(file);
        int? year = null;
        var movie = folder.Kind == LocalFolder.Movies;
        if (movie && TitleYear().Match(title) is { Success: true } m && m.Groups["title"].Value.Trim() is { Length: > 0 } t)
        {
            title = t.Replace('.', ' ').Replace('_', ' ').Trim();
            year = int.Parse(m.Groups["year"].Value, System.Globalization.CultureInfo.InvariantCulture);
        }
        var parent = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(file)) ?? "";
        // Windows' GetDirectoryName turns '/' into '\', so compare with one kind of separator.
        static string? Norm(string? p) => (System.IO.Path.DirectorySeparatorChar == '\\' ? p?.Replace('\\', '/') : p)?.TrimEnd('/');
        var inSub = !string.Equals(Norm(System.IO.Path.GetDirectoryName(file)), Norm(folder.Path), StringComparison.Ordinal);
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
        };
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
