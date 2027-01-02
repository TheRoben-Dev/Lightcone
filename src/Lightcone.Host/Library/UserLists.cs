using System.Text.Json;

namespace Lightcone.Host.Library;

/// <summary>
/// Audio and subtitle choices remembered for a show (or a movie), plus its playback speed and
/// subtitle / audio delay (seconds) when they were changed from the default, and whether its
/// openings and endings (null = as in Settings) and its filler episodes are skipped.
/// </summary>
public sealed record TrackChoice(string? Audio, string? Subtitle, bool SubtitlesOff, double? Speed = null, double? SubDelay = null, double? AudioDelay = null,
    bool? SkipIntro = null, bool SkipFiller = false)
{
    /// <summary>The very track picked, for files with several in one language (null: only the language is known).</summary>
    public TrackMark? AudioTrack { get; init; }
    public TrackMark? SubtitleTrack { get; init; }
}

/// <summary>A picked track, as its file describes it.</summary>
public sealed record TrackMark(int Index, string? Language = null, string? Title = null, bool Forced = false)
{
    /// <summary>
    /// This track among the ones of a file: the same one, else (another episode, or a new file) the one
    /// with the same language, title and forced flag. Null when nothing is like it.
    /// </summary>
    public TrackMark? Find(IReadOnlyList<TrackMark> tracks) =>
        tracks.FirstOrDefault(t => t == this)
        ?? (Language == null && Title == null ? null : tracks.FirstOrDefault(t => t with { Index = Index } == this));
}

/// <summary>A collection made in Lightcone: a name and the items in it, in the order added.</summary>
public sealed record UserCollection(string Id, string Name, List<string> Items);

/// <summary>
/// What the user keeps on this device (lists.json): the watchlist (item id → when it was added)
/// and collections made in Lightcone. Server watchlists sync through their source on top of this.
/// </summary>
public sealed class UserLists
{
    private readonly string? _file;
    private readonly object _gate = new();
    private Dictionary<string, DateTime> _watchlist;
    private List<UserCollection> _collections;
    private Dictionary<string, TrackChoice> _tracks;
    private Dictionary<string, DateTime> _putAway;

    private sealed record FileModel(Dictionary<string, DateTime>? Watchlist, List<UserCollection>? Collections, Dictionary<string, TrackChoice>? Tracks = null, Dictionary<string, DateTime>? PutAway = null);

    /// <param name="file">Where to keep them; null keeps them in memory only (tests).</param>
    public UserLists(string? file)
    {
        _file = file;
        FileModel? model = null;
        try
        {
            model = file != null && File.Exists(file) ? JsonSerializer.Deserialize<FileModel>(File.ReadAllText(file)) : null;
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            AppLog.Warn($"lists file unreadable, starting fresh: {e.Message}");
        }
        _watchlist = model?.Watchlist ?? new();
        _collections = model?.Collections ?? new();
        _tracks = model?.Tracks ?? new();
        _putAway = model?.PutAway ?? new();
    }

    // ---- taken out of Continue watching ----

    /// <summary>When a movie or show was taken out of Continue watching, if it was.</summary>
    public DateTime? PutAway(string id)
    {
        lock (_gate)
        {
            return _putAway.TryGetValue(id, out var at) ? at : null;
        }
    }

    public void SetPutAway(string id, DateTime? at)
    {
        lock (_gate)
        {
            if (at is { } when)
            {
                _putAway[id] = when;
            }
            else if (!_putAway.Remove(id))
            {
                return;
            }
            Save();
        }
    }

    // ---- remembered tracks ----

    public TrackChoice? TrackChoice(string key)
    {
        lock (_gate)
        {
            return _tracks.GetValueOrDefault(key);
        }
    }

    /// <summary>Updates what's remembered for a show or movie (null arguments keep the old value).</summary>
    public void RememberTracks(string key, string? audio = null, string? subtitle = null, bool? subtitlesOff = null,
        TrackMark? audioTrack = null, TrackMark? subtitleTrack = null)
    {
        lock (_gate)
        {
            var old = _tracks.GetValueOrDefault(key) ?? new TrackChoice(null, null, false);
            // A new language without a track makes the old track void; turning subtitles off keeps it for turning them on again.
            _tracks[key] = old with
            {
                Audio = audioTrack != null ? audioTrack.Language : audio ?? old.Audio,
                AudioTrack = audioTrack ?? (audio != null ? null : old.AudioTrack),
                Subtitle = subtitleTrack != null ? subtitleTrack.Language : subtitle ?? old.Subtitle,
                SubtitleTrack = subtitleTrack ?? (subtitle != null || subtitlesOff == false ? null : old.SubtitleTrack),
                SubtitlesOff = subtitlesOff ?? old.SubtitlesOff,
            };
            Save();
        }
    }

