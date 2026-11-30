using System.Text.Json;
using Lightcone.Host.Library;

namespace Lightcone.Host;

/// <summary>
/// Defaults a Linux system (an image, a package, a distro) gives every new user, in
/// <see cref="FilePath"/>. Read once, when a user's settings.json is first created, and never
/// again: after that the user's settings win, even if the file changes or goes away.
/// <code>{ "localFolders": [{ "path": "~/Videos/Savefile Clips", "name": "Clips", "kind": "videos" }] }</code>
/// Paths starting with ~ are in the user's home. Folders that don't exist yet are kept (they list
/// nothing until they appear). Anything unreadable is logged and ignored: first run carries on.
/// </summary>
public static class SystemDefaults
{
    public const string FilePath = "/usr/share/lightcone/defaults.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private sealed record Model(List<FolderModel?>? LocalFolders);

    private sealed record FolderModel(string? Path, string? Name, string? Kind);

    /// <summary>The folders in a defaults file's text, with ~ expanded; null when the text isn't valid.</summary>
    public static IReadOnlyList<LocalFolder>? Parse(string json, string home)
    {
        Model? model;
        try
        {
            model = JsonSerializer.Deserialize<Model>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
        if (model == null)
        {
            return null;
        }
        var list = new List<LocalFolder>();
        foreach (var f in model.LocalFolders ?? [])
        {
            if (f?.Path is not { Length: > 0 } raw)
            {
                continue;
            }
            var path = Expand(raw.Trim(), home);
            if (!System.IO.Path.IsPathRooted(path) || list.Any(l => l.Path == path))
            {
                continue;  // relative paths mean nothing for a system-wide file
            }
            var kind = f.Kind?.Trim().ToLowerInvariant() is LocalFolder.Movies ? LocalFolder.Movies : LocalFolder.Videos;
            var name = f.Name?.Trim() is { Length: > 0 } n ? n : System.IO.Path.GetFileName(path.TrimEnd('/')) is { Length: > 0 } leaf ? leaf : "Videos";
            list.Add(new LocalFolder(path, name, kind));
        }
        return list;
    }

    /// <summary>"~" and "~/x" in the user's home; anything else as given. Linux paths, so always '/'.</summary>
    public static string Expand(string path, string home) =>
        path == "~" ? home
        : path.StartsWith("~/", StringComparison.Ordinal) ? home.TrimEnd('/') + "/" + path[2..]
        : path;

    /// <summary>
    /// <paramref name="fresh"/> (a new user's settings) with the system defaults applied, or as it is
    /// when there is no defaults file (or it can't be read). <paramref name="read"/> returns the file's
    /// text or null when it doesn't exist (tests pass their own).
    /// </summary>
    public static AppSettings Apply(AppSettings fresh, string home, out bool found, Func<string, string?>? read = null, string path = FilePath)
    {
        read ??= ReadFile;
        found = false;
        string? text;
        try
        {
            text = read(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"system defaults {path}: {e.Message}");
            return fresh;
        }
        if (text == null)
        {
            return fresh;
        }
        found = true;
        if (Parse(text, home) is not { } folders)
        {
            AppLog.Warn($"system defaults {path}: not valid JSON, ignored");
            return fresh;
        }
        AppLog.Info($"system defaults {path}: {folders.Count} folder(s){(folders.Count > 0 ? ": " + string.Join(", ", folders.Select(f => $"{f.Name} ({f.Path})")) : "")}");
        return fresh with { LocalFolders = [.. fresh.LocalFolders, .. folders.Where(f => fresh.LocalFolders.All(o => o.Path != f.Path))] };
    }

    private static string? ReadFile(string path) => OperatingSystem.IsWindows() || !File.Exists(path) ? null : File.ReadAllText(path);
}
