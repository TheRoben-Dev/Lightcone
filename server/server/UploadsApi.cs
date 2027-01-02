using System.Text.Json;
using Lightcone.Host;

namespace Lightcone.Web;

public sealed record UploadHomeBody(string? Folder);

/// <summary>
/// The one place uploads go. An admin picks a disk, share or folder; Lightcone makes an Uploads folder there with
/// one for movies and one for shows, and adds those to the libraries. What is already there is used, never moved.
/// </summary>
public static class UploadsApi
{
    private const string Name = "Uploads";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(25);
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    public static void Map(WebApplication app, ServerContext s)
    {
        app.MapGet("/api/admin/uploads", (CancellationToken ct) => Guard(() => ShowAsync(s, ct), Patience));
        app.MapPut("/api/admin/uploads", (UploadHomeBody b, CancellationToken ct) => Guard(async () =>
        {
            await Gate.WaitAsync(ct);
            try
            {
                s.Ingest.SetHome(string.IsNullOrWhiteSpace(b.Folder) ? null : await MakeAsync(s, b.Folder.Trim(), ct));
            }
            finally
            {
                Gate.Release();
            }
            return await ShowAsync(s, ct);
        }, TimeSpan.FromMinutes(2)));
    }

    private static async Task<IResult> Guard(Func<Task<object>> f, TimeSpan patience)
    {
        try
        {
            // On a thread of its own: a NAS that is off can hold a look at a folder up for minutes.
            return Results.Ok(await Task.Run(f).WaitAsync(patience));
        }
        catch (TimeoutException)
        {
            return Error("One of the folders doesn’t answer. Is the NAS on?", 504);
        }
        catch (InvalidOperationException e)
        {
            return Error(e.Message);
        }
        catch (HttpRequestException e)
        {
            return Error($"Jellyfin didn’t go along: {e.Message}", 502);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Error($"The folder couldn’t be made: {e.Message}", 409);
        }
    }

    private static async Task<object> ShowAsync(ServerContext s, CancellationToken ct) => new
    {
        home = Home(s, await s.Ingest.DestinationsAsync(ct)),
        suggestions = await ClipsApi.SuggestionsAsync(s, Name, ct),
    };

    /// <summary>The upload location and how it is doing, or null when uploaders pick a folder themselves.</summary>
    internal static object? Home(ServerContext s, List<Destination> dests)
    {
        if (s.Ingest.Settings.Home is not { } home)
        {
            return null;
        }
        var movies = s.Ingest.HomeTrouble(home, dests, "movies");
        var shows = s.Ingest.HomeTrouble(home, dests, "tvshows");
        var wrong = movies ?? shows;
        var there = wrong?.State != "offline";
        var at = dests.FirstOrDefault(d => d.Path == home.Movies || d.Path == home.Shows);
        return new
        {
            home.Folder,
            home.Movies,
            home.Shows,
            state = wrong?.State ?? "ok",
            text = wrong?.Text,
            canMovies = movies == null,
            canShows = shows == null,
            free = there ? at?.Free : null,
            total = there ? at?.Total : null,
            network = there && ServerApi.IsNetwork(home.Folder),
            // Worth a warning: filling the system disk stops the whole server.
            systemDisk = there && ClipsApi.Device(home.Folder) is { } d && d == ClipsApi.Device(s.Options.DataDir),
        };
    }

    private sealed record Lib(string Name, string? Type, List<string> Paths);

