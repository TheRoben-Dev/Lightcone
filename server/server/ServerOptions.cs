using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lightcone.Web;

/// <summary>How this Lightcone Server install is laid out (set by the installer's compose file).</summary>
public sealed class ServerOptions
{
    /// <summary>Jellyfin as the companion reaches it.</summary>
    public string JellyfinUrl { get; init; } = "http://jellyfin:8096";

    /// <summary>"qsv", "vaapi", "nvenc" or "none": what the installer's test encode found.</summary>
    public string HwAccel { get; init; } = "none";

    /// <summary>GPU found by the installer, for the health page ("Intel UHD Graphics 630").</summary>
    public string? GpuName { get; init; }

    public string MetadataLanguage { get; init; } = "en";
    public string MetadataCountry { get; init; } = "US";

    /// <summary>The host helper's socket (NAS mounts, Samba, updates).</summary>
    public string HelperSocket { get; init; } = "/run/lightcone/host.sock";

    /// <summary>Where uploads and copies land before the sorter files them.</summary>
    public string InboxDir { get; init; } = "/srv/lightcone/inbox";

    /// <summary>Where the installer made the default Movies and Shows folders.</summary>
    public string MediaDir { get; init; } = "/srv/lightcone/media";

    /// <summary>Folders the web UI may browse when picking library folders (the host paths bound into both containers).</summary>
    public IReadOnlyList<string> BrowseRoots { get; init; } = ["/srv", "/mnt", "/media"];

    /// <summary>Group that owns library files so Jellyfin, Samba and the companion can all use them.</summary>
    public int? MediaGid { get; init; }

    public static ServerOptions FromEnvironment()
    {
        Func<string, string?> env = Environment.GetEnvironmentVariable;
        static string? N(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return new ServerOptions
        {
            JellyfinUrl = N(env("LIGHTCONE_JELLYFIN_URL")) ?? "http://jellyfin:8096",
            HwAccel = N(env("LIGHTCONE_HWACCEL")) ?? "none",
            GpuName = N(env("LIGHTCONE_GPU")),
            MetadataLanguage = N(env("LIGHTCONE_METADATA_LANGUAGE")) ?? "en",
            MetadataCountry = N(env("LIGHTCONE_METADATA_COUNTRY")) ?? "US",
            HelperSocket = N(env("LIGHTCONE_HOST_SOCKET")) ?? "/run/lightcone/host.sock",
            InboxDir = N(env("LIGHTCONE_INBOX")) ?? "/srv/lightcone/inbox",
            MediaDir = N(env("LIGHTCONE_MEDIA")) ?? "/srv/lightcone/media",
            BrowseRoots = (N(env("LIGHTCONE_BROWSE_ROOTS")) ?? "/srv:/mnt:/media").Split(':', StringSplitOptions.RemoveEmptyEntries),
            MediaGid = int.TryParse(env("LIGHTCONE_MEDIA_GID"), out var g) ? g : null,
        };
    }

    /// <summary>True when a path is inside one of the browsable roots (after resolving ..).</summary>
    public bool MayBrowse(string path)
    {
        var full = Path.GetFullPath(path);
        return BrowseRoots.Any(r => full == r || full.StartsWith(r.TrimEnd('/') + "/", StringComparison.Ordinal));
    }
}

/// <summary>
/// Talks to lightcone-host, the small root service the installer puts on the host for what a
/// container can't do: mounting NAS shares, the Samba Inbox share, pulling new images. One JSON
/// request per connection over a Unix socket.
/// </summary>
public sealed class HostHelper
{
    private readonly string _socket;

    public HostHelper(string socket) => _socket = socket;

    public bool Available => File.Exists(_socket);

    public async Task<JsonObject> CallAsync(string cmd, object? args = null, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (!Available)
        {
            throw new HostHelperException("The host helper isn't running (this install wasn't made by install.sh).");
        }
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout ?? TimeSpan.FromSeconds(30));
        using var sock = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await sock.ConnectAsync(new UnixDomainSocketEndPoint(_socket), cts.Token);
            var req = new JsonObject { ["cmd"] = cmd };
            if (args != null && JsonSerializer.SerializeToNode(args, Json.Options) is JsonObject a)
            {
                foreach (var (k, v) in a)
                {
                    req[k] = v?.DeepClone();
                }
            }
            await sock.SendAsync(Encoding.UTF8.GetBytes(req.ToJsonString() + "\n"), SocketFlags.None, cts.Token);
            var buf = new byte[64 * 1024];
            var sb = new StringBuilder();
            while (true)
            {
                var n = await sock.ReceiveAsync(buf, SocketFlags.None, cts.Token);
                if (n == 0)
                {
                    break;
                }
                sb.Append(Encoding.UTF8.GetString(buf, 0, n));
                if (sb.Length > 0 && sb[^1] == '\n')
                {
                    break;
                }
            }
            var res = JsonNode.Parse(sb.ToString()) as JsonObject ?? throw new HostHelperException("The host helper sent nothing back.");
            if (res["ok"]?.GetValue<bool>() != true)
            {
                throw new HostHelperException(res["error"]?.GetValue<string>() ?? "The host helper said no.");
            }
            return res;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or JsonException)
        {
            throw new HostHelperException(e is OperationCanceledException ? "The host helper didn't answer in time." : $"The host helper isn't answering: {e.Message}");
        }
    }
}

public sealed class HostHelperException(string message) : Exception(message);
