using System.Security.Cryptography;
using System.Text;
using Lightcone.Host;
using Godot;

namespace Lightcone.App.Ui;

/// <summary>
/// A picture from a URL (server artwork). Shows a soft placeholder with the initials while
/// it loads, then fades the image in. Files are cached on disk so lists don't download the same
/// icon twice, and at most six pictures download at once. Decoding and scaling happen off the
/// main thread; decoded textures stay in memory up to a budget, least recently used dropped first.
/// </summary>
public partial class RemoteImage : Control
{
    private static readonly SemaphoreSlim Slots = new(6);
    private static readonly System.Net.Http.HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly TextureCache Memory = new(128L * 1024 * 1024);

    private readonly string? _url;
    private readonly string _initials;
    private readonly float _radius;
    private TextureRect? _image;

    public RemoteImage(string? url, string name, Vector2 size, float radius = 10)
    {
        _url = url;
        _radius = radius;
        _initials = string.Concat(name.Split(' ', '-', '_').Where(w => w.Length > 0).Take(2).Select(w => char.ToUpperInvariant(w[0])));
        CustomMinimumSize = size;
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
    }

    public static string CacheDir => Lightcone.Host.Desktop.ArtCache.RemoteDir(Main.Instance.Host!.Paths.ArtCacheDir);

