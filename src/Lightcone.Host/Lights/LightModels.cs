namespace Lightcone.Host.Lights;

/// <summary>How a system is linked: a button on the device, a token typed in, nothing at all, or (macOS) two Shortcuts.</summary>
public enum PairKind
{
    /// <summary>Press (or hold) a button on the bridge / hub / panel, then Lightcone asks for a key.</summary>
    Button,

    /// <summary>The address and a token (Home Assistant's long-lived access token).</summary>
    Token,

    /// <summary>Lights found on the network answer without pairing (LIFX, WiZ, Govee).</summary>
    None,

    /// <summary>Two Apple Shortcuts that dim and raise the lights (macOS).</summary>
    Shortcuts,
}

/// <summary>A bridge, hub, panel or bulb found on the network.</summary>
public sealed record FoundDevice(string Provider, string Address, string Name, string? Id = null);

/// <summary>A room, zone or single light Lightcone can dim (Id is provider specific).</summary>
public sealed record LightTarget(string Id, string Name, string Kind);

/// <summary>
/// One linked system in lights.json: which provider, where it is, its key, and the rooms or
/// lights chosen. <see cref="Extra"/> holds what only one provider needs (a certificate pin).
/// </summary>
public sealed record LightLink
{
    public required string Provider { get; init; }
    public required string Address { get; init; }
    public string Name { get; init; } = "";
    public string? Token { get; init; }
    public List<string> Targets { get; init; } = [];
    public Dictionary<string, string> Extra { get; init; } = new();

    /// <summary>Stable key for this link (provider + address).</summary>
    public string Key => $"{Provider}@{Address}";
}

/// <summary>Everything in lights.json.</summary>
public sealed record LightsConfig
{
    public List<LightLink> Links { get; init; } = [];
}

/// <summary>The button hasn't been pressed yet (or the device isn't in pairing mode): ask again shortly.</summary>
public sealed class PairPendingException(string message) : Exception(message);

/// <summary>A linked system that can't be reached or refused a command; the message is for people.</summary>
public sealed class LightsException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// A smart-home system Lightcone can dim: Hue, Dirigera, LIFX, WiZ, Govee, Nanoleaf, Home
/// Assistant or Apple Shortcuts. Each finds its devices, pairs, lists rooms or lights, and opens a
/// session that remembers each light before dimming so it can be put back exactly.
/// </summary>
public interface ILightProvider
{
    string Id { get; }
    string Name { get; }

    /// <summary>One line for Settings: what it covers and what pairing takes.</summary>
    string Summary { get; }

    PairKind Pairing { get; }

    /// <summary>What to do on the device to pair ("Press the round button on the bridge").</summary>
    string PairHint { get; }

    /// <summary>False where it can't work (Shortcuts outside macOS).</summary>
    bool Available => true;

    Task<IReadOnlyList<FoundDevice>> DiscoverAsync(CancellationToken ct);

    /// <summary>Asks the device for a key: throws <see cref="PairPendingException"/> until its button is pressed.</summary>
    Task<LightLink> PairAsync(FoundDevice device, CancellationToken ct);

    Task<IReadOnlyList<LightTarget>> TargetsAsync(LightLink link, CancellationToken ct);

    ILightSession Open(LightLink link);
}

/// <summary>One dim-and-restore: <see cref="DimAsync"/> remembers each light first, <see cref="RestoreAsync"/> puts them back.</summary>
public interface ILightSession
{
    /// <summary>Fades lights that are on down to <paramref name="level"/> (0 = off, 1 = full), never brighter than they were.</summary>
    Task DimAsync(double level, double seconds, CancellationToken ct);

    /// <summary>Fades every light back to how it was before <see cref="DimAsync"/>.</summary>
    Task RestoreAsync(double seconds, CancellationToken ct);
}

/// <summary>Software fades for systems with no transition of their own (WiZ, Govee).</summary>
public static class Fade
{
    /// <summary>About four steps a second: smooth enough on a bulb, and gentle on the network.</summary>
    public static async Task StepAsync(double from, double to, double seconds, Func<double, Task> set, CancellationToken ct)
    {
        var steps = Math.Clamp((int)Math.Round(seconds * 4), 1, 120);
        for (var i = 1; i <= steps; i++)
        {
            var k = (double)i / steps;
            await set(from + (to - from) * k);
            if (i < steps)
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds / steps), ct);
            }
        }
    }

    /// <summary>The dimmed level for a light that was at <paramref name="was"/>: <paramref name="level"/>, but never brighter than before.</summary>
    public static double Target(double was, double level) => Math.Min(was, Math.Clamp(level, 0, 1));
}
