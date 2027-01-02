using System.Text.Json;
using System.Text.Json.Nodes;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>A place film details and pictures come from, for one library. The first one that is on goes first.</summary>
public sealed record DetailSource(string Name, bool On);

/// <summary>What can be set per library. What is left out stays as it is.</summary>
/// <param name="Previews">Pictures above the seek bar.</param>
/// <param name="Watch">New files are noticed by themselves.</param>
/// <param name="Group">Films of a series get a collection by themselves.</param>
/// <param name="RefreshDays">Get details again after so many days; 0 for never.</param>
/// <param name="FilePictures">Pictures out of the video itself, when nothing else has one.</param>
public sealed record LibraryOptionsBody(bool? Previews, bool? Watch, bool? Group, int? RefreshDays, bool? FilePictures, List<DetailSource>? Sources);

/// <summary>Jellyfin's transcoding settings that matter here. What is left out stays as it is.</summary>
public sealed record TranscodingBody(bool? ToneMapping, string? ToneMethod, List<string>? Decode, bool? Encode, int? Threads, bool? Throttle, bool? Tidy);

/// <summary>Settings of the media server itself: per library, and for converting video.</summary>
public static class ControlsApi
{
    internal static readonly string[] ToneMethods = ["bt2390", "hable", "reinhard", "mobius"];

    /// <summary>What a graphics chip can be told to decode, as Jellyfin names it. The 10-bit kinds are switches of their own there.</summary>
    internal static readonly string[] Codecs = ["h264", "hevc", "hevc10", "vp9", "vp910", "av1", "mpeg2video", "vc1", "vp8"];

    private static readonly Dictionary<string, string> TenBit = new() { ["hevc10"] = "EnableDecodingColorDepth10Hevc", ["vp910"] = "EnableDecodingColorDepth10Vp9" };

    private static IResult Error(string text, int status = 400) => Results.Json(new { error = text }, statusCode: status);

    private static string Who(HttpContext ctx) => ((Account)ctx.Items["account"]!).Username;

    public static void Map(WebApplication app, ServerContext s)
    {
        app.MapGet("/api/admin/libraries/{name}/options", async (string name, CancellationToken ct) =>
            await s.Jellyfin.LibraryOptionsAsync(name, ct) is { } l ? Results.Ok(Read(l.Type, l.Options, await s.Jellyfin.LibrarySourcesAsync(l.Type, ct))) : Error("That library isn’t there any more.", 404));

        app.MapPut("/api/admin/libraries/{name}/options", async (HttpContext ctx, string name, LibraryOptionsBody b, CancellationToken ct) =>
        {
            if (b.RefreshDays is < 0 or > 365)
            {
                return Error("Pick how often to get the details again.");
            }
            if (await s.Jellyfin.LibraryOptionsAsync(name, ct) is not { } l)
            {
                return Error("That library isn’t there any more.", 404);
            }
            var sources = await s.Jellyfin.LibrarySourcesAsync(l.Type, ct);
            Apply(l.Options, b, sources);
            await s.Jellyfin.SetLibraryOptionsAsync(l.Id, l.Options, ct);
            AppLog.Info($"server: {Who(ctx)} changed the options of the library {name}");
            return Results.Ok(Read(l.Type, l.Options, sources));
        });

        app.MapGet("/api/admin/transcoding", async (CancellationToken ct) => Results.Ok(Transcoding(await s.Jellyfin.EncodingAsync(ct))));

        app.MapPut("/api/admin/transcoding", async (HttpContext ctx, TranscodingBody b, CancellationToken ct) =>
        {
            if (Changes(b) is not { } changes)
            {
                return Error("That can’t be set.");
            }
            await s.Jellyfin.SetEncodingAsync(changes, ct);
            AppLog.Info($"server: {Who(ctx)} changed the transcoding settings");
            return Results.Ok(Transcoding(await s.Jellyfin.EncodingAsync(ct)));
        });
    }

    // ---------------------------------------------------------------- libraries

    private static bool Is(JsonObject o, string name) => o[name] is JsonValue v && v.TryGetValue<bool>(out var on) && on;

    private static List<string> Names(JsonNode? list) => (list as JsonArray)?.Select(x => x?.GetValue<string>()).OfType<string>().ToList() ?? [];

    private static List<string> Names(JsonElement type, string what) => type.GetProperty(what).EnumerateArray().Select(x => x.GetProperty("Name").GetString()!).ToList();

