using System.Security.Cryptography;
using System.Text;
using Lightcone.Host.Library;

namespace Lightcone.Host.Desktop;

/// <summary>
/// Where the app keeps downloaded artwork on disk (one file per URL, named by its SHA-1), so the
/// desktop (MPRIS, `lightcone search`) can point at a poster without downloading anything.
/// </summary>
public static class ArtCache
{
    /// <summary>The folder of downloaded images under the app's art cache.</summary>
    public static string RemoteDir(string artCacheDir) => Path.Combine(artCacheDir, "remote");

    /// <summary>The cache file for <paramref name="url"/>, whether or not it has been downloaded.</summary>
    public static string FileFor(string artCacheDir, string url) =>
        Path.Combine(RemoteDir(artCacheDir), Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url))).ToLowerInvariant());

    /// <summary>
    /// A picture of <paramref name="item"/> already on disk: its local poster, the cached download
    /// of its poster, else its show's or album's (via <paramref name="find"/>). Null when there's none yet.
    /// </summary>
    public static string? PathOf(MediaItem item, string artCacheDir, Func<string, MediaItem?>? find = null, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        string? Of(MediaItem i)
        {
            if (i.Poster is { Length: > 0 } p && exists(p))
            {
                return p;
            }
            return i.PosterUrl is { Length: > 0 } u && FileFor(artCacheDir, u) is var f && exists(f) ? f : null;
        }
        return Of(item) ?? (item.ParentId is { } pid && find?.Invoke(pid) is { } parent ? Of(parent) : null);
    }

    /// <summary>The URL to download so that <see cref="PathOf"/> finds a picture (its own, else its parent's), or null.</summary>
    public static string? UrlToFetch(MediaItem item, Func<string, MediaItem?>? find = null) =>
        item.PosterUrl ?? (item.ParentId is { } pid ? find?.Invoke(pid)?.PosterUrl : null);
}
