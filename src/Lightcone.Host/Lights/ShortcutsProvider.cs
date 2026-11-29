using System.Diagnostics;

namespace Lightcone.Host.Lights;

/// <summary>
/// HomeKit on macOS, through Apple Shortcuts: Lightcone runs one shortcut to dim and one to bring
/// the lights back (/usr/bin/shortcuts run), so the person's own Home scenes do the work. Apple
/// offers no HomeKit API on Linux or Windows, so there this provider is unavailable and Home
/// Assistant is the way to reach HomeKit devices.
/// </summary>
public sealed class ShortcutsProvider : ILightProvider
{
    public const string ProviderId = "shortcuts";
    public const string Tool = "/usr/bin/shortcuts";
    public string Id => ProviderId;
    public string Name => "Apple Home (Shortcuts)";
    public string Summary => "HomeKit scenes on a Mac: Lightcone runs a shortcut to dim the lights and one to raise them.";
    public PairKind Pairing => PairKind.Shortcuts;
    public string PairHint => "In the Shortcuts app, make two shortcuts that set your Home scenes, e.g. \"Lights down\" and \"Lights up\".";
    public bool Available => OperatingSystem.IsMacOS() && File.Exists(Tool);

    public Task<IReadOnlyList<FoundDevice>> DiscoverAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<FoundDevice>>(Available ? [new FoundDevice(Id, "this-mac", "Shortcuts on this Mac")] : []);

    public Task<LightLink> PairAsync(FoundDevice device, CancellationToken ct) =>
        Task.FromResult(new LightLink { Provider = Id, Address = "this-mac", Name = "Apple Home" });

    /// <summary>Every shortcut on this Mac: the person picks one to dim (Targets[0]) and one to raise (Targets[1]).</summary>
    public async Task<IReadOnlyList<LightTarget>> TargetsAsync(LightLink link, CancellationToken ct)
    {
        var (code, output) = await RunAsync(["list"], ct);
        if (code != 0)
        {
            throw new LightsException("Couldn't list your shortcuts.");
        }
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(n => new LightTarget(n, n, "Shortcut")).ToList();
    }

    public ILightSession Open(LightLink link) => new Session(link);

    private sealed class Session(LightLink link) : ILightSession
    {
        private bool _down;

        public async Task DimAsync(double level, double seconds, CancellationToken ct)
        {
            if (link.Targets.ElementAtOrDefault(0) is { Length: > 0 } name && !_down)
            {
                _down = true;
                await Run(name, ct);
            }
        }

        public async Task RestoreAsync(double seconds, CancellationToken ct)
        {
            if (link.Targets.ElementAtOrDefault(1) is { Length: > 0 } name && _down)
            {
                _down = false;
                await Run(name, ct);
            }
        }

        private static async Task Run(string name, CancellationToken ct)
        {
            var (code, output) = await RunAsync(["run", name], ct);
            AppLog.Info($"shortcuts: ran '{name}' ({code})");
            if (code != 0)
            {
                throw new LightsException($"The shortcut \"{name}\" didn't run: {output.Trim()}");
            }
        }
    }

    private static async Task<(int Code, string Output)> RunAsync(string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(Tool) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }
        try
        {
            using var p = Process.Start(psi) ?? throw new LightsException("Couldn't start Shortcuts.");
            var output = await p.StandardOutput.ReadToEndAsync(ct);
            var err = await p.StandardError.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            return (p.ExitCode, output + err);
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new LightsException("Couldn't start Shortcuts: " + e.Message, e);
        }
    }
}
