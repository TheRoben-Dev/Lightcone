using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>A shared game clip or screenshot. A screenshot is kept as it was sent; of a clip that is large, or that browsers can't play, only a smaller version is.</summary>
public sealed record Clip
{
    public required string Id { get; init; }

    /// <summary>The clips folder it was filed in (changing the folder later leaves older clips where they are).</summary>
    public required string Root { get; init; }

    /// <summary>The original, relative to <see cref="Root"/>.</summary>
    public required string File { get; init; }

    public string? Title { get; init; }
    public string? Game { get; init; }
    public int? SteamAppId { get; init; }
    public string? Description { get; init; }
    public List<string> Tags { get; init; } = [];

    /// <summary>Only the person who shared it sees it, not admins either. Everyone here sees the others.</summary>
    public bool Private { get; init; }
    public DateTime Captured { get; init; }
    public DateTime Added { get; init; } = DateTime.UtcNow;

    public required string AccountId { get; init; }
    /// <summary>The person's name when it was shared, for when the account is gone.</summary>
    public string AccountName { get; init; } = "";
    /// <summary>The key that sent it (Savefile), null when it was added in the browser.</summary>
    public string? KeyId { get; init; }
    public string? Via { get; init; }
    public string ClientId { get; init; } = "";

    public long Size { get; init; }
    /// <summary>How large it was when it was sent, when the server has made it smaller since. Senders know it by this size.</summary>
    public long? SentSize { get; init; }
    /// <summary>It has been through <see cref="Clips.TooHeavy"/>. Clips from before 1.1.0-test.7 still have to.</summary>
    public bool Fitted { get; init; }

    public bool IsSent(string accountId, string? clientId, long size) => AccountId == accountId && ClientId == clientId && (SentSize ?? Size) == size;
    public double Duration { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public double Fps { get; init; }
    public string Codec { get; init; } = "";

    /// <summary>How the original plays: "all" (any browser), "some" (browsers with its codec) or "none".</summary>
    public string Original { get; init; } = "none";

    /// <summary>A playback copy (H.264, one mixed sound track) exists.</summary>
    public bool Copy { get; init; }
    public long CopySize { get; init; }
    public bool Thumb { get; init; }

    /// <summary>"processing", "ready" or "failed".</summary>
    public string State { get; init; } = "processing";
    public string? Error { get; init; }
    public DateTime? Deleted { get; init; }

    /// <summary>The accounts that like it, in the order they did.</summary>
    public List<string> Likes { get; init; } = [];
    /// <summary>Oldest first.</summary>
    public List<ClipComment> Comments { get; init; } = [];
    public List<ClipTag> With { get; init; } = [];

    /// <summary>A screenshot. It lives in the same store and by the same rules as a clip, and shows in Social instead of on the Clips page.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsShot => Clips.IsPicture(File);

    /// <summary>Its page on the site.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Url => (IsShot ? "/social/shot/" : "/clips/") + Id;

    /// <summary>Stands on this person's page: they shared it, or were tagged in it and said yes.</summary>
    public bool IsOn(string accountId) => AccountId == accountId || With.Any(t => t.AccountId == accountId && t.State == "shown");
}

public sealed record ClipComment(string Id, string AccountId, string AccountName, string Text, DateTime At)
{
    /// <summary>The comment it answers.</summary>
    public string? To { get; init; }

