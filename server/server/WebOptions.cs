using System.Text.Json;
using Lightcone.Core;

namespace Lightcone.Web;

/// <summary>
/// Where Lightcone Web keeps its state and how it listens. Everything private (Plex and Jellyfin
/// sign-ins, settings, progress, paired devices) lives under <see cref="DataDir"/> on the server.
/// </summary>
public sealed class WebOptions
{
    public required string DataDir { get; init; }
    public int Port { get; init; } = 8650;
    public string Bind { get; init; } = "0.0.0.0";

    /// <summary>The built web app (index.html, assets).</summary>
    public required string WebRoot { get; init; }

    /// <summary>"systemd" (installed by install.sh), "docker" or "dev": decides how updates are applied.</summary>
    public string InstallKind { get; init; } = "dev";

    /// <summary>The install folder that holds versions/ and current (install.sh layout), when there is one.</summary>
    public string? InstallDir { get; init; }

    public string CacheDir => Path.Combine(DataDir, "cache");
    public string LogsDir => Path.Combine(DataDir, "logs");
    public string StreamsDir => Path.Combine(DataDir, "cache", "streams");

    public static WebOptions FromEnvironment()
    {
        Func<string, string?> env = Environment.GetEnvironmentVariable;
        var data = env("LIGHTCONE_DATA");
        if (string.IsNullOrEmpty(data))
        {
            var home = env("HOME") ?? "/tmp";
            data = Path.Combine(home, ".local", "share", "lightcone-web");
        }
        var baseDir = AppContext.BaseDirectory;
        var root = env("LIGHTCONE_WEBROOT");
        if (string.IsNullOrEmpty(root))
        {
            root = Path.Combine(baseDir, "wwwroot");
            if (!Directory.Exists(root))
            {
                // dotnet run from web/server: the Vite build lands in web/app/dist.
                var dev = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "app", "dist"));
                root = Directory.Exists(dev) ? dev : root;
            }
        }
        return new WebOptions
        {
            DataDir = Path.GetFullPath(data),
            Port = int.TryParse(env("LIGHTCONE_PORT"), out var p) ? p : 8650,
            Bind = env("LIGHTCONE_BIND") is { Length: > 0 } b ? b : "0.0.0.0",
            WebRoot = root,
            InstallKind = env("LIGHTCONE_INSTALL") is { Length: > 0 } k ? k : "dev",
            InstallDir = env("LIGHTCONE_INSTALL_DIR") is { Length: > 0 } d ? d : null,
        };
    }

    /// <summary>Lightcone's own folders (settings.json, plex.json, progress...) inside the data dir.</summary>
    public AppPaths AppPaths() => new(name => name switch
    {
        "HOME" => DataDir,
        "XDG_CONFIG_HOME" => Path.Combine(DataDir, "config"),
        "XDG_DATA_HOME" => Path.Combine(DataDir, "data"),
        "XDG_CACHE_HOME" => CacheDir,
        "XDG_RUNTIME_DIR" => Path.Combine(DataDir, "run"),
        _ => null,
    }, "linux");
}

/// <summary>Settings only the web server has (web.json).</summary>
public sealed record WebSettings
{
    /// <summary>"stable" (server-v releases) or "test" (pre-releases too).</summary>
    public string Channel { get; init; } = "stable";

    /// <summary>Install new versions by itself (systemd installs; Docker only reports them).</summary>
    public bool AutoUpdate { get; init; } = true;

    /// <summary>Hour of the day (server's local time) when automatic updates may install.</summary>
    public int UpdateHour { get; init; } = 4;

    public static WebSettings Load(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<WebSettings>(File.ReadAllText(file), Json.Options) ?? new() : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public void Save(string file) => Json.Save(file, this);
}

internal static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static void Save<T>(string file, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
        File.Move(tmp, file, overwrite: true);
    }

    /// <summary>Owner read/write only (accounts and secrets).</summary>
    public static void Private(string file)
    {
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
