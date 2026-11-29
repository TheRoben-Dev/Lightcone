using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Lightcone.Host;

namespace Lightcone.Web;

public sealed record WebRelease(string Tag, string Version, bool Test, string Notes, string? Asset);

/// <summary>
/// Updates for Lightcone Server: releases tagged server-v&lt;version&gt; on the Lightcone repo (the
/// desktop app's updater only reads v&lt;version&gt; tags, so the two never cross). The install's host
/// helper (lightcone-host) pulls the new images and restarts the stack.
/// </summary>
public sealed class WebUpdater
{
    public const string Repo = "TheRoben-Dev/Lightcone";
    private readonly HttpClient _http;
    private readonly WebOptions _opts;
    private readonly Func<WebSettings> _settings;

    public WebUpdater(HttpClient http, WebOptions opts, Func<WebSettings> settings)
    {
        _http = http;
        _opts = opts;
        _settings = settings;
        Current = (Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.1.0").Split('+')[0];
    }

    public string Current { get; }
    public WebRelease? Latest { get; private set; }
    public DateTime? CheckedAt { get; private set; }
    public string? LastError { get; private set; }

    public bool UpdateAvailable => Latest != null && Compare(Latest.Version, Current) > 0;

    /// <summary>Whether this install can replace itself (install.sh layout) or needs `docker compose pull`.</summary>
    public bool CanSelfUpdate => External != null || _opts.InstallKind == "systemd" && _opts.InstallDir != null && File.Exists(Path.Combine(_opts.InstallDir, "update.sh"));

    /// <summary>Installs a version another way (the host helper on Docker installs); returns an error or null.</summary>
    public Func<string, string, Task<string?>>? External { get; set; }

    public async Task<WebRelease?> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            // Desktop, web, TV and server releases share the repo's list: read up to 300, newest first.
            var test = _settings().Channel == "test" || Current.Contains("-test", StringComparison.Ordinal);
            WebRelease? best = null;
            for (var page = 1; page <= 3; page++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases?per_page=100&page={page}");
                req.Headers.UserAgent.ParseAdd("lightcone-server");
                req.Headers.Accept.ParseAdd("application/vnd.github+json");
                using var res = await _http.SendAsync(req, ct);
                res.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                var count = 0;
                foreach (var r in doc.RootElement.EnumerateArray())
                {
                    count++;
                    var tag = r.GetProperty("tag_name").GetString() ?? "";
                    if (!tag.StartsWith("server-v", StringComparison.Ordinal) || r.GetProperty("draft").GetBoolean())
                    {
                        continue;
                    }
                    var pre = r.GetProperty("prerelease").GetBoolean();
                    if (pre && !test)
                    {
                        continue;
                    }
                    var asset = r.GetProperty("assets").EnumerateArray()
                        .Select(a => a.GetProperty("name").GetString())
                        .FirstOrDefault(n => n != null && n == "compose.yml");
                    var rel = new WebRelease(tag, tag["server-v".Length..], pre, r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "", asset);
                    if (best == null || Compare(rel.Version, best.Version) > 0)
                    {
                        best = rel;
                    }
                }
                if (best != null || count < 100)
                {
                    break;
                }
            }
            Latest = best;
            CheckedAt = DateTime.UtcNow;
            LastError = null;
            return best;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
        {
            LastError = e.Message;
            AppLog.Warn($"server: update check failed: {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// Runs update.sh (download, verify, swap the current link), then exits so systemd starts the new
    /// version. Returns an error message, or null when the restart is on its way.
    /// </summary>
    public async Task<string?> ApplyAsync()
    {
        if (External != null)
        {
            if (Latest == null)
            {
                await CheckAsync();
            }
            if (!UpdateAvailable)
            {
                return "Already up to date.";
            }
            return await External(Latest!.Version, _settings().Channel);
        }
        if (!CanSelfUpdate)
        {
            return _opts.InstallKind == "docker"
                ? "Docker install: run `docker compose pull && docker compose up -d` (or update the stack in Portainer)."
                : "This copy wasn't installed with install.sh, so it can't update itself.";
        }
        var psi = new ProcessStartInfo("bash") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add(Path.Combine(_opts.InstallDir!, "update.sh"));
        psi.ArgumentList.Add("--no-restart");
        psi.ArgumentList.Add("--channel");
        psi.ArgumentList.Add(_settings().Channel);
        using var p = Process.Start(psi)!;
        var output = await p.StandardOutput.ReadToEndAsync() + await p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        AppLog.Info($"server: update.sh: {output.Trim()}");
        if (p.ExitCode == 3)
        {
            return "Already up to date.";
        }
        if (p.ExitCode != 0)
        {
            return "The update failed: " + output.Trim().Split('\n').LastOrDefault();
        }
        _ = Task.Run(async () =>
        {
            await Task.Delay(800);
            AppLog.Info("server: restarting into the new version");
            Environment.Exit(0);  // systemd (Restart=always) starts the new version
        });
        return null;
    }

    /// <summary>Checks every 6 hours; installs by itself at the chosen hour when nothing is playing.</summary>
    public async Task LoopAsync(Func<bool> busy, CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), ct);
        while (!ct.IsCancellationRequested)
        {
            await CheckAsync(ct);
            var s = _settings();
            if (UpdateAvailable && s.AutoUpdate && CanSelfUpdate && DateTime.Now.Hour == s.UpdateHour && !busy())
            {
                AppLog.Info($"server: installing {Latest!.Version} automatically");
                await ApplyAsync();
            }
            await Task.Delay(UpdateAvailable && s.AutoUpdate ? TimeSpan.FromMinutes(30) : TimeSpan.FromHours(6), ct);
        }
    }

    /// <summary>Compares "0.1.0", "0.1.0-test.12": higher numbers win; a release beats its own test builds.</summary>
    public static int Compare(string a, string b)
    {
        static (Version V, int Test) Parse(string s)
        {
            var parts = s.Split("-test.");
            var v = Version.TryParse(parts[0], out var x) ? x : new Version(0, 0);
            var t = parts.Length > 1 && int.TryParse(parts[1], out var n) ? n : int.MaxValue;
            return (v, t);
        }
        var (va, ta) = Parse(a);
        var (vb, tb) = Parse(b);
        var c = va.CompareTo(vb);
        return c != 0 ? c : ta.CompareTo(tb);
    }
}