    public override void _Ready()
    {
        var bg = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        bg.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        bg.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.TileColor(_initials + _url).Darkened(0.35f), 0, (int)_radius));
        AddChild(bg);
        var label = UiTheme.Label(_initials, (int)Mathf.Clamp(CustomMinimumSize.Y * 0.32f, 12, 40), UiTheme.Bright);
        label.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(label);
        _image = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = MouseFilterEnum.Ignore,
            Modulate = new Color(1, 1, 1, 0),
        };
        _image.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_image);
        if (_url is { Length: > 0 })
        {
            Load(_url);
        }
    }

    private async void Load(string url)
    {
        var max = Mathf.Max(256, (int)(Mathf.Max(CustomMinimumSize.X, CustomMinimumSize.Y) * 2));
        if (Cached(url, max) is { } cached)
        {
            Show(cached, fade: false);
            return;
        }
        var tex = await TextureAsync(url, max);
        if (tex != null && IsInstanceValid(this) && IsInsideTree())
        {
            Show(tex, fade: true);
        }
    }

    /// <summary>A texture already in memory, or null.</summary>
    public static ImageTexture? Cached(string url) => Memory.Get(url);

    /// <summary>A texture already in memory at the size <see cref="TextureAsync"/> would make for <paramref name="max"/>, or null.</summary>
    public static ImageTexture? Cached(string url, int max) => Memory.Get(SizedKey(url, max));

    /// <summary>
    /// Textures are kept per size class (256 / 512 / 1024 / 2048 px on the long side), so a grid's
    /// small posters and a detail page's big one each get a sharp picture without the grid holding
    /// full-size ones.
    /// </summary>
    private static int Bucket(int max) => max <= 256 ? 256 : max <= 512 ? 512 : max <= 1024 ? 1024 : 2048;

    private static string SizedKey(string url, int max) => $"{Bucket(max)}|{url}";

    private static readonly Dictionary<ImageTexture, int> Holders = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// A control draws this texture now (posters call it as they show one). Textures the cache has
    /// let go of are freed as soon as nothing draws them, rather than whenever .NET collects them,
    /// so scrolling through thousands of posters doesn't pile up video memory.
    /// </summary>
    public static void Hold(ImageTexture tex) => Holders[tex] = Holders.GetValueOrDefault(tex) + 1;

    /// <summary>The control no longer draws it (see <see cref="Hold"/>).</summary>
    public static void Drop(ImageTexture tex)
    {
        var n = Holders.GetValueOrDefault(tex) - 1;
        if (n > 0)
        {
            Holders[tex] = n;
            return;
        }
        Holders.Remove(tex);
        if (!Memory.Contains(tex))
        {
            tex.Dispose();
        }
    }

    private static void Evicted(ImageTexture tex)
    {
        if (!Holders.ContainsKey(tex))
        {
            tex.Dispose();
        }
    }

    /// <summary>Drops every texture held in memory (shutdown, cache cleared).</summary>
    public static void ReleaseMemory() => Memory.Clear();

    /// <summary>
    /// Downloads (or reads from the disk cache, or a local file with <paramref name="local"/>) and
    /// decodes a picture, scaled down to at most <paramref name="max"/> pixels on its long side.
    /// Everything but the texture upload runs on the thread pool. Null when it can't be had or
    /// <paramref name="ct"/> was cancelled (a recycled cell); never throws.
    /// </summary>
    public static async Task<ImageTexture?> TextureAsync(string url, int max, CancellationToken ct = default, bool local = false)
    {
        max = Bucket(max);
        var key = SizedKey(url, max);
        if (Memory.Get(key) is { } cached)
        {
            return cached;
        }
        Image? img;
        try
        {
            img = await Task.Run(async () =>
            {
                var bytes = local ? await File.ReadAllBytesAsync(url, ct) : await Fetch(url, ct);
                if (bytes == null || ct.IsCancellationRequested)
                {
                    return null;
                }
                var img = Decode(bytes);
                if (img == null)
                {
                    return null;
                }
                if (img.GetWidth() > max || img.GetHeight() > max)
                {
                    var scale = (float)max / Mathf.Max(img.GetWidth(), img.GetHeight());
                    img.Resize(Mathf.Max(1, (int)(img.GetWidth() * scale)), Mathf.Max(1, (int)(img.GetHeight() * scale)), Image.Interpolation.Bilinear);
                }
                img.GenerateMipmaps();
                return img;
            }, ct);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (local && e is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn($"poster {url}: {e.Message}");
            }
            return null;  // the placeholder stays
        }
        if (img == null || ct.IsCancellationRequested)
        {
            return null;
        }
        // (Another cell may have loaded the same picture meanwhile: share it.)
        if (Memory.Get(key) is { } raced)
        {
            return raced;
        }
        var tex = ImageTexture.CreateFromImage(img);
        Memory.Add(key, tex, (long)img.GetWidth() * img.GetHeight() * 4 * 4 / 3);
        return tex;
    }

    private void Show(Texture2D tex, bool fade)
    {
        if (_image == null)
        {
            return;
        }
        _image.Texture = tex;
        if (fade && Anim.Enabled)
        {
            CreateTween().TweenProperty(_image, "modulate:a", 1f, Anim.Slow);
        }
        else
        {
            _image.Modulate = Colors.White;
        }
    }

    /// <summary>Downloads <paramref name="url"/> into the disk cache (if it isn't there yet); true when the file is there.</summary>
    public static async Task<bool> EnsureCachedAsync(string url, CancellationToken ct = default)
    {
        try
        {
            return await Fetch(url, ct) != null;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    private static async Task<byte[]?> Fetch(string url, CancellationToken ct)
    {
        var file = Lightcone.Host.Desktop.ArtCache.FileFor(Main.Instance.Host!.Paths.ArtCacheDir, url);
        if (File.Exists(file))
        {
            return await File.ReadAllBytesAsync(file, ct);
        }
        // Waiting for a download slot is where a cell scrolled past gives up, so the ones on
        // screen now aren't stuck behind a queue of posters nobody is looking at any more.
        await Slots.WaitAsync(ct);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", "Lightcone/" + Lightcone.Host.Updates.AppUpdater.DisplayVersion(Main.Instance.Host!.Updater.CurrentVersion));
            using var resp = await Http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length > 8 * 1024 * 1024)
            {
                return null;
            }
            Directory.CreateDirectory(CacheDir);
            await File.WriteAllBytesAsync(file + ".tmp", bytes, CancellationToken.None);
            File.Move(file + ".tmp", file, overwrite: true);
            return bytes;
        }
        finally
        {
            Slots.Release();
        }
    }

    /// <summary>PNG, JPEG or WebP, by their first bytes (sites don't always name files truthfully).</summary>
    private static Image? Decode(byte[] b)
    {
        var img = new Image();
        Error err;
        if (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50)
        {
            err = img.LoadPngFromBuffer(b);
        }
        else if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8)
        {
            err = img.LoadJpgFromBuffer(b);
        }
        else if (b.Length > 12 && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P')
        {
            err = img.LoadWebpFromBuffer(b);
        }
        else
        {
            return null;
        }
        return err == Error.Ok && !img.IsEmpty() ? img : null;
    }

    /// <summary>Size of the picture cache on disk, for Settings.</summary>
    public static long CacheBytes() =>
        Directory.Exists(CacheDir) ? new DirectoryInfo(CacheDir).EnumerateFiles().Sum(f => f.Length) : 0;

    public static void ClearCache()
    {
        Memory.Clear();
        if (Directory.Exists(CacheDir))
        {
            Directory.Delete(CacheDir, recursive: true);
        }
    }

    /// <summary>Decoded textures by URL, least recently used dropped first once over the byte budget.</summary>
    private sealed class TextureCache(long budget)
    {
        private readonly Dictionary<string, LinkedListNode<(string Key, ImageTexture Tex, long Bytes)>> _map = new();
        private readonly LinkedList<(string Key, ImageTexture Tex, long Bytes)> _order = new();
        private long _bytes;
        private readonly HashSet<ImageTexture> _textures = new(ReferenceEqualityComparer.Instance);

        public ImageTexture? Get(string key)
        {
            if (!_map.TryGetValue(key, out var node))
            {
                return null;
            }
            _order.Remove(node);
            _order.AddFirst(node);
            return node.Value.Tex;
        }

        public void Add(string key, ImageTexture tex, long bytes)
        {
            if (_map.Remove(key, out var old))
            {
                _order.Remove(old);
                _bytes -= old.Value.Bytes;
                _textures.Remove(old.Value.Tex);
            }
            _map[key] = _order.AddFirst((key, tex, bytes));
            _textures.Add(tex);
            _bytes += bytes;
            while (_bytes > budget && _order.Count > 1 && _order.Last is { } last)
            {
                _order.RemoveLast();
                _map.Remove(last.Value.Key);
                _textures.Remove(last.Value.Tex);
                _bytes -= last.Value.Bytes;
                Evicted(last.Value.Tex);
            }
        }

        public bool Contains(ImageTexture tex) => _textures.Contains(tex);

        public void Clear()
        {
            _textures.Clear();
            _map.Clear();
            _order.Clear();
            _bytes = 0;
        }
    }
}
