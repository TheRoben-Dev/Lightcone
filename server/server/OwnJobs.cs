namespace Lightcone.Web;

/// <summary>Something Lightcone itself does in the background, for the page that lists it next to Jellyfin's tasks.</summary>
/// <param name="State">"working", "waiting" (someone is watching, mostly), "idle" or "off".</param>
/// <param name="Detail">What it is at, or how far it got.</param>
/// <param name="Progress">0 to 100.</param>
/// <param name="Enabled">Whether it runs by itself; null when there is no such choice.</param>
/// <param name="Link">The settings page with more about it.</param>
/// <param name="Switch">Turns it on or off.</param>
/// <param name="Run">Has it look again now.</param>
public sealed record OwnJob(string Id, string Name, string About, string State, string? Detail = null, double? Progress = null, bool? Enabled = null, string? Link = null,
    Action<bool>? Switch = null, Action? Run = null);

public static class OwnJobs
{
    /// <summary>All of them, as they are now.</summary>
    public static IReadOnlyList<OwnJob> Of(ServerContext s) => [CheckUp(s), Intros(s), Shrinking(s), Moving(s)];

    private static OwnJob CheckUp(ServerContext s)
    {
        var c = s.CheckUp;
        var total = c.Files?.Count ?? 0;
        var seen = c.Files?.Count(f => c.Of(f) != null) ?? 0;
        var open = c.Now != null || c.Asks.Any(a => a.State is "queued" or "checking");
        var left = c.Files == null || seen < total;
        return new OwnJob("checkup", "Library check-up", "Looks for files that won’t play, a few seconds of each, while nobody is watching.",
            c.Waiting != null && (open || left) ? "waiting" : c.Now != null ? "working" : !c.Enabled ? "off" : "idle",
            c.Files == null ? null : $"{seen} of {total} files checked", total > 0 && seen < total ? 100.0 * seen / total : null,
            c.Enabled, "/settings/checkup", on => c.Set(on, null), c.Look);
    }

    private static OwnJob Intros(ServerContext s)
    {
        var c = s.Intros;
        var total = c.Files?.Count ?? 0;
        var seen = c.Files?.Count(f => c.Of(f) != null) ?? 0;
        return new OwnJob("intros", "Intros and credits", "Listens to new episodes for the title song and the end credits, so they can be skipped.",
            c.Waiting ? "waiting" : c.Now != null ? "working" : !c.Enabled ? "off" : "idle",
            c.Files == null ? null : $"{seen} of {total} episodes done", total > 0 && seen < total ? 100.0 * seen / total : null,
            c.Enabled, "/settings/intros", c.Set, () => c.Look());
    }

    private static OwnJob Shrinking(ServerContext s)
    {
        var open = s.Shrinker.Jobs.Count(j => j.Open);
        return new OwnJob("shrink", "Shrinking", "Makes the titles you picked under Free up space smaller.",
            open == 0 ? "idle" : s.Shrinker.Paused ? "off" : s.Shrinker.SteppedAside ? "waiting" : "working",
            open == 0 ? null : s.Shrinker.Paused ? $"Paused, {Count(open, "file")} to go" : $"{Count(open, "file")} to go",
            open > 0 && s.Shrinker.Current is { } now ? now.Progress * 100 : null, null, "/settings/space");
    }

    private static OwnJob Moving(ServerContext s)
    {
        var open = s.Mover.Jobs.Where(j => j.Open).ToList();
        var now = s.Mover.Current;
        var job = now is { } n ? open.FirstOrDefault(j => j.Id == n.Id) : null;
        return new OwnJob("move", "Moving", "Moves titles and files to another disk or the NAS.",
            open.Count == 0 ? "idle" : s.Mover.SteppedAside ? "waiting" : "working",
            open.Count == 0 ? null : job == null ? $"{open.Count} to go" : open.Count > 1 ? $"{job.Title}, {open.Count - 1} more after it" : job.Title,
            job is { Size: > 0 } && now is { } at ? Math.Min(100, 100.0 * at.Done / job.Size) : null, null, "/settings/files");
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";
}
