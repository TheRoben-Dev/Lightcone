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

    /// <summary>When GitHub answers again, while this network has used up its questions for the hour.</summary>
    public DateTime? RetryAt { get; private set; }

    /// <summary>The newest versions, kept by server.yml on the rolling release. A release download isn't under the API's limit.</summary>
    private const string VersionsUrl = $"https://github.com/{Repo}/releases/download/server-install/versions.json";

    public async Task<WebRelease?> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            var test = _settings().Channel == "test" || Current.Contains("-test", StringComparison.Ordinal);
            var best = await FromFileAsync(test, ct) ?? await FromApiAsync(test, ct);
            Latest = best;
            CheckedAt = DateTime.UtcNow;
            LastError = null;
            RetryAt = null;
            return best;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            LastError = e is OperationCanceledException ? "GitHub didn't answer in time." : e.Message;
            AppLog.Warn($"server: update check failed: {LastError}{(RetryAt is { } at ? $" It answers again at {at:O}." : "")}");
            return null;
        }
    }

    private async Task<WebRelease?> FromFileAsync(bool test, CancellationToken ct)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            using var doc = JsonDocument.Parse(await _http.GetStringAsync(VersionsUrl, limit.Token));
            var r = doc.RootElement.GetProperty(test ? "test" : "stable");
            var version = r.GetProperty("version").GetString();
            return string.IsNullOrEmpty(version) ? null
                : new WebRelease("server-v" + version, version, version.Contains('-'), r.GetProperty("notes").GetString() ?? "", "compose.yml");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            ct.ThrowIfCancellationRequested();
            AppLog.Warn($"server: couldn't read versions.json, asking GitHub's API instead: {e.Message}");
            return null;
        }
    }

    /// <summary>The way out when the file can't be read: 60 questions an hour for everything on this network.</summary>
    private async Task<WebRelease?> FromApiAsync(bool test, CancellationToken ct)
    {
        if (RetryAt > DateTime.UtcNow)
        {
            throw new HttpRequestException(Limited);
        }
        RetryAt = null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(40));
        // Desktop, web, TV and server releases share the repo's list: read up to 300. It is in no
        // dependable order (test.9 came before test.20), so the version numbers decide.
        WebRelease? best = null;
        for (var page = 1; page <= 3; page++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases?per_page=100&page={page}");
            req.Headers.UserAgent.ParseAdd("lightcone-server");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var res = await _http.SendAsync(req, limit.Token);
            if ((int)res.StatusCode is 403 or 429 && Header(res, "x-ratelimit-remaining") == "0")
            {
                RetryAt = long.TryParse(Header(res, "x-ratelimit-reset"), out var at) ? DateTimeOffset.FromUnixTimeSeconds(at).UtcDateTime : DateTime.UtcNow.AddHours(1);
                throw new HttpRequestException(Limited);
            }
            res.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(limit.Token));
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
                    .FirstOrDefault(n => n == "compose.yml");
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
        return best;
    }

    private const string Limited = "GitHub only answers a number of questions an hour from one network, and yours has used them up.";

    private static string? Header(HttpResponseMessage res, string name) => res.Headers.TryGetValues(name, out var v) ? v.FirstOrDefault() : null;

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
                return Latest == null && LastError != null ? LastError : "Already up to date.";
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

    /// <summary>Checks every 6 hours (an hour after one that failed); installs by itself at the chosen hour when nothing is playing.</summary>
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
            await Task.Delay(LastError != null ? TimeSpan.FromHours(1) : UpdateAvailable && s.AutoUpdate ? TimeSpan.FromMinutes(30) : TimeSpan.FromHours(6), ct);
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
