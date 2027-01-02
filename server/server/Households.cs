using System.Collections.Concurrent;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>
/// One account's Lightcone: its own AppHost (settings, watchlist, stubs, history, progress), signed
/// in to the server's Jellyfin as that account's Jellyfin user, plus its stream sessions and cinema
/// (room lights) state. Everything the Lightcone Web endpoints did for one person, per person.
/// </summary>
public sealed class Household : IDisposable
{
    public required Account Account { get; set; }
    public required AppHost Host { get; init; }
    public required Mapper Map { get; init; }
    public required Streams Streams { get; init; }
    public required Cinema Cinema { get; init; }
    public required WebOptions Options { get; init; }
    /// <summary>Trailers and extras this account has seen listed (never another account's).</summary>
    public required Extras Extras { get; init; }
    /// <summary>Screens found by Play on…, by the key the page got.</summary>
    public ConcurrentDictionary<string, Lightcone.Host.Library.CastTarget> CastTargets { get; } = new();
    public Timer? Refresh { get; set; }

    public void Dispose()
    {
        Refresh?.Dispose();
        Streams.Dispose();
    }
}

/// <summary>The household of the request being served (set by the auth middleware).</summary>
public static class Cur
{
    private static readonly AsyncLocal<Household?> Current = new();

    public static Household? Value
    {
        get => Current.Value;
        set => Current.Value = value;
    }

    public static Household H => Current.Value ?? throw new InvalidOperationException("No account for this request.");
    public static AppHost Host => H.Host;
    public static Mapper Map => H.Map;
    public static Streams Streams => H.Streams;
    public static Cinema Cinema => H.Cinema;
    public static Account Account => H.Account;
}

public sealed class Households
{
    private readonly WebOptions _base;
    private readonly Images _images;
    private readonly HttpClient _http;
    private readonly JellyfinAdmin _jellyfin;
    private readonly ConcurrentDictionary<string, Household> _all = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _signIn = new();

    public Households(WebOptions baseOptions, Images images, HttpClient http, JellyfinAdmin jellyfin)
    {
        _base = baseOptions;
        _images = images;
        _http = http;
        _jellyfin = jellyfin;
    }

    public IEnumerable<Household> Loaded => _all.Values;

    /// <summary>Called for each library as it's opened (Anime sorts its titles out).</summary>
    public Action<Lightcone.Host.Library.MediaLibrary>? Opened { get; set; }

    /// <summary>Called for each account once all of it is there (intros and credits join its library).</summary>
    public Action<Household>? Made { get; set; }

    /// <summary>Jellyfin's new id for a title that was moved, by its old one.</summary>
    public Func<string, string?>? Moved { get; set; }

    public Household Get(Account account)
    {
        var h = _all.GetOrAdd(account.Id, _ => Create(account));
        h.Account = account;
        return h;
    }

    private Household Create(Account account)
    {
        var dir = Path.Combine(_base.DataDir, "users", account.Id);
        Directory.CreateDirectory(dir);
        var opts = new WebOptions
        {
            DataDir = dir,
            Port = _base.Port,
            Bind = _base.Bind,
            WebRoot = _base.WebRoot,
            InstallKind = _base.InstallKind,
            InstallDir = _base.InstallDir,
        };
        var paths = opts.AppPaths();
        var fresh = !File.Exists(paths.SettingsFile);
        var host = new AppHost(paths, _http);
        if (fresh)
        {
            // A server account starts on the server's library, not the desktop app's sample one.
            host.SaveSettings(host.Settings with { DemoLibrary = false });
            host.ApplyDemo(false);
        }
        if (host.Settings.MusicTab)
        {
            // Lightcone Server is for films and shows: music in the media server never shows here.
            host.SaveSettings(host.Settings with { MusicTab = false });
        }
        host.Library.Moved = id => id.LastIndexOf(':') is var at and > 0 && Moved?.Invoke(id[(at + 1)..]) is { } now ? id[..(at + 1)] + now : null;
        Opened?.Invoke(host.Library);
        var extras = new Extras();
        Household? h = null;
        h = new Household
        {
            Account = account,
            Host = host,
            Map = new Mapper(host, _images),
            Extras = extras,
            Streams = new Streams(host, opts, _http) { Fallback = extras.Find, Limit = () => h?.Account.MaxQuality },
            Cinema = new Cinema(host),
            Options = opts,
        };
        Made?.Invoke(h);
        h.Refresh = new Timer(_ =>
        {
            _ = host.Jellyfin.RefreshAllAsync();
            _ = host.Plex.RefreshAllAsync();
        }, null, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(15));
        _ = Task.Run(async () =>
        {
            await EnsureSignedInAsync(h, CancellationToken.None);
            await host.Plex.RefreshAllAsync();
        });
        AppLog.Info($"server: loaded {account.Username}'s Lightcone");
        return h;
    }

