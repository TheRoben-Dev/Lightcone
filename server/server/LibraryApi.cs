using Lightcone.Host;
using Lightcone.Host.Library;
using Lightcone.Playback;

namespace Lightcone.Web;

/// <summary>
/// The library features the desktop app has beyond browsing: a person's titles, collections of your
/// own, what plays next (in order, shuffled, or through a collection), Home's row order, seek
/// previews and remembered tracks.
/// </summary>
internal static class LibraryApi
{
    private static MediaLibrary Lib => Cur.Host.Library;

    /// <summary>A list shared with friends, played through like a collection: "shared:…".</summary>
    private const string SharedPrefix = "shared:";
    internal static Func<string, List<MediaItem>> Shared { get; set; } = _ => [];

    public static void Map(WebApplication app)
    {
        // ---- people ----
        app.MapGet("/api/titleswith", async (string source, string key, string? name, CancellationToken ct) =>
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(15));
                var found = await Lib.TitlesWithAsync(new Person(name ?? "", null, Person.Actor, null, source, key), cts.Token);
                return Results.Ok(Cur.Map.Items(found));
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
            {
                return Results.Json(new { error = "The media server didn't answer." }, statusCode: 502);
            }
        });

        // ---- Home rows ----
        app.MapGet("/api/home/sections", () =>
        {
            var rank = MediaLibrary.SectionOrder(Cur.Host.Settings.HomeOrder);
            return Results.Ok(MediaLibrary.HomeSections.Where(s => s.Id != "tickets").OrderBy(s => rank[s.Id])
                .Select(s => new { id = s.Id, name = s.Name, hidden = Cur.Host.Settings.HomeHidden.Contains(s.Id) }));
        });

        // ---- collections made in Lightcone ----
        app.MapGet("/api/mycollections", (string? item) =>
            Results.Ok(Lib.Lists.Collections.Select(c => new { id = c.Id, name = c.Name, count = c.Items.Count, has = item != null && c.Items.Contains(item) })));
        app.MapPost("/api/mycollections", (CollectionBody b) =>
        {
            var name = (b.Name ?? "").Trim();
            if (name.Length is 0 or > 80)
            {
                return Results.Json(new { error = "Give the collection a name." }, statusCode: 400);
            }
            var c = Lib.Lists.CreateCollection(name, b.Item != null && Lib.Find(b.Item) != null ? [b.Item] : null);
            return Results.Ok(new { id = c.Id, name = c.Name });
        });
        app.MapPut("/api/mycollections/{id}", (string id, CollectionBody b) =>
        {
            if (Lib.Lists.Collections.All(c => c.Id != id))
            {
                return Results.NotFound();
            }
            if ((b.Name ?? "").Trim() is { Length: > 0 and <= 80 } name)
            {
                Lib.Lists.RenameCollection(id, name);
            }
            if (b.Item != null && b.On is { } on && Lib.Find(b.Item) is { } item)
            {
                Lib.Lists.SetInCollection(id, item.Id, on);
            }
            return Results.Ok();
        });
        app.MapDelete("/api/mycollections/{id}", (string id) =>
        {
            Lib.Lists.DeleteCollection(id);
            return Results.Ok();
        });

        // ---- what plays next ----
        app.MapPost("/api/next", (NextBody b) =>
        {
            var next = Next(b.After, b.Shuffle, b.List, b.Played ?? []);
            return next == null ? Results.NoContent() : Results.Ok(Cur.Map.Item(next));
        });

        // ---- remembered tracks, speed and delays (per show or movie) ----
        app.MapPost("/api/choice", (ChoiceBody b) =>
        {
            if (Lib.Find(b.Id) is not { } item)
            {
                return Results.NotFound();
            }
            var key = ChoiceKey(item);
            if (b.Audio != null || b.Subtitle != null || b.SubtitlesOff != null || b.AudioTrack != null || b.SubtitleTrack != null)
            {
                Lib.Lists.RememberTracks(key, b.Audio, b.Subtitle, b.SubtitlesOff, b.AudioTrack, b.SubtitleTrack);
            }
            if (b.Speed != null || b.SubDelay != null || b.AudioDelay != null)
            {
                Lib.Lists.RememberPlayback(key, b.Speed, b.SubDelay, b.AudioDelay);
            }
            return Results.Ok();
        });

        // ---- seek previews (Plex index files, Jellyfin trickplay) ----
        app.MapGet("/api/preview", async (string id, double t, CancellationToken ct) =>
        {
            if (Lib.Find(id) is not { } item || Lib.PreviewOf(item) is not { } preview || await preview.FrameAsync(t, ct) is not { } f)
            {
                return Results.NoContent();
            }
            // Every frame of a tile image shares one URL, so the browser fetches each image once.
            var at = preview is TilePreview tp ? tp.Locate(t).Tile * tp.Columns * tp.Rows * tp.Interval : f.At;
            return Results.Ok(new { url = FormattableString.Invariant($"/api/preview/img?id={Uri.EscapeDataString(id)}&t={at:0.###}"), f.X, f.Y, f.Width, f.Height, f.At });
        });
        app.MapGet("/api/preview/img", async (string id, double t, HttpContext ctx) =>
        {
            if (Lib.Find(id) is not { } item || Lib.PreviewOf(item) is not { } preview || await preview.FrameAsync(t + 0.01, ctx.RequestAborted) is not { } f)
            {
                return Results.NotFound();
            }
            ctx.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.File(f.Image, f.Image is [0x89, 0x50, ..] ? "image/png" : f.Image is [0x52, 0x49, ..] ? "image/webp" : "image/jpeg");
        });
    }

    public static string ChoiceKey(MediaItem item) => item.Kind == MediaKind.Episode && item.ParentId is { } show ? show : item.Id;

    /// <summary>What plays after a title: from a shuffle, a collection or festival night, or the show itself.</summary>
    internal static MediaItem? Next(string? after, string? shuffle, string? list, IReadOnlyCollection<string> played) =>
        shuffle != null ? Shuffled(shuffle, after, played)
        : list != null ? InList(list, after)
        : after != null && Lib.Find(after) is { } a ? Lib.NextAfter(a) : null;

    /// <summary>A random episode not played in this shuffle, unwatched ones more often (as on desktop).</summary>
    private static MediaItem? Shuffled(string show, string? after, IReadOnlyCollection<string> played)
    {
        var eps = Lib.Children(show).Where(e => e.Playable && e.Id != after && !played.Contains(e.Id)).ToList();
        if (eps.Count == 0)
        {
            return null;
        }
        var fresh = eps.Where(e => !Lib.IsWatched(e)).ToList();
        var pool = fresh.Count > 0 && Random.Shared.Next(3) > 0 ? fresh : eps;
        return pool[Random.Shared.Next(pool.Count)];
    }

    /// <summary>The title after <paramref name="after"/> in a collection, festival night or Usher's line-up (the first when null).</summary>
    private static MediaItem? InList(string list, string? after)
    {
        var films = (list.StartsWith(SharedPrefix, StringComparison.Ordinal) ? Shared(list[SharedPrefix.Length..]) : list.StartsWith(MediaLibrary.LineupPrefix, StringComparison.Ordinal) ? Lib.LineupItems(list) : Lib.CollectionItems(list)).Where(i => i.Playable).ToList();
        var i = after == null ? -1 : films.FindIndex(f => f.Id == after);
        return after != null && i < 0 ? null : films.ElementAtOrDefault(i + 1);
    }
}

internal sealed record CollectionBody(string? Name = null, string? Item = null, bool? On = null);
internal sealed record NextBody(string? After = null, string? Shuffle = null, string? List = null, List<string>? Played = null);
internal sealed record ChoiceBody(string Id, string? Audio = null, string? Subtitle = null, bool? SubtitlesOff = null, double? Speed = null, double? SubDelay = null, double? AudioDelay = null,
    TrackMark? AudioTrack = null, TrackMark? SubtitleTrack = null);