    /// <summary>The comments with a new one at the end. An answer to one that is gone is a comment like any other.</summary>
    public static List<ClipComment> Add(List<ClipComment> all, Account who, string? text, string? to, string what)
    {
        var clean = Clips.Clean(text, 1000) ?? throw new ClipException("Write something first.");
        return all.Count >= Clips.MaxComments
            ? throw new ClipException($"{what} has all the comments it can hold.")
            : [.. all, new ClipComment(Social.NewId(), who.Id, who.Name, clean, DateTime.UtcNow) { To = all.Any(c => c.Id == to) ? to : null }];
    }
}

/// <summary>Someone who was playing along.</summary>
/// <param name="State">"asked" until they say whether it shows on their page too: "shown" or "quiet". "off": they took themselves off the clip.</param>
public sealed record ClipTag(string AccountId, string State);

public sealed record ClipSettings
{
    public bool Enabled { get; init; }
    public string? Folder { get; init; }
    public long MaxBytes { get; init; } = 8L << 30;
}

public sealed record ClipsFile
{
    public ClipSettings Settings { get; init; } = new();
    public List<Clip> Clips { get; init; } = [];
}

public sealed record ClipGame(string? Name, int? SteamAppId);

/// <summary>What the sender says about a clip.</summary>
public sealed record ClipUploadBody(string? ClientId, string? FileName, long Size, string? Title, ClipGame? Game, DateTime? CapturedAt, string? Description, List<string>? Tags, bool? Private = null);

public sealed record ClipUpload(string Id, string Root, ClipUploadBody Body, string AccountId, string AccountName, string? KeyId, string? Via, DateTime Started);

/// <summary>A refusal with the HTTP status it should be answered with.</summary>
public sealed class ClipException(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>
/// Shared game clips: their own folder and their own list (clips.json). They are never added to
/// Jellyfin or the media library, so nothing about films and shows (Home, search, history, tickets)
/// can ever pick them up. Clips arrive as resumable uploads and get a thumbnail. One that is larger than it
/// needs to be, or that a browser couldn't play, is replaced by a smaller H.264 version: whoever sent it has the original.
///
/// In the clips folder: &lt;Game&gt;/&lt;title&gt; [id].mp4 are the clips; .lightcone-clips holds unfinished
/// uploads, thumbnails, playback copies and deleted clips.
/// </summary>
public sealed class Clips
{
    /// <summary>Whether a title is only a random file name, such as PdzRiPSzrx3QGkBwkOhD19c or a GUID. It has to look
    /// clearly random: real names in one word (MyFortniteClip2026) are left alone.</summary>
    public static bool IsMadeUp(string? title)
    {
        if (title == null || title.Length < 16 || !title.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')) return false;
        if (Guid.TryParse(title, out _)) return true;
        if (!title.Any(char.IsAsciiDigit) || !title.Any(char.IsAsciiLetter)) return false;
        title = title.Replace("-", "").Replace("_", "");   // what separates words and dates says nothing
        static int Kind(char ch) => char.IsAsciiLetterLower(ch) ? 0 : char.IsAsciiLetterUpper(ch) ? 1 : 2;
        int turns = 0, run = 0, longest = 0;
        for (var i = 0; i < title.Length; i++)
        {
            run = Kind(title[i]) == 0 ? run + 1 : 0;
            longest = Math.Max(longest, run);
            if (i > 0 && Kind(title[i]) != Kind(title[i - 1])) turns++;
        }
        var share = turns / (double)(title.Length - 1);
        return share >= 0.42 || share >= 0.28 && longest <= 3;
    }

    public const string MetaName = ".lightcone-clips";
    public const int ChunkBytes = 16 * 1024 * 1024;
    private const long Reserve = 1L << 30;
    public static readonly TimeSpan TrashLife = TimeSpan.FromDays(7);
    private static readonly TimeSpan UploadLife = TimeSpan.FromDays(7);

    public static readonly string[] Extensions = [".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".flv", ".ts", ".m2ts", ".mts"];

    /// <summary>Screenshots. Nothing that can carry a script, so no SVG.</summary>
    public static readonly string[] PictureExtensions = [".png", ".jpg", ".jpeg", ".webp", ".avif", ".bmp"];
    public const long MaxPictureBytes = 100L << 20;

    public static bool IsPicture(string file) => PictureExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    private readonly string _file;
    private readonly string _uploadsDir;
    private readonly Action<string> _own;
    private readonly Action<string> _ownDir;
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, ClipUpload> _uploads = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();
    private readonly ConcurrentDictionary<string, double> _progress = new();
    private readonly Channel<string> _work = Channel.CreateUnbounded<string>();
    // A screenshot takes a moment; it doesn't wait behind a long clip.
    private readonly Channel<string> _quick = Channel.CreateUnbounded<string>();
    // Clips from before the server made them smaller, one by one when nothing new is waiting.
    private readonly ConcurrentQueue<string> _older = new();
    private readonly ConcurrentDictionary<string, DateTime> _played = new();
    private ClipsFile _data;
    private Timer? _sweeper;

    /// <param name="own">Gives a new file the media group and mode (see Ingest.Own).</param>
    public Clips(string dataDir, Action<string>? own = null, Action<string>? ownDir = null)
    {
        _file = Path.Combine(dataDir, "clips.json");
        _uploadsDir = Path.Combine(dataDir, "clip-uploads");
        _own = own ?? (_ => { });
        _ownDir = ownDir ?? (_ => { });
        Directory.CreateDirectory(_uploadsDir);
        _data = Load(_file);
        foreach (var f in Directory.EnumerateFiles(_uploadsDir, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<ClipUpload>(File.ReadAllText(f), Json.Options) is { } u)
                {
                    _uploads[u.Id] = u;
                }
            }
            catch (JsonException)
            {
                TryDelete(f);
            }
        }
    }

    public ClipSettings Settings
    {
        get
        {
            lock (_gate)
            {
                return _data.Settings;
            }
        }
    }

    public bool Enabled => Settings is { Enabled: true, Folder.Length: > 0 };

    /// <summary>Converting right now, or an upload moved in the last minute: not the time for an update.</summary>
    public bool Busy => !_progress.IsEmpty || _uploads.Values.Any(u => File.Exists(PartPath(u)) && DateTime.UtcNow - File.GetLastWriteTimeUtc(PartPath(u)) < TimeSpan.FromMinutes(1));

    public IReadOnlyList<Clip> All
    {
        get
        {
            lock (_gate)
            {
                return _data.Clips.ToList();
            }
        }
    }

    public Clip? Get(string id)
    {
        lock (_gate)
        {
            return _data.Clips.FirstOrDefault(c => c.Id == id);
        }
    }

    /// <summary>Somebody's film is being converted: older clips wait.</summary>
    public Func<bool>? StandBack { get; set; }

    /// <summary>Somebody is loading this clip's video.</summary>
    public void Played(string id) => _played[id] = DateTime.UtcNow;

    private bool IsPlaying(Clip c) => _played.TryGetValue(c.Id, out var at) && DateTime.UtcNow - at < TimeSpan.FromSeconds(Math.Clamp(c.Duration, 30, 600) + 30);

    public double? Progress(string id) => _progress.TryGetValue(id, out var p) ? p : null;

    /// <summary>Starts the worker and the daily tidy-up; clips that were half done go again.</summary>
    public void Start()
    {
        foreach (var c in All.Where(c => c.State == "processing" && c.Deleted == null))
        {
            Queue(c);
        }
        foreach (var c in All.Where(IsOlder).OrderBy(c => c.Original == "all").ThenByDescending(c => c.Size))   // the ones some devices can't play go first
        {
            _older.Enqueue(c.Id);
        }
        _ = Task.Run(() => WorkAsync(_work.Reader, _older));
        _ = Task.Run(() => WorkAsync(_quick.Reader));
        _sweeper = new Timer(_ => Sweep(DateTime.UtcNow), null, TimeSpan.FromMinutes(1), TimeSpan.FromHours(1));
    }

    /// <summary>A clip from before the server made them smaller, which still has to be looked at.</summary>
    public static bool IsOlder(Clip c) => !c.IsShot && !c.Fitted && c.State != "processing" && c.Deleted == null;

    private void Queue(Clip c) => (c.IsShot ? _quick : _work).Writer.TryWrite(c.Id);

    // ------------------------------------------------------------------ settings

    /// <summary>Saves the settings; a new folder is prepared and must be writable.</summary>
    public ClipSettings Configure(bool enabled, string? folder, long maxBytes)
    {
        folder = string.IsNullOrWhiteSpace(folder) ? null : Path.GetFullPath(folder.Trim()).TrimEnd('/');
        if (enabled && folder == null)
        {
            throw new ClipException("Pick a folder for the clips first.");
        }
        if (folder != null && (folder != Settings.Folder || !Online(folder)))
        {
            Prepare(folder);
        }
        var s = new ClipSettings { Enabled = enabled, Folder = folder, MaxBytes = Math.Clamp(maxBytes, 100L << 20, 512L << 30) };
        lock (_gate)
        {
            _data = _data with { Settings = s };
            Save();
        }
        return s;
    }

    private void Prepare(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var meta = Path.Combine(folder, MetaName);
            foreach (var d in new[] { meta, Path.Combine(meta, "parts"), Path.Combine(meta, "thumbs"), Path.Combine(meta, "play"), Path.Combine(meta, "deleted") })
            {
                Directory.CreateDirectory(d);
                _ownDir(d);
            }
            // Should a library ever be pointed here by mistake, Jellyfin still skips the folder.
            var ignore = Path.Combine(folder, ".ignore");
            if (!File.Exists(ignore))
            {
                File.WriteAllText(ignore, "");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ClipException($"The server can't write to {folder}: {e.Message}");
        }
    }

    /// <summary>
    /// The clips folder is really there. A NAS share that isn't mounted leaves an empty folder behind;
    /// without this check clips would land on the system disk under it.
    /// </summary>
    public static bool Online(string root) => Directory.Exists(Path.Combine(root, MetaName, "parts"));

    /// <summary>Bytes used: originals, playback copies and deleted clips still kept.</summary>
    public long Used() => All.Sum(c => c.Size + c.CopySize);

    // ------------------------------------------------------------------ uploads

    /// <summary>Starts an upload, picks up an unfinished one, or answers with the clip when it is already here.</summary>
    public (ClipUpload? Upload, Clip? Clip) StartUpload(ClipUploadBody b, Account who, ClipKey? key)
    {
        var s = Settings;
        if (!Enabled)
        {
            throw new ClipException("Game clips are turned off on this server.", 403);
        }
        var clientId = (b.ClientId ?? "").Trim();
        var name = Path.GetFileName((b.FileName ?? "").Replace('\\', '/'));
        if (clientId.Length is 0 or > 300)
        {
            throw new ClipException("clientId is missing.");
        }
        var picture = IsPicture(name);
        if (!picture && !Extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase))
        {
            throw new ClipException("Only videos and pictures can be shared.");
        }
        if (b.Size <= 0)
        {
            throw new ClipException("The clip is empty.");
        }
        if (picture && b.Size > MaxPictureBytes)
        {
            throw new ClipException("This screenshot is too large. The limit is 100 MB.", 413);
        }
        if (b.Size > s.MaxBytes)
        {
            throw new ClipException($"This clip is {Ingest.Gb(b.Size)}. The limit on this server is {Ingest.Gb(s.MaxBytes)}.", 413);
        }
        lock (_gate)
        {
            // Sent before: the same clip again never makes a duplicate, and brings a deleted one back.
            if (_data.Clips.FirstOrDefault(c => c.IsSent(who.Id, clientId, b.Size)) is { } have)
            {
                if (have.Deleted == null)
                {
                    return (null, have);
                }
                // Coming back, it follows what the sender says now; it must not turn up in front of everyone by surprise.
                var back = Restore(have.Id);
                return (null, b.Private == null && b.Description == null ? back : Update(have.Id, x => x with
                {
                    Private = b.Private ?? x.Private,
                    Description = b.Description == null ? x.Description : Clean(b.Description, 2000),
                }));
            }
            if (_uploads.Values.FirstOrDefault(u => u.AccountId == who.Id && u.Body.ClientId == clientId && u.Body.Size == b.Size && File.Exists(PartPath(u))) is { } going)
            {
                // Private or public, and the caption, can still change while the file is on its way.
                var hide = b.Private ?? going.Body.Private;
                var caption = b.Description == null ? going.Body.Description : Clean(b.Description, 2000);
                if (hide != going.Body.Private || caption != going.Body.Description)
                {
                    going = going with { Body = going.Body with { Private = hide, Description = caption } };
                    File.WriteAllText(UploadMeta(going.Id), JsonSerializer.Serialize(going, Json.Options));
                    _uploads[going.Id] = going;
                }
                return (going, null);
            }
            var root = s.Folder!;
            if (!Online(root))
            {
                throw new ClipException("The clips drive isn't connected right now. Try again later.", 503);
            }
            if (Ingest.FreeBytes(root) is { } free && free < b.Size + Reserve)
            {
                throw new ClipException($"The clips drive is almost full ({Ingest.Gb(free)} free).", 507);
            }
            var body = b with
            {
                ClientId = clientId,
                FileName = name,
                Title = Clean(b.Title, 140),
                Description = Clean(b.Description, 2000),
                Tags = CleanTags(b.Tags),
            };
            var up = new ClipUpload(Guid.NewGuid().ToString("N"), root, body, who.Id, who.Name, key?.Id, key == null ? null : $"{key.App} on {key.Device}", DateTime.UtcNow);
            try
            {
                File.Create(PartPath(up)).Dispose();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new ClipException($"The server can't write to the clips folder: {e.Message}", 503);
            }
            File.WriteAllText(UploadMeta(up.Id), JsonSerializer.Serialize(up, Json.Options));
            _uploads[up.Id] = up;
            return (up, null);
        }
    }

    public ClipUpload? Upload(string id) => _uploads.TryGetValue(id, out var u) ? u : null;

    public long Offset(ClipUpload u) => new FileInfo(PartPath(u)) is { Exists: true } f ? f.Length : 0;

    /// <summary>Appends a piece at the given offset. Answers with the offset the server is really at, and the clip once complete.</summary>
    public async Task<(long Offset, Clip? Clip)> AppendAsync(ClipUpload u, long offset, Stream body, CancellationToken ct)
    {
        var gate = _locks.GetOrAdd(u.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (Upload(u.Id) == null)
            {
                // Another request just finished it.
                return All.FirstOrDefault(c => c.IsSent(u.AccountId, u.Body.ClientId, u.Body.Size)) is { } done
                    ? (u.Body.Size, done)
                    : throw new ClipException("That upload is gone. Start it again.", 404);
            }
            if (!Online(u.Root) || !File.Exists(PartPath(u)))
            {
                throw new ClipException("The clips drive isn't connected right now. Try again later.", 503);
            }
            var have = Offset(u);
            if (offset == have && have < u.Body.Size)
            {
                await using var fs = new FileStream(PartPath(u), FileMode.Append, FileAccess.Write, FileShare.Read, 1 << 20, useAsync: true);
                var buf = new byte[1 << 20];
                int n;
                while ((n = await body.ReadAsync(buf, ct)) > 0)
                {
                    if (have + n > u.Body.Size)
                    {
                        throw new ClipException("More data than the clip's size.");
                    }
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                    have += n;
                }
            }
            // The sender may have changed its mind about private or public while this piece arrived.
            return have < u.Body.Size ? (have, null) : (have, Finish(Upload(u.Id) ?? u));
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task CancelAsync(ClipUpload u)
    {
        var gate = _locks.GetOrAdd(u.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            TryDelete(PartPath(u));
            Forget(u);
        }
        finally
        {
            gate.Release();
        }
    }

    private void Forget(ClipUpload u)
    {
        _uploads.TryRemove(u.Id, out _);
        _locks.TryRemove(u.Id, out _);
        TryDelete(UploadMeta(u.Id));
    }

    /// <summary>A complete upload becomes a clip: moved into its game's folder and queued for the worker.</summary>
    private Clip Finish(ClipUpload u)
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        var game = GameName(u.Body.Game?.Name);
        var ext = Path.GetExtension(u.Body.FileName!).ToLowerInvariant();
        var stem = NameParser.Safe(u.Body.Title ?? Path.GetFileNameWithoutExtension(u.Body.FileName!)).TrimStart('.');
        if (IsPicture(ext))
        {
            stem = stem.Replace("%", "").Trim();   // ffmpeg reads %d in a picture's name as a numbered series
        }
        stem = stem.Length == 0 ? IsPicture(ext) ? "Screenshot" : "Clip" : Bytes(stem, 150);
        var dir = NameParser.Safe(game ?? "").TrimStart('.') is { Length: > 0 } g ? Bytes(g, 100) : "Other";
        var rel = Path.Combine(dir, $"{stem} [{id}]{ext}");
        var target = Path.Combine(u.Root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        _ownDir(Path.GetDirectoryName(target)!);
        File.Move(PartPath(u), target);
        _own(target);
        var captured = u.Body.CapturedAt?.ToUniversalTime() ?? DateTime.UtcNow;
        var clip = new Clip
        {
            Id = id, Root = u.Root, File = rel, Title = u.Body.Title, Game = game, SteamAppId = u.Body.Game?.SteamAppId, Description = u.Body.Description, Tags = u.Body.Tags ?? [], Private = u.Body.Private == true,
            Captured = captured > DateTime.UtcNow.AddDays(1) ? DateTime.UtcNow : captured,
            AccountId = u.AccountId, AccountName = u.AccountName, KeyId = u.KeyId, Via = u.Via, ClientId = u.Body.ClientId!, Size = u.Body.Size,
        };
        lock (_gate)
        {
            _data = _data with { Clips = [.. _data.Clips, clip] };
            Save();
        }
        Forget(u);
        AppLog.Info($"clips: {clip.AccountName} {(clip.Private ? "added a private clip" : "shared " + rel)} ({Ingest.Gb(clip.Size)}){(clip.Via == null ? "" : " from " + clip.Via)}");
        Queue(clip);
        return clip;
    }

    // ------------------------------------------------------------------ changing

    public Clip? Update(string id, Func<Clip, Clip> change)
    {
        lock (_gate)
        {
            var i = _data.Clips.FindIndex(c => c.Id == id);
            if (i < 0)
            {
                return null;
            }
            var list = _data.Clips.ToList();
            list[i] = change(list[i]);
            _data = _data with { Clips = list };
            Save();
            return list[i];
        }
    }

    public const int MaxComments = 1000;

    public Clip? Like(string id, string accountId, bool on) =>
        Update(id, c => c.Likes.Contains(accountId) == on ? c : c with { Likes = on ? [.. c.Likes, accountId] : c.Likes.Where(x => x != accountId).ToList() });

    public Clip? Comment(string id, Account who, string? text, string? to = null) =>
        Update(id, c => c with { Comments = ClipComment.Add(c.Comments, who, text, to, "This clip") });

    /// <summary>Who was playing along. Someone who took themselves off a clip isn't put back on it.</summary>
    public Clip? Tag(string id, IReadOnlyList<string> people) => Update(id, c => c with
    {
        With = [.. c.With.Where(t => t.State == "off" || people.Contains(t.AccountId)), .. people.Where(p => p != c.AccountId && c.With.All(t => t.AccountId != p)).Select(p => new ClipTag(p, "asked"))],
    });

    /// <summary>A tagged person's own answer.</summary>
    public Clip? AnswerTag(string id, string accountId, string state) =>
        Update(id, c => c with { With = c.With.Select(t => t.AccountId == accountId ? t with { State = state } : t).ToList() });

    public Clip? Uncomment(string id, string commentId) =>
        Update(id, c => c with { Comments = c.Comments.Where(x => x.Id != commentId).ToList() });

    /// <summary>The same change to several clips, written to disk once.</summary>
    public void UpdateMany(IReadOnlySet<string> ids, Func<Clip, Clip> change)
    {
        lock (_gate)
        {
            _data = _data with { Clips = _data.Clips.Select(c => ids.Contains(c.Id) ? change(c) : c).ToList() };
            Save();
        }
    }

    /// <summary>Moves a clip to the deleted ones, where it stays for a week.</summary>
    public Clip? Delete(string id)
    {
        lock (_gate)
        {
            if (Get(id) is not { Deleted: null } c)
            {
                return Get(id);
            }
            Relocate(PathOf(c), TrashPath(c));
            return Update(id, x => x with { Deleted = DateTime.UtcNow });
        }
    }

    public Clip? Restore(string id)
    {
        lock (_gate)
        {
            if (Get(id) is not { Deleted: not null } c)
            {
                return Get(id);
            }
            Relocate(TrashPath(c), PathOf(c));
            var back = Update(id, x => x with { Deleted = null });
            if (back?.State == "processing")
            {
                Queue(back);
            }
            else if (back != null && IsOlder(back))
            {
                _older.Enqueue(back.Id);
            }
            return back;
        }
    }

    /// <summary>Removes a deleted clip's files for good.</summary>
    public bool Purge(string id)
    {
        lock (_gate)
        {
            if (Get(id) is not { Deleted: not null } c || !Online(c.Root))
            {
                return false;
            }
            TryDelete(TrashPath(c));
            TryDelete(CopyPath(c));
            TryDelete(ThumbPath(c));
            _data = _data with { Clips = _data.Clips.Where(x => x.Id != id).ToList() };
            Save();
            AppLog.Info($"clips: removed {(c.Private ? "a private clip" : c.File)}");
            return true;
        }
    }

    /// <summary>An account was removed: nobody can see its private clips any more, so they go with it (for good after a week), and so do its likes. Its comments stay, with the name.</summary>
    /// <param name="everything">The person's page was private: then that goes for all their clips.</param>
    public void ForgetAccount(string accountId, bool everything = false)
    {
        UpdateMany(All.Where(c => c.Likes.Contains(accountId) || c.With.Any(t => t.AccountId == accountId)).Select(c => c.Id).ToHashSet(),
            c => c with { Likes = c.Likes.Where(x => x != accountId).ToList(), With = c.With.Where(t => t.AccountId != accountId).ToList() });
        if (everything)
        {
            // The page was private, so its clips stay out of everyone's Recently deleted as well.
            UpdateMany(All.Where(c => c.AccountId == accountId && !c.Private).Select(c => c.Id).ToHashSet(), c => c with { Private = true });
        }
        foreach (var c in All.Where(c => c.AccountId == accountId && (c.Private || everything) && c.Deleted == null))
        {
            try
            {
                Delete(c.Id);
            }
            catch (ClipException e)
            {
                AppLog.Warn($"clips: a removed account's private clip is still there: {e.Message}");
            }
        }
    }

    private void Relocate(string from, string to)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            _ownDir(Path.GetDirectoryName(to)!);
            File.Move(from, to, overwrite: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Already gone from the disk (removed by hand): deleting it in Lightcone still has to work.
            if (File.Exists(from) || !Directory.Exists(Path.GetDirectoryName(from)))
            {
                throw new ClipException("The clips drive isn't answering, so nothing was changed. Try again later.", 503);
            }
        }
    }

    public void Sweep(DateTime now)
    {
        try
        {
            foreach (var c in All.Where(c => c.Deleted is { } d && now - d > TrashLife))
            {
                Purge(c.Id);
            }
            foreach (var u in _uploads.Values.Where(u => Online(u.Root) && now - LastTouched(u) > UploadLife).ToList())
            {
                _ = CancelAsync(u);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"clips: tidy-up: {e.Message}");
        }
    }

    private DateTime LastTouched(ClipUpload u) => File.Exists(PartPath(u)) ? File.GetLastWriteTimeUtc(PartPath(u)) : u.Started;

    // ------------------------------------------------------------------ files

    public string PathOf(Clip c) => Path.Combine(c.Root, c.File);
    public string CopyPath(Clip c) => Path.Combine(c.Root, MetaName, "play", c.Id + (c.IsShot ? ".jpg" : ".mp4"));
    public string ThumbPath(Clip c) => Path.Combine(c.Root, MetaName, "thumbs", c.Id + ".jpg");
    private static string TrashPath(Clip c) => Path.Combine(c.Root, MetaName, "deleted", c.Id + Path.GetExtension(c.File));
    private static string PartPath(ClipUpload u) => Path.Combine(u.Root, MetaName, "parts", u.Id + ".part");
    private string UploadMeta(string id) => Path.Combine(_uploadsDir, id + ".json");

    public static bool IsId(string id) => id.Length == 12 && id.All(char.IsAsciiHexDigitLower);

    public static string ContentType(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".mp4" or ".m4v" or ".mov" => "video/mp4",
        ".webm" => "video/webm",
        ".mkv" => "video/x-matroska",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".avif" => "image/avif",
        ".bmp" => "image/bmp",
        _ => "application/octet-stream",
    };

    // ------------------------------------------------------------------ names

    /// <summary>
    /// The game's name as clips already here spell it; "warframe" (Savefile's tags are lower case)
    /// becomes "Warframe" when it is the first.
    /// </summary>
    public string? GameName(string? name)
    {
        if (Clean(name, 80) is not { } n)
        {
            return null;
        }
        if (All.Select(c => c.Game).FirstOrDefault(g => string.Equals(g, n, StringComparison.OrdinalIgnoreCase)) is { } known)
        {
            return known;
        }
        return n.Any(char.IsUpper) ? n : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(n);
    }

    public static string? Clean(string? s, int max)
    {
        s = s?.Trim();
        if (string.IsNullOrEmpty(s))
        {
            return null;
        }
        if (s.Length > max)
        {
            // Never cut an emoji in half.
            s = s[..(char.IsHighSurrogate(s[max - 1]) ? max - 1 : max)].TrimEnd();
        }
        return s;
    }

    public static List<string> CleanTags(IEnumerable<string>? tags) =>
        (tags ?? []).Select(t => Clean(t?.TrimStart('#'), 40)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();

    /// <summary>At most this many UTF-8 bytes: file names are limited in bytes, not letters.</summary>
    private static string Bytes(string s, int max)
    {
        while (System.Text.Encoding.UTF8.GetByteCount(s) > max)
        {
            s = s[..^(s.Length > 1 && char.IsLowSurrogate(s[^1]) ? 2 : 1)];
        }
        return s.TrimEnd(' ', '.');
    }

    // ------------------------------------------------------------------ the worker

    /// <param name="older">Done one at a time while the queue is empty, and not while somebody needs the server.</param>
    private async Task WorkAsync(ChannelReader<string> queue, ConcurrentQueue<string>? older = null)
    {
        while (true)
        {
            if (!queue.TryRead(out var id))
            {
                if (older is not { IsEmpty: false })
                {
                    await queue.WaitToReadAsync();
                }
                else if (StandBack?.Invoke() != true && older.TryDequeue(out var old))
                {
                    await OlderAsync(old);
                }
                else
                {
                    using var nap = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    try
                    {
                        await queue.WaitToReadAsync(nap.Token);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }
                continue;
            }
            if (Get(id) is not { State: "processing", Deleted: null })
            {
                continue;
            }
            _progress[id] = 0;
            try
            {
                await ProcessAsync(id);
            }
            catch (Exception e)
            {
                AppLog.Warn($"clips: {id}: {e.GetType().Name}: {e.Message}");
                Update(id, c => c with { State = "failed", Error = "The server couldn't prepare this clip." });
            }
            finally
            {
                _progress.TryRemove(id, out _);
            }
        }
    }

    /// <summary>An older clip stays as it is, and can be watched, until its smaller version is ready.</summary>
    internal async Task OlderAsync(string id)
    {
        try
        {
            if (Get(id) is not { } c || !IsOlder(c) || !File.Exists(PathOf(c)))
            {
                return;   // a drive that is away is tried again after the next start
            }
            var (code, json) = await RunAsync("ffprobe", ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", PathOf(c)], null);
            if (code == 0 && Probe(json) is { } p)
            {
                var size = new FileInfo(PathOf(c)).Length;
                var plan = PlanFor(p, size);
                if (plan.NeedsCopy && !await ReplaceAsync(c, p, plan, null))
                {
                    AppLog.Warn($"clips: {id} couldn't be made smaller and stays as it was");
                }
            }
            Update(id, x => x.Deleted == null ? x with { Fitted = true } : x);
            if (!_older.Any(x => Get(x) is { } left && IsOlder(left)))
            {
                AppLog.Info("clips: all older clips have been looked at");
            }
        }
        catch (Exception e)
        {
            AppLog.Warn($"clips: {id}: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// Makes the version that plays everywhere and puts it in the original's place. False when that failed or wouldn't
    /// help; the original is then still there.
    /// </summary>
    private async Task<bool> ReplaceAsync(Clip c, Probed p, PlaybackPlan plan, Action<double>? progress)
    {
        var src = PathOf(c);
        var tmp = Path.Combine(c.Root, MetaName, "play", c.Id + ".tmp");
        var (cc, _) = await RunAsync("ffmpeg", CopyArgs(src, tmp, p, plan.CopyVideo), line =>
        {
            if (line.StartsWith("out_time_us=", StringComparison.Ordinal) && long.TryParse(line.AsSpan(12), out var us) && p.Info.Duration > 0)
            {
                progress?.Invoke(Math.Clamp(us / 1e6 / p.Info.Duration, 0, 1));
            }
        });
        try
        {
            if (cc != 0 || new FileInfo(tmp) is not { Exists: true, Length: > 0 } made)
            {
                return false;
            }
            // The original goes, so look at what came out first.
            var (code, json) = await RunAsync("ffprobe", ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", tmp], null);
            if (code != 0 || Probe(json) is not { Info: { VideoCodec: "h264", Width: > 0 } } n || n.Info.Audio.Count != Math.Min(1, p.Info.Audio.Count)
                || p.Info.Duration > 0 && Math.Abs(n.Info.Duration - p.Info.Duration) > Math.Max(1, p.Info.Duration * 0.02))
            {
                AppLog.Warn($"clips: {c.Id}: the smaller version isn't complete, so the original stays");
                return false;
            }
            if (plan.Original == "all" && made.Length >= new FileInfo(src).Length)
            {
                return false;
            }
            _own(tmp);
            using (var f = new FileStream(tmp, FileMode.Open, FileAccess.ReadWrite))
            {
                f.Flush(flushToDisk: true);
            }
            // Nobody's clip changes while it plays.
            for (var waited = 0; waited < 120 && Get(c.Id) is { Deleted: null } now && IsPlaying(now); waited++)
            {
                await Task.Delay(5000);
            }
            lock (_gate)
            {
                // Deleted in the meantime: the original stays with the deleted ones, and is done again if it comes back.
                if (Get(c.Id) is not { Deleted: null } now || PathOf(now) != src || !File.Exists(src))
                {
                    return true;
                }
                var rel = Path.ChangeExtension(now.File, ".mp4");
                var (before, after) = (new FileInfo(src).Length, made.Length);
                File.Move(tmp, Path.Combine(now.Root, rel), overwrite: true);
                Update(c.Id, x => x with
                {
                    File = rel, SentSize = x.SentSize ?? x.Size, Size = after, Width = n.Info.Width, Height = n.Info.Height, Fps = n.Fps, Codec = n.Info.VideoCodec,
                    Original = "all", Copy = false, CopySize = 0, State = "ready", Error = null, Fitted = true,
                });
                if (rel != now.File)
                {
                    TryDelete(src);
                }
                TryDelete(CopyPath(now));
                AppLog.Info($"clips: {c.Id}: {before / 1048576d:0.#} MB is now {after / 1048576d:0.#} MB");
            }
            return true;
        }
        finally
        {
            TryDelete(tmp);
        }
    }

    internal async Task ProcessAsync(string id)
    {
        var c = Get(id)!;
        var src = PathOf(c);
        if (c.IsShot)
        {
            await PictureAsync(c, src);
            return;
        }
        var (code, json) = await RunAsync("ffprobe", ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", src], null);
        if (code != 0 || Probe(json) is not { } p)
        {
            Update(id, x => x with { State = "failed", Error = "This file isn't a video the server can read." });
            return;
        }
        var size = new FileInfo(src).Length;
        var plan = PlanFor(p, size);
        c = Update(id, x => x with { Duration = p.Info.Duration, Width = p.Info.Width, Height = p.Info.Height, Fps = p.Fps, Codec = p.Info.VideoCodec, Original = plan.NeedsCopy ? "none" : plan.Original })!;

        // A frame from the middle: clips are saved just after something happened, and often start on nothing.
        var thumb = ThumbPath(c);
        var (tc, _) = await RunAsync("ffmpeg", ["-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-ss", Num(p.Info.Duration / 2), "-i", src, "-map", "0:v:0", "-frames:v", "1",
            "-vf", "scale='min(960,iw)':-2", "-q:v", "4", "-f", "image2", thumb + ".tmp"], null);
        if (tc == 0 && File.Exists(thumb + ".tmp"))
        {
            File.Move(thumb + ".tmp", thumb, overwrite: true);
            Update(id, x => x with { Thumb = true });
        }
        TryDelete(thumb + ".tmp");

        if (!plan.NeedsCopy)
        {
            // The size differs when the server stopped right after it had put a smaller version in place.
            Update(id, x => x with { State = "ready", Error = null, Fitted = true, SentSize = x.SentSize ?? (x.Size == size ? null : x.Size), Size = size });
            return;
        }
        if (!await ReplaceAsync(c, p, plan, done => _progress[id] = done))
        {
            // What was sent is still there, and plays at least on devices that know the codec.
            var plays = plan.Original == "all";
            Update(id, x => x with { State = plays ? "ready" : "failed", Original = plan.Original, Fitted = true, Error = plays ? null : "The server couldn't make a version of this clip that plays everywhere." });
        }
    }

    // A picture that unpacks to more than this is refused before it eats the memory.
    private static readonly string[] PixelLimit = ["-max_pixels", "150000000"];

    /// <summary>A small picture for tiles, and one that loads quickly and opens in every browser.</summary>
    private async Task PictureAsync(Clip c, string src)
    {
        var (code, json) = await RunAsync("ffprobe", ["-v", "error", .. PixelLimit, "-print_format", "json", "-show_format", "-show_streams", src], null);
        if (code != 0 || Probe(json) is not { Info: { Width: > 0, Height: > 0 } p })
        {
            Update(c.Id, x => x with { State = "failed", Error = "This file isn't a picture the server can read." });
            return;
        }
        var everywhere = p.VideoCodec is "png" or "mjpeg" or "webp";
        Update(c.Id, x => x with { Width = p.Width, Height = p.Height, Codec = p.VideoCodec == "mjpeg" ? "jpeg" : p.VideoCodec, Original = everywhere ? "all" : "none" });
        if (!await Shrink(ThumbPath(c), 960, "4", "yuvj420p"))
        {
            Update(c.Id, x => x with { State = "failed", Error = "This file isn't a picture the server can read." });
            return;
        }
        Update(c.Id, x => x with { Thumb = true });
        var copy = !everywhere || c.Size > 1_500_000 || Math.Max(p.Width, p.Height) > 2560;
        if (copy && !await Shrink(CopyPath(c), 2560, "2", "yuvj444p"))
        {
            Update(c.Id, x => x with { State = everywhere ? "ready" : "failed", Error = everywhere ? null : "The server couldn't prepare this screenshot." });
            return;
        }
        if (Get(c.Id) == null)
        {
            TryDelete(CopyPath(c));
            TryDelete(ThumbPath(c));
            return;
        }
        Update(c.Id, x => x with { State = "ready", Error = null, Copy = copy, CopySize = copy ? new FileInfo(CopyPath(c)).Length : 0 });

        async Task<bool> Shrink(string to, int side, string quality, string pixels)
        {
            var tmp = to + ".tmp";
            var (r, _) = await RunAsync("ffmpeg", ["-hide_banner", "-loglevel", "error", "-nostdin", "-y", .. PixelLimit, "-i", src, "-map", "0:v:0", "-frames:v", "1", "-map_metadata", "-1",
                "-vf", $"scale='min({side},iw)':'min({side},ih)':force_original_aspect_ratio=decrease", "-c:v", "mjpeg", "-pix_fmt", pixels, "-q:v", quality, "-f", "image2", "-update", "1", tmp], null);
            if (r != 0 || new FileInfo(tmp) is not { Exists: true, Length: > 0 })
            {
                TryDelete(tmp);
                return false;
            }
            File.Move(tmp, to, overwrite: true);
            _own(to);
            return true;
        }
    }

    /// <param name="Original">Who can play the file as it is: "all", "some" (needs its codec) or "none".</param>
    /// <param name="CopyVideo">The copy keeps the video untouched and only repackages it / mixes the sound.</param>
    public sealed record PlaybackPlan(string Original, bool NeedsCopy, bool CopyVideo);

    /// <summary>
    /// H.264 in MP4 with one sound track plays everywhere. Several tracks (game and microphone apart)
    /// always get a copy with the tracks mixed, because browsers only play the first one.
    /// </summary>
    public static PlaybackPlan Plan(ProbeInfo p, string? pixelFormat)
    {
        var mp4 = p.Container.Contains("mp4", StringComparison.Ordinal) || p.Container.Contains("mov", StringComparison.Ordinal);
        var h264 = p.VideoCodec == "h264" && pixelFormat is ("yuv420p" or "yuvj420p");
        var sound = p.Audio.Count == 0 || p.Audio.Count == 1 && p.Audio[0].Codec == "aac";
        if (h264)
        {
            return mp4 && sound ? new("all", false, false) : new("none", true, true);
        }
        return new(mp4 && sound && p.VideoCodec is ("hevc" or "av1") ? "some" : "none", true, false);
    }

    /// <summary>The most a clip may use, in bits per second. Enough for a busy game at that size, and it starts at once on a phone.</summary>
    internal static long MostBitrate(int width, int height, double fps)
    {
        var pixels = Math.Min(1920d * 1080, (double)width * height);
        // Smaller pictures need more per pixel.
        return (long)((fps > 31 ? 10e6 : 6.5e6) * Math.Clamp(Math.Pow(pixels / (1920 * 1080), 0.75), 0.15, 1));
    }

    /// <summary>More than 1080p, more than 60 pictures a second, or clearly more data than such a clip needs.</summary>
    internal static bool TooHeavy(ProbeInfo p, double fps, long size) =>
        Math.Min(p.Width, p.Height) > 1080 || Math.Max(p.Width, p.Height) > 2560 || fps > 61
        || p.Duration > 0 && size * 8 / p.Duration > MostBitrate(p.Width, p.Height, fps) * 1.25;

    internal static PlaybackPlan PlanFor(Probed p, long size)
    {
        var plan = Plan(p.Info, p.PixelFormat);
        return TooHeavy(p.Info, p.Fps, size) ? plan with { NeedsCopy = true, CopyVideo = false } : plan;
    }

    internal static List<string> CopyArgs(string src, string output, Probed probed, bool copyVideo)
    {
        var p = probed.Info;
        List<string> a = ["-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-progress", "pipe:1", "-nostats", "-i", src];
        if (p.Audio.Count > 1)
        {
            a.AddRange(["-filter_complex", string.Concat(p.Audio.Select(t => $"[0:{t.Index}]")) + $"amix=inputs={p.Audio.Count}:duration=longest:normalize=0,alimiter=limit=0.97[mix]"]);
        }
        a.AddRange(["-map", "0:v:0"]);
        if (p.Audio.Count > 0)
        {
            a.AddRange(["-map", p.Audio.Count > 1 ? "[mix]" : $"0:{p.Audio[0].Index}"]);
        }
        if (copyVideo)
        {
            a.AddRange(["-c:v", "copy"]);
        }
        else
        {
            // Up to 1080p on the short side and 2560 on the long one: upright phones, 9:16 exports and ultrawide screens included.
            var vf = "scale=w='min(iw,if(gte(iw,ih),2560,1080))':h='min(ih,if(gte(iw,ih),1080,2560))':force_original_aspect_ratio=decrease:force_divisible_by=2";
            if (probed.Fps > 61)
            {
                vf = "fps=60," + vf;
            }
            if (probed.Transfer is "smpte2084" or "arib-std-b67")
            {
                // HDR shown as it is looks grey; this brings it to what an ordinary screen shows.
                vf += ",zscale=t=linear:npl=203,format=gbrpf32le,zscale=p=bt709,tonemap=hable:desat=0,zscale=t=bt709:m=bt709:r=tv";
            }
            var most = MostBitrate(p.Width, p.Height, probed.Fps);
            a.AddRange(["-c:v", "libx264", "-preset", "veryfast", "-crf", "21", "-maxrate", most.ToString(CultureInfo.InvariantCulture), "-bufsize", (most * 2).ToString(CultureInfo.InvariantCulture),
                "-pix_fmt", "yuv420p", "-profile:v", "high", "-vf", vf]);
        }
        if (p.Audio.Count > 0)
        {
            a.AddRange(["-c:a", "aac", "-b:a", "192k", "-ac", "2"]);
        }
        a.AddRange(["-sn", "-dn", "-map_chapters", "-1", "-movflags", "+faststart", "-f", "mp4", output]);
        return a;
    }

    internal sealed record Probed(ProbeInfo Info, string? PixelFormat, double Fps, string? Transfer = null);

    internal static Probed? Probe(string json)
    {
        try
        {
            if (Streams.ParseProbe(json, null) is not { VideoCodec.Length: > 0 } info)
            {
                return null;
            }
            using var doc = JsonDocument.Parse(json);
            var v = doc.RootElement.GetProperty("streams").EnumerateArray().First(s => s.TryGetProperty("codec_type", out var t) && t.GetString() == "video");
            var fps = 0d;
            if (v.TryGetProperty("avg_frame_rate", out var r) && r.GetString()?.Split('/') is [var n, var d] &&
                double.TryParse(n, CultureInfo.InvariantCulture, out var nn) && double.TryParse(d, CultureInfo.InvariantCulture, out var dd) && dd > 0)
            {
                fps = Math.Round(nn / dd, 3);
            }
            return new(info, v.TryGetProperty("pix_fmt", out var pf) ? pf.GetString() : null, fps, v.TryGetProperty("color_transfer", out var ct) ? ct.GetString() : null);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    /// <param name="most">Stopped when it takes longer than this.</param>
    internal static async Task<(int Code, string Output)> RunAsync(string tool, List<string> args, Action<string>? line, TimeSpan? most = null)
    {
        var psi = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        args.ForEach(psi.ArgumentList.Add);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"{tool} didn't start.");
        try
        {
            // Someone watching a film comes first.
            p.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
        using var late = new Timer(_ =>
        {
            try
            {
                p.Kill(true);
            }
            catch (InvalidOperationException)
            {
            }
        }, null, most ?? Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        var err = p.StandardError.ReadToEndAsync();
        var sb = new System.Text.StringBuilder();
        while (await p.StandardOutput.ReadLineAsync() is { } l)
        {
            if (line != null)
            {
                line(l);
            }
            else
            {
                sb.AppendLine(l);
            }
        }
        await p.WaitForExitAsync();
        if (p.ExitCode != 0)
        {
            var text = await err;
            AppLog.Warn($"clips: {tool} exited {p.ExitCode}: {AppLog.Scrub(text[..Math.Min(text.Length, 600)])}");
        }
        return (p.ExitCode, sb.ToString());
    }

    private static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private void Save() => Json.Save(_file, _data);

    private static ClipsFile Load(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<ClipsFile>(File.ReadAllText(file), Json.Options) ?? new() : new();
        }
        catch (JsonException e)
        {
            // Keep the damaged list for a rescue instead of writing an empty one over it.
            AppLog.Error($"clips: clips.json can't be read ({e.Message}); set aside");
            File.Move(file, $"{file}.corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}", overwrite: true);
            return new();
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