    /// <summary>Remembers a show's or movie's speed and delays (null arguments keep the old value; defaults are stored as null).</summary>
    public void RememberPlayback(string key, double? speed = null, double? subDelay = null, double? audioDelay = null)
    {
        lock (_gate)
        {
            var old = _tracks.GetValueOrDefault(key) ?? new TrackChoice(null, null, false);
            static double? Keep(double? v, double? old, double neutral) => v is { } x ? (Math.Abs(x - neutral) < 0.001 ? null : Math.Round(x, 2)) : old;
            _tracks[key] = old with
            {
                Speed = Keep(speed, old.Speed, 1),
                SubDelay = Keep(subDelay, old.SubDelay, 0),
                AudioDelay = Keep(audioDelay, old.AudioDelay, 0),
            };
            Save();
        }
    }

    /// <summary>Remembers what to pass over in a show (null arguments keep the old value).</summary>
    public void RememberSkips(string key, bool? intro = null, bool? filler = null)
    {
        lock (_gate)
        {
            var old = _tracks.GetValueOrDefault(key) ?? new TrackChoice(null, null, false);
            _tracks[key] = old with { SkipIntro = intro ?? old.SkipIntro, SkipFiller = filler ?? old.SkipFiller };
            Save();
        }
        if (filler != null)
        {
            Changed?.Invoke();  // what's up next is another episode now
        }
    }

    public event Action? Changed;

    // ---- watchlist ----

    public bool OnWatchlist(string id)
    {
        lock (_gate)
        {
            return _watchlist.ContainsKey(id);
        }
    }

    public DateTime? AddedToWatchlist(string id)
    {
        lock (_gate)
        {
            return _watchlist.TryGetValue(id, out var at) ? at : null;
        }
    }

    public void SetWatchlist(string id, bool on)
    {
        lock (_gate)
        {
            if (on == _watchlist.ContainsKey(id))
            {
                return;
            }
            if (on)
            {
                _watchlist[id] = DateTime.UtcNow;
            }
            else
            {
                _watchlist.Remove(id);
            }
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>A saved title is now called something else (it landed in the library): it keeps the day it was saved.</summary>
    public void MoveOnWatchlist(string from, string to)
    {
        lock (_gate)
        {
            if (from == to || !_watchlist.Remove(from, out var at))
            {
                return;
            }
            _watchlist[to] = _watchlist.TryGetValue(to, out var had) && had < at ? had : at;
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Watchlist ids, most recently added first.</summary>
    public IReadOnlyList<string> Watchlist()
    {
        lock (_gate)
        {
            return _watchlist.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).ToList();
        }
    }

    // ---- collections ----

    public IReadOnlyList<UserCollection> Collections
    {
        get
        {
            lock (_gate)
            {
                return _collections.Select(c => c with { Items = [.. c.Items] }).ToList();
            }
        }
    }

    public UserCollection CreateCollection(string name, IEnumerable<string>? items = null)
    {
        UserCollection c;
        lock (_gate)
        {
            var id = Guid.NewGuid().ToString("N")[..12];
            c = new UserCollection(id, name.Trim(), items?.Distinct().ToList() ?? []);
            _collections.Add(c);
            Save();
        }
        Changed?.Invoke();
        return c;
    }

    public void RenameCollection(string id, string name) => Update(id, c => c with { Name = name.Trim() });

    public void DeleteCollection(string id)
    {
        lock (_gate)
        {
            _collections.RemoveAll(c => c.Id == id);
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Adds or removes an item (no-op when it's already that way).</summary>
    public void SetInCollection(string collectionId, string itemId, bool on) => Update(collectionId, c =>
    {
        var items = c.Items.Where(i => i != itemId).ToList();
        if (on)
        {
            items.Add(itemId);
        }
        return c with { Items = items };
    });

    private void Update(string id, Func<UserCollection, UserCollection> change)
    {
        lock (_gate)
        {
            var i = _collections.FindIndex(c => c.Id == id);
            if (i < 0)
            {
                return;
            }
            _collections[i] = change(_collections[i]);
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Titles have other ids now (see <see cref="Renamed"/>).</summary>
    public void Rename(IReadOnlyDictionary<string, string> ids)
    {
        lock (_gate)
        {
            if (Renamed.In(new FileModel(_watchlist, _collections, _tracks, _putAway), ids) is not { } m)
            {
                return;
            }
            (_watchlist, _collections, _tracks, _putAway) = (m.Watchlist ?? new(), m.Collections ?? new(), m.Tracks ?? new(), m.PutAway ?? new());
            Save();
        }
        Changed?.Invoke();
    }

    private void Save()
    {
        if (_file == null)
        {
            return;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new FileModel(_watchlist, _collections, _tracks, _putAway)));
            File.Move(tmp, _file, overwrite: true);
        }
        catch (IOException e)
        {
            AppLog.Warn($"couldn't save lists: {e.Message}");
        }
    }
}
