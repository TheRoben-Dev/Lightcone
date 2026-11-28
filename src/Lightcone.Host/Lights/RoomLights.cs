using System.Text.Json;

namespace Lightcone.Host.Lights;

/// <summary>
/// The room lights for Lights down: every linked system (lights.json), dimmed together when a
/// film starts and put back over the credits or when playback stops. Commands run one after
/// another in the background, a failing system never holds up the others, and failures are
/// reported once through <see cref="Failed"/> (the app shows a toast).
/// </summary>
public sealed class RoomLights
{
    private readonly string? _file;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, ILightSession> _sessions = new();
    private LightsConfig _config;

    public RoomLights(string? file, HttpClient http, IEnumerable<ILightProvider>? providers = null)
    {
        _file = file;
        Providers = providers?.ToList() ??
        [
            new HueProvider(http),
            new DirigeraProvider(),
            new LifxProvider(),
            new WizProvider(),
            new GoveeProvider(),
            new NanoleafProvider(http),
            new HomeAssistantProvider(http),
            new ShortcutsProvider(),
        ];
        _config = Load(file);
    }

    public IReadOnlyList<ILightProvider> Providers { get; }

    public ILightProvider? Provider(string id) => Providers.FirstOrDefault(p => p.Id == id);

    public IReadOnlyList<LightLink> Links => _config.Links;

    /// <summary>Linked systems with at least one room or light chosen.</summary>
    public bool Any => _config.Links.Any(l => l.Targets.Count > 0 && Provider(l.Provider)?.Available == true);

    /// <summary>True between a dim and the restore that follows it.</summary>
    public bool IsDown { get; private set; }

    /// <summary>A system couldn't be reached or refused (a sentence for a toast).</summary>
    public event Action<string>? Failed;

    private static LightsConfig Load(string? file)
    {
        try
        {
            return file != null && File.Exists(file) ? JsonSerializer.Deserialize<LightsConfig>(File.ReadAllText(file)) ?? new() : new();
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            AppLog.Warn($"lights.json unreadable: {e.Message}");
            return new();
        }
    }

    private void Save()
    {
        if (_file == null)
        {
            return;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file + ".tmp", JsonSerializer.Serialize(_config));
            File.Move(_file + ".tmp", _file, overwrite: true);
        }
        catch (IOException e)
        {
            AppLog.Warn($"couldn't save lights.json: {e.Message}");
        }
    }

    /// <summary>Adds a link, or replaces the one with the same provider and address (keeping its rooms unless new ones are given).</summary>
    public LightLink Save(LightLink link)
    {
        var old = _config.Links.FindIndex(l => l.Key == link.Key);
        if (old >= 0 && link.Targets.Count == 0)
        {
            link = link with { Targets = _config.Links[old].Targets };
        }
        var list = _config.Links.ToList();
        if (old >= 0)
        {
            list[old] = link;
        }
        else
        {
            list.Add(link);
        }
        _config = _config with { Links = list };
        Save();
        return link;
    }

    public void Remove(string key)
    {
        _config = _config with { Links = _config.Links.Where(l => l.Key != key).ToList() };
        _sessions.Remove(key);
        Save();
    }

    public LightLink? Link(string key) => _config.Links.FirstOrDefault(l => l.Key == key);

    /// <summary>Dims every linked room to <paramref name="level"/> (0–1) over <paramref name="seconds"/>.</summary>
    public Task DimAsync(double level, double seconds) => Run(true, async (link, session, ct) => await session.DimAsync(level, seconds, ct), seconds);

    /// <summary>Puts every light back to how it was before the dim.</summary>
    public Task RestoreAsync(double seconds) => IsDown ? Run(false, async (link, session, ct) => await session.RestoreAsync(seconds, ct), seconds) : Task.CompletedTask;

    private async Task Run(bool down, Func<LightLink, ILightSession, CancellationToken, Task> step, double seconds)
    {
        await _gate.WaitAsync();
        try
        {
            IsDown = down;
            var errors = new List<string>();
            await Task.WhenAll(_config.Links.Where(l => l.Targets.Count > 0).Select(async link =>
            {
                if (Provider(link.Provider) is not { Available: true } provider)
                {
                    return;
                }
                if (!_sessions.TryGetValue(link.Key, out var session))
                {
                    _sessions[link.Key] = session = provider.Open(link);
                }
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15 + seconds));
                try
                {
                    await step(link, session, cts.Token);
                }
                catch (Exception e) when (e is LightsException or OperationCanceledException or System.Net.Sockets.SocketException or HttpRequestException or FormatException)
                {
                    AppLog.Warn($"lights {link.Key}: {e.Message}");
                    lock (errors)
                    {
                        errors.Add(e is LightsException ? e.Message : $"{provider.Name}: {e.Message}");
                    }
                }
            }));
            if (!down)
            {
                _sessions.Clear();  // next film reads the lights afresh
            }
            if (errors.Count > 0)
            {
                Failed?.Invoke(errors[0]);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Settings' "Test lights": dims one link for a moment, then puts it back. Returns null or what went wrong.</summary>
    public async Task<string?> TestAsync(LightLink link, double level)
    {
        if (Provider(link.Provider) is not { } provider)
        {
            return "Unknown system.";
        }
        if (link.Targets.Count == 0)
        {
            return "Choose a room or light first.";
        }
        var session = provider.Open(link);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await session.DimAsync(level, 1.5, cts.Token);
            await Task.Delay(3000, cts.Token);
            await session.RestoreAsync(1.5, cts.Token);
            return null;
        }
        catch (Exception e) when (e is LightsException or OperationCanceledException or System.Net.Sockets.SocketException or HttpRequestException or FormatException)
        {
            AppLog.Warn($"lights test {link.Key}: {e.Message}");
            return e.Message;
        }
    }
}