    /// <summary>Makes sure the account's Lightcone is signed in to the server's Jellyfin (as its own user).</summary>
    public async Task EnsureSignedInAsync(Household h, CancellationToken ct)
    {
        if (!_jellyfin.Ready || h.Account.JellyfinUserId.Length == 0)
        {
            return;
        }
        var gate = _signIn.GetOrAdd(h.Account.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var existing = h.Host.Jellyfin.Sources.FirstOrDefault(s => s.Entry.ServerId == _jellyfin.ServerId);
            if (existing != null && existing.Entry.Url == _jellyfin.Url && existing.Entry.UserId == h.Account.JellyfinUserId)
            {
                await existing.RefreshAsync(ct);
                return;
            }
            var info = await h.Host.Jellyfin.Client.PublicInfoAsync(_jellyfin.Url, ct);
            var login = await h.Host.Jellyfin.Client.AuthenticateAsync(_jellyfin.Url, h.Account.Username, h.Account.JellyfinPassword, ct);
            await h.Host.Jellyfin.AddServerAsync(info with { Name = "Lightcone Server" }, login, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            AppLog.Warn($"server: signing {h.Account.Username} in to Jellyfin failed: {e.Message}");
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Signs every loaded account in (after Jellyfin came up).</summary>
    public Task EnsureAllSignedInAsync() => Task.WhenAll(_all.Values.Select(h => EnsureSignedInAsync(h, CancellationToken.None)));

    /// <summary>Titles have other ids now: everything kept per person gets them, also for people whose Lightcone isn't open.</summary>
    public async Task RenameAsync(IReadOnlyDictionary<string, string> ids)
    {
        var source = Lightcone.Host.Jellyfin.JellyfinSource.SourceIdFor(_jellyfin.ServerId ?? "") + ":";
        var users = Path.Combine(_base.DataDir, "users");
        foreach (var dir in Directory.Exists(users) ? Directory.GetDirectories(users) : [])
        {
            try
            {
                var subtitles = new SubtitleStore(Path.Combine(dir, "subtitles"));
                foreach (var (was, now) in ids)
                {
                    subtitles.Rename(source + was, source + now);
                }
                if (_all.TryGetValue(Path.GetFileName(dir), out var h))
                {
                    h.Host.Library.Progress.Rename(ids);
                    h.Host.Library.Lists.Rename(ids);
                    h.Host.Library.History.Rename(ids);
                    h.Host.Tickets.Rename(ids);
                    continue;
                }
                foreach (var file in Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories))
                {
                    var text = await File.ReadAllTextAsync(file);
                    if (Lightcone.Host.Library.Renamed.Text(text, ids) is var next && next != text)
                    {
                        await File.WriteAllTextAsync(file + ".tmp", next);
                        if (!OperatingSystem.IsWindows())
                        {
                            File.SetUnixFileMode(file + ".tmp", File.GetUnixFileMode(file));
                        }
                        File.Move(file + ".tmp", file, overwrite: true);
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                AppLog.Warn($"server: new ids in {dir}: {e.Message}");
            }
        }
    }

    /// <summary>Picks up library changes right away (after a scan or a file was filed).</summary>
    public void RefreshAll()
    {
        foreach (var h in _all.Values)
        {
            _ = h.Host.Jellyfin.RefreshAllAsync();
        }
    }

    /// <summary>The same, and waits for it.</summary>
    public Task RefreshedAsync() => Task.WhenAll(_all.Values.Select(h => h.Host.Jellyfin.RefreshAllAsync()));

    public void Remove(string accountId)
    {
        if (_all.TryRemove(accountId, out var h))
        {
            h.Dispose();
        }
        var dir = Path.Combine(_base.DataDir, "users", accountId);
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
        catch (IOException e)
        {
            AppLog.Warn($"server: couldn't delete {dir}: {e.Message}");
        }
    }
}