    private static async Task<UploadHome> MakeAsync(ServerContext s, string picked, CancellationToken ct)
    {
        var at = picked.StartsWith('/') ? Path.GetFullPath(picked).TrimEnd('/') : "";
        if (at.Length == 0 || !s.Server.MayBrowse(at))
        {
            throw new InvalidOperationException("Pick a folder inside the ones Lightcone Server can see.");
        }
        // The Uploads folder itself was picked, or the place to make it in.
        var (around, home) = Path.GetFileName(at).Equals(Name, StringComparison.OrdinalIgnoreCase) ? (Path.GetDirectoryName(at)!, at) : (at, Child(at, Name));
        if (!Directory.Exists(home) && around is "/" or "/srv" or "/mnt" or "/media")
        {
            throw new InvalidOperationException($"{around} itself is on the server’s system disk. Pick a disk or share inside it.");
        }
        var start = Directory.Exists(home) ? home : around;
        if (!Directory.Exists(start))
        {
            throw new InvalidOperationException($"{start} isn’t there. Is the NAS or disk connected?");
        }
        var movies = Child(home, "Movies");
        var shows = Child(home, "Shows", "TV Shows", "TV", "Series");

        var libs = (await s.Jellyfin.LibrariesAsync(ct)).EnumerateArray().Select(l => new Lib(
            l.GetProperty("Name").GetString() ?? "",
            l.TryGetProperty("CollectionType", out var t) ? t.GetString() : null,
            l.TryGetProperty("Locations", out var p) ? p.EnumerateArray().Select(x => x.GetString()).OfType<string>().Select(x => x.TrimEnd('/')).ToList() : [])).ToList();
        Check(home, movies, shows, libs, s);

        if (await StorageApi.TroubleAsync(s, start, ct) is { } trouble)
        {
            throw new InvalidOperationException(trouble);
        }
        foreach (var dir in new[] { home, movies, shows }.Where(d => !Directory.Exists(d)))
        {
            Directory.CreateDirectory(dir);
            s.Ingest.OwnDir(dir);
        }
        foreach (var dir in new[] { movies, shows })
        {
            if (await StorageApi.TroubleAsync(s, dir, ct) is { } no)
            {
                throw new InvalidOperationException(no);
            }
        }
        await ConnectAsync(s, libs, "movies", "Movies", movies, ct);
        await ConnectAsync(s, libs, "tvshows", "Shows", shows, ct);
        AppLog.Info($"server: uploads go to {home}");
        return new UploadHome(home, movies, shows, StorageCheck.MountOf(home, StorageCheck.ReadMounts())?.Target);
    }

    private static void Check(string home, string movies, string shows, List<Lib> libs, ServerContext s)
    {
        foreach (var (lib, path) in libs.SelectMany(l => l.Paths.Select(p => (l, p))))
        {
            if (path == movies && lib.Type != "movies" || path == shows && lib.Type != "tvshows")
            {
                throw new InvalidOperationException($"{path} is already in the {lib.Name} library, which is for something else.");
            }
            if (StorageCheck.Inside(home, path))
            {
                throw new InvalidOperationException($"{home} would be inside {path}, which the {lib.Name} library reads, so everything would show up twice. Pick the folder around it.");
            }
        }
        foreach (var other in s.Ingest.Settings.Watched.Append(s.Server.InboxDir).Append(s.Clips.Settings.Folder).OfType<string>().Select(x => x.TrimEnd('/')))
        {
            if (StorageCheck.Inside(home, other) || StorageCheck.Inside(other, movies) || StorageCheck.Inside(other, shows))
            {
                throw new InvalidOperationException($"{home} overlaps with {other}, which Lightcone uses for something else. Pick another place.");
            }
        }
    }

    private static async Task ConnectAsync(ServerContext s, List<Lib> libs, string type, string name, string path, CancellationToken ct)
    {
        var mine = libs.Where(l => l.Type == type).ToList();
        if (mine.Any(l => l.Paths.Contains(path)))
        {
            return;
        }
        if ((mine.Where(l => l.Name.Contains(name, StringComparison.OrdinalIgnoreCase)).MinBy(l => l.Name.Length) ?? mine.FirstOrDefault()) is { } lib)
        {
            await s.Jellyfin.AddLibraryPathAsync(lib.Name, path, ct);
        }
        else
        {
            await s.Jellyfin.AddLibraryAsync(name, type, [path], ct);
        }
    }

    /// <summary>The folder in here with one of these names, however it is capitalised, else where the first would be.</summary>
    internal static string Child(string dir, params string[] names)
    {
        if (Directory.Exists(dir))
        {
            var have = Directory.EnumerateDirectories(dir).Where(d => !StorageCheck.IsLink(d)).ToList();
            foreach (var n in names)
            {
                if ((have.FirstOrDefault(d => Path.GetFileName(d) == n) ?? have.FirstOrDefault(d => Path.GetFileName(d).Equals(n, StringComparison.OrdinalIgnoreCase))) is { } hit)
                {
                    return hit;
                }
            }
        }
        return Path.Combine(dir, names[0]);
    }
}