    private static JsonObject? Of(JsonObject options, string type) => (options["TypeOptions"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(t => t["Type"]?.GetValue<string>() == type);

    /// <summary>A library that was never changed has no list of its own: then everything that is on by default is.</summary>
    private static List<string> On(JsonObject options, JsonElement type, string what) =>
        Of(options, type.GetProperty("Type").GetString()!) is { } own ? Names(own[what])
        : type.GetProperty(what).EnumerateArray().Where(x => x.GetProperty("DefaultEnabled").GetBoolean()).Select(x => x.GetProperty("Name").GetString()!).ToList();

    /// <summary>The ones that look a title up. What only makes pictures takes them out of the file.</summary>
    private static List<string> Online(JsonElement sources) => sources.EnumerateArray().SelectMany(t => Names(t, "MetadataFetchers")).Distinct().ToList();

    internal static object Read(string type, JsonObject options, JsonElement sources)
    {
        var types = sources.EnumerateArray().ToList();
        var online = Online(sources);
        var on = types.SelectMany(t => On(options, t, "MetadataFetchers").Concat(On(options, t, "ImageFetchers"))).ToHashSet();
        var order = types.Select(t => Of(options, t.GetProperty("Type").GetString()!)).OfType<JsonObject>().SelectMany(t => Names(t["MetadataFetcherOrder"])).Distinct().ToList();
        return new
        {
            previews = Is(options, "EnableTrickplayImageExtraction"),
            watch = Is(options, "EnableRealtimeMonitor"),
            group = type == "movies" ? Is(options, "AutomaticallyAddToCollection") : (bool?)null,
            refreshDays = options["AutomaticRefreshIntervalDays"]?.GetValue<int>() ?? 0,
            filePictures = types.SelectMany(t => Names(t, "ImageFetchers")).Any(n => !online.Contains(n) && on.Contains(n)),
            sources = online.OrderBy(n => order.IndexOf(n) is >= 0 and var i ? i : order.Count).Select(n => new DetailSource(n, on.Contains(n))).ToList(),
        };
    }

    internal static void Apply(JsonObject options, LibraryOptionsBody b, JsonElement sources)
    {
        if (b.Previews is { } previews)
        {
            options["EnableTrickplayImageExtraction"] = previews;
        }
        if (b.Watch is { } watch)
        {
            options["EnableRealtimeMonitor"] = watch;
        }
        if (b.Group is { } group)
        {
            options["AutomaticallyAddToCollection"] = group;
        }
        if (b.RefreshDays is { } days)
        {
            options["AutomaticRefreshIntervalDays"] = days;
        }
        if (b.Sources == null && b.FilePictures == null)
        {
            return;
        }
        var online = Online(sources);
        var types = new JsonArray();
        foreach (var t in sources.EnumerateArray())
        {
            var name = t.GetProperty("Type").GetString()!;
            var own = Of(options, name)?.DeepClone().AsObject() ?? new JsonObject { ["Type"] = name, ["ImageOptions"] = new JsonArray() };
            foreach (var what in new[] { "Metadata", "Image" })
            {
                var all = Names(t, what + "Fetchers");
                var on = On(options, t, what + "Fetchers");
                var asked = b.Sources?.Select(x => x.Name).ToList() ?? [];
                var had = Names(own[what + "FetcherOrder"]);
                // The order asked for, then the one it had; what comes out of the file always goes last.
                var order = all.OrderBy(n => online.Contains(n) ? 0 : 1)
                    .ThenBy(n => asked.IndexOf(n) is >= 0 and var i ? i : asked.Count)
                    .ThenBy(n => had.IndexOf(n) is >= 0 and var i ? i : had.Count).ToList();
                bool Wanted(string n) => online.Contains(n) ? b.Sources?.FirstOrDefault(x => x.Name == n)?.On ?? on.Contains(n) : b.FilePictures ?? on.Contains(n);
                own[what + "Fetchers"] = Array(order.Where(Wanted));
                own[what + "FetcherOrder"] = Array(order);
            }
            types.Add(own);
        }
        options["TypeOptions"] = types;
    }

    private static JsonArray Array(IEnumerable<string> names) => new(names.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray());

    // ---------------------------------------------------------------- transcoding

    internal static object Transcoding(JsonElement e)
    {
        bool Is(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        var codecs = e.TryGetProperty("HardwareDecodingCodecs", out var list) ? list.EnumerateArray().Select(x => x.GetString()).ToList() : [];
        return new
        {
            hardware = e.GetProperty("HardwareAccelerationType").GetString() is { } hw && hw != "none",
            toneMapping = Is("EnableTonemapping"),
            toneMethod = e.GetProperty("TonemappingAlgorithm").GetString(),
            decode = Codecs.Where(c => TenBit.TryGetValue(c, out var own) ? Is(own) : codecs.Contains(c)).ToList(),
            encode = Is("EnableHardwareEncoding"),
            threads = e.GetProperty("EncodingThreadCount").GetInt32() is > 0 and var n ? n : 0,
            throttle = Is("EnableThrottling"),
            tidy = Is("EnableSegmentDeletion"),
        };
    }

    /// <summary>The same in Jellyfin's words, or null when something isn't known.</summary>
    internal static Dictionary<string, JsonNode?>? Changes(TranscodingBody b)
    {
        if (b.ToneMethod != null && !ToneMethods.Contains(b.ToneMethod) || b.Threads is < 0 or > 64 || b.Decode?.Any(c => !Codecs.Contains(c)) == true)
        {
            return null;
        }
        var all = new Dictionary<string, JsonNode?>();
        void Set(string name, JsonNode? value)
        {
            if (value != null)
            {
                all[name] = value;
            }
        }
        Set("EnableTonemapping", b.ToneMapping);
        Set("TonemappingAlgorithm", b.ToneMethod);
        Set("EnableHardwareEncoding", b.Encode);
        Set("EncodingThreadCount", b.Threads is { } n ? n == 0 ? -1 : n : null);
        Set("EnableThrottling", b.Throttle);
        Set("EnableSegmentDeletion", b.Tidy);
        if (b.Decode is { } decode)
        {
            Set("HardwareDecodingCodecs", Array(Codecs.Where(c => !TenBit.ContainsKey(c) && decode.Contains(c))));
            foreach (var (codec, own) in TenBit)
            {
                Set(own, decode.Contains(codec));
            }
        }
        return all;
    }
}
