using Lightcone.Host;
using Lightcone.Host.Cinema;
using Lightcone.Host.Library;

namespace Lightcone.App.Playback;

/// <summary>
/// The pre-show, like a real cinema: before a movie that starts from the top, a few trailers of
/// unwatched films from the library (same genre first, from the servers' trailer extras), then a
/// "Feature presentation" card, then the film with its projector intro. A skips a trailer, Start
/// (or Skip pre-show) skips them all, B stops. Trailers keep no progress or history.
/// </summary>
public static class PreShow
{
    private static readonly Queue<MediaItem> Trailers = new();
    private static int _ask;

    /// <summary>The film the pre-show leads to (null = no pre-show running).</summary>
    public static MediaItem? Feature { get; private set; }

    public static bool Active => Feature != null;

    /// <summary>Seconds left on the Feature presentation card (0 = not showing).</summary>
    public static double CardLeft { get; private set; }

    public static int TrailersLeft => Trailers.Count;

    private static AppHost Host => Main.Instance.Host!;
    private static PlayerService Svc => PlayerService.Instance;

    /// <summary>Tests: trailers to use instead of asking the servers.</summary>
    public static IReadOnlyList<MediaItem>? Override { get; set; }

    /// <summary>Finds trailers (a few seconds at most), then plays the first; with none it plays the film.</summary>
    public static async void Start(MediaItem feature, bool fromStart)
    {
        var ask = ++_ask;
        Feature = feature;
        Trailers.Clear();
        CardLeft = 0;
        var want = Math.Clamp(Host.Settings.PreShowTrailers, 1, 3);
        Main.Instance.Toast("Getting the pre-show ready…");
        IReadOnlyList<MediaItem> found;
        try
        {
            found = Override ?? await FindAsync(feature, want);
        }
        catch (Exception e)
        {
            AppLog.Warn($"pre-show: {e.Message}");
            found = [];
        }
        if (ask != _ask || Feature != feature)
        {
            return;  // something else started meanwhile
        }
        foreach (var t in found.Take(want))
        {
            Trailers.Enqueue(t);
        }
        AppLog.Info($"pre-show for {feature.Id}: {Trailers.Count} trailers");
        if (Trailers.Count == 0)
        {
            Feature = null;
            Svc.Play(feature, fromStart);
            Main.Instance.ShowPlayer();
            return;
        }
        Svc.Play(Trailers.Dequeue(), fromStart: true);
        Main.Instance.ShowPlayer();
    }

    private static async Task<IReadOnlyList<MediaItem>> FindAsync(MediaItem feature, int want)
    {
        var lib = Host.Library;
        var candidates = CinemaLogic.PreShowCandidates(lib, feature, new Random());
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var tasks = candidates.Select(async c =>
        {
            try
            {
                var d = await lib.DetailsAsync(c, cts.Token);
                return d?.Extras.FirstOrDefault(e => e.IsTrailer && e.PlayUrl != null) is { } t ? Item(c, t) : null;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
            {
                return null;
            }
        }).ToList();
        var results = await Task.WhenAll(tasks);
        return results.OfType<MediaItem>().Take(want).ToList();
    }

    /// <summary>A trailer as something the player can play (an extra: no progress, no history).</summary>
    public static MediaItem Item(MediaItem film, Extra trailer) => new()
    {
        Id = $"extra:{film.Id}:{trailer.Title}",
        Title = film.Title,
        Subtitle = $"Coming soon  ·  {trailer.Title}",
        Kind = MediaKind.Movie,
        Duration = trailer.Duration,
        PosterUrl = trailer.ThumbUrl ?? film.PosterUrl,
        PlayUrl = trailer.PlayUrl,
        SourceId = PlayerService.ExtraSource,
        SourceName = film.SourceName,
        Year = film.Year,
    };

    /// <summary>A trailer ended or was skipped: the next one, or the card, or the film.</summary>
    public static void Next()
    {
        if (Feature == null)
        {
            return;
        }
        if (Trailers.Count > 0)
        {
            Svc.Play(Trailers.Dequeue(), fromStart: true);
            return;
        }
        if (Host.Settings.FeatureCard && CardLeft <= 0)
        {
            CardLeft = 4;
            Svc.Pause(true);
            return;
        }
        Begin();
    }

    /// <summary>Start / Skip pre-show: straight to the card (or the film).</summary>
    public static void SkipAll()
    {
        Trailers.Clear();
        Next();
    }

    /// <summary>The card's time ran out (or A on it): the feature.</summary>
    public static void Begin()
    {
        if (Feature is not { } f)
        {
            return;
        }
        CardLeft = 0;
        Feature = null;
        Svc.Play(f, fromStart: true);
    }

    public static void Tick(double delta)
    {
        if (CardLeft > 0)
        {
            CardLeft -= delta;
            if (CardLeft <= 0)
            {
                Begin();
            }
        }
    }

    /// <summary>B or Stop: no pre-show any more.</summary>
    public static void Cancel()
    {
        _ask++;
        Feature = null;
        CardLeft = 0;
        Trailers.Clear();
    }
}
