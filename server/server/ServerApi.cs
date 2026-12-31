using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lightcone.Host;

namespace Lightcone.Web;

/// <summary>Everything the Lightcone Server endpoints share.</summary>
public sealed record ServerContext(
    WebOptions Options,
    ServerOptions Server,
    AccountStore Accounts,
    Pairing Pairing,
    Households Households,
    JellyfinAdmin Jellyfin,
    HostHelper Helper,
    Ingest Ingest,
    Images Images,
    WebSettings WebSettings,
    HttpClient Http,
    MonitorTokens MonitorTokens,
    Clips Clips,
    ClipKeys ClipKeys)
{
    /// <summary>Reachable without a device: the welcome check, setup, sign-in and pairing.</summary>
    public static bool IsOpen(string path) => path is "/api/hello" or "/api/setup" or "/api/login" or "/api/pair" or "/api/pair/admin" or "/api/reset/admin" or "/api/native/pair" or "/api/native/login" or "/api/clips/connect";

    /// <summary>Allowed for a paired device nobody has picked an account on yet.</summary>
    public static bool IsProfilePath(string path) => path is "/api/profiles" or "/api/profiles/select" or "/api/logout" or "/api/native/profile";

    public static bool IsAdminPath(string path, string method) =>
        path.StartsWith("/api/admin/", StringComparison.Ordinal) || path == "/api/pair/code" || path == "/api/update" && method == "POST" || Stats.IsStatsPath(path);
}

public sealed record SetupBody(string? Code, string? Username, string? Password, string? DisplayName, string? DeviceName);
public sealed record LoginBody(string? Username, string? Password, string? DeviceName);
public sealed record PairCodeBody(string? Code, string? Name);
public sealed record SelectBody(string? Id, string? Pin, string? Password);
public sealed record MeBody(string? DisplayName, int? Color);
public sealed record PasswordBody(string? Current, string? Password);
public sealed record PinBody(string? Pin);
public sealed record ResetBody(string? Username);
public sealed record AccountBody(string? Username, string? DisplayName, string? Password, string? Role, int? MaxRating, string? Pin, int? Color, bool? MayUpload);
public sealed record LibraryBody(string? Name, string? Type, List<string>? Paths);
public sealed record PathBody(string? Path);
public sealed record ItemSearchBody(string? Name, int? Year, string? Kind);
public sealed record ImageBody(string? Type, string? Url);
public sealed record IdsBody(List<string>? Ids);
public sealed record HwBody(string? Value);
public sealed record ServerSettingsBody(string? Language, string? Country);
public sealed record UploadStartBody(string? Name, long Size, string? Kind, string? Movies, string? Shows, string? Music);
public sealed record ResolveBody(string? Kind, string? Title, int? Year, int? Season, int? Episode, MatchCandidate? Pick, string? Mode, string? Library);
public sealed record WatchedBody(List<string>? Folders, bool? AutoFile);
public sealed record MountBody(string? Name, string? Kind, string? Server, string? Share, string? Username, string? Password, bool ReadOnly = false);
public sealed record SambaBody(bool? Enabled, string? Username, string? Password);

public static class ServerApi
{
    private static readonly string[] Colors = ["amber", "teal", "rose", "violet", "lime", "sky", "orange", "slate"];

    private static PairedDevice? Dev(HttpContext ctx) => ctx.Items["device"] as PairedDevice;
    private static Account Me(HttpContext ctx) => (Account)ctx.Items["account"]!;
    private static IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

    private static object Public(Account a, bool admin = false) => new
    {
        a.Id,
        a.Username,
        name = a.Name,
        role = a.Role.ToString().ToLowerInvariant(),
        a.Color,
        hasPin = a.HasPin,
        hasPassword = a.PasswordHash.Length > 0,
        maxRating = admin ? a.MaxRating : null,
        mayUpload = a.MayUpload || a.IsAdmin,
        created = admin ? a.Created : (DateTime?)null,
    };

    private static void SetCookie(HttpContext ctx, string token)
    {
        var secure = ctx.Request.IsHttps || ctx.Request.Headers["X-Forwarded-Proto"] == "https";
        ctx.Response.Cookies.Append(Pairing.Cookie, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = secure,
            SameSite = SameSiteMode.Lax,
            Expires = DateTimeOffset.UtcNow.AddYears(5),
            Path = "/",
        });
    }

    public static void Map(WebApplication app, ServerContext c)
    {
        MapAccounts(app, c);
        MapNative(app, c);
        MapAdmin(app, c);
        MapMedia(app, c);
        ClipsApi.Map(app, c);
    }

    // ================================================================== accounts, sign-in, pairing

    private static void MapAccounts(WebApplication app, ServerContext c)
    {
        app.MapGet("/api/hello", (HttpContext ctx) =>
        {
            var device = c.Pairing.Check(ctx.Request.Cookies[Pairing.Cookie]);
            var account = c.Accounts.Get(device?.AccountId);
            return Results.Ok(new
            {
                name = "Lightcone Server",
                version = UpdaterVersion(),
                setup = !c.Accounts.Any,
                paired = device != null,
                device = device?.Name,
                account = account == null ? null : Public(account),
                jellyfin = c.Jellyfin.State,
                clips = account != null && c.Clips.Enabled,
                secure = ctx.Request.IsHttps || ctx.Request.Headers["X-Forwarded-Proto"] == "https",
            });
        });

        // First run: the setup code from the server's log (or `lightcone-server setup-code`) makes the owner.
        app.MapPost("/api/setup", async (HttpContext ctx, SetupBody b) =>
        {
            if (c.Accounts.Any)
            {
                return Error("This server is already set up.", 409);
            }
            if (AccountStore.CheckUsername(b.Username ?? "") is { } ue)
            {
                return Error(ue);
            }
            if (AccountStore.CheckPassword(b.Password) is { } pe)
            {
                return Error(pe);
            }
            if (!c.Jellyfin.Ready)
            {
                return Error("Jellyfin is still starting. Give it a few more seconds.", 503);
            }
            var r = c.Pairing.TryPair(b.Code ?? "", b.DeviceName ?? "Browser", out var token, out var device);
            if (r != Pairing.PairResult.Ok)
            {
                return Error(r == Pairing.PairResult.Locked ? "Too many wrong codes. Wait a minute." : "That setup code isn't right.", r == Pairing.PairResult.Locked ? 429 : 400);
            }
            var created = await CreateAccountAsync(c, b.Username!, b.DisplayName, b.Password, Role.Owner, null, null, 0, true, ctx.RequestAborted);
            if (created.Error != null)
            {
                c.Pairing.Revoke(device!.Id);
                return Error(created.Error);
            }
            c.Pairing.SetAccount(device!.Id, created.Account!.Id);
            SetCookie(ctx, token);
            AppLog.Info($"server: set up by {created.Account.Username}");
            return Results.Ok(new { account = Public(created.Account, true) });
        });

        app.MapPost("/api/login", (HttpContext ctx, LoginBody b) =>
        {
            var a = c.Accounts.Verify(b.Username ?? "", b.Password ?? "", out var locked);
            if (locked)
            {
                return Error("Too many wrong passwords. Wait a minute and try again.", 429);
            }
            if (a == null)
            {
                return Error("Wrong user name or password.");
            }
            // Signing in on a device that is already paired keeps that device (and its name).
            var existing = c.Pairing.Check(ctx.Request.Cookies[Pairing.Cookie]);
            if (existing != null)
            {
                c.Pairing.SetAccount(existing.Id, a.Id);
            }
            else
            {
                var token = c.Pairing.Issue(b.DeviceName ?? "Browser", a.Id, "web", out _);
                SetCookie(ctx, token);
            }
            AppLog.Info($"server: {a.Username} signed in");
            return Results.Ok(new { account = Public(a) });
        });

        app.MapPost("/api/pair", (HttpContext ctx, PairCodeBody b) =>
        {
            var r = c.Pairing.TryPair(b.Code ?? "", b.Name ?? "Device", out var token, out var device);
            if (r == Pairing.PairResult.Locked)
            {
                return Error("Too many wrong codes. Wait a minute and try again.", 429);
            }
            if (r == Pairing.PairResult.Wrong)
            {
                return Error("That code isn't right, or it has expired.");
            }
            SetCookie(ctx, token);
            AppLog.Info($"server: paired {device!.Name}");
            return Results.Ok(new { device = device.Name, profiles = c.Accounts.All.Select(a => Public(a)) });
        });

        app.MapPost("/api/pair/admin", (HttpContext ctx) =>
            ctx.Request.Headers["X-Admin-Key"] == Pairing.AdminKey(Path.Combine(c.Options.DataDir, "admin.key"))
                ? Results.Ok(new { code = c.Pairing.CurrentCode ?? c.Pairing.NewCode(), minutes = c.Accounts.Any ? 15 : 0, setup = !c.Accounts.Any })
                : Results.StatusCode(403));

        // `lightcone-server reset-password <name>` on the server itself (the admin key never leaves the box).
        app.MapPost("/api/reset/admin", (HttpContext ctx, ResetBody b) =>
        {
            if (ctx.Request.Headers["X-Admin-Key"] != Pairing.AdminKey(Path.Combine(c.Options.DataDir, "admin.key")))
            {
                return Results.StatusCode(403);
            }
            if (c.Accounts.ByName(b.Username ?? "") is not { } a)
            {
                return Results.NotFound();
            }
            var password = AccountStore.NewSecret()[..12];
            c.Accounts.Update(a.Id, x => x with { PasswordHash = AccountStore.HashSecret(password) });
            AppLog.Info($"server: password for {a.Username} reset from the command line");
            return Results.Ok(new { password });
        });

        app.MapPost("/api/pair/code", () => Results.Ok(new { code = c.Pairing.NewCode(), minutes = 15 }));

        // Who's watching?
        app.MapGet("/api/profiles", () => Results.Ok(c.Accounts.All.Select(a => Public(a))));

        app.MapPost("/api/profiles/select", (HttpContext ctx, SelectBody b) =>
        {
            if (Dev(ctx) is not { } d || c.Accounts.Get(b.Id) is not { } a)
            {
                return Results.NotFound();
            }
            if (!MaySwitch(c, a, b.Pin, b.Password, out var why))
            {
                return Error(why!);
            }
            c.Pairing.SetAccount(d.Id, a.Id);
            return Results.Ok(new { account = Public(a) });
        });

        app.MapPost("/api/logout", (HttpContext ctx, bool? forget) =>
        {
            if (Dev(ctx) is { } d)
            {
                if (forget == true)
                {
                    c.Pairing.Revoke(d.Id);
                    ctx.Response.Cookies.Delete(Pairing.Cookie);
                }
                else
                {
                    c.Pairing.SetAccount(d.Id, null);
                }
            }
            return Results.Ok();
        });

        app.MapGet("/api/me", (HttpContext ctx) => Results.Ok(Public(Me(ctx), true)));

        app.MapPut("/api/me", (HttpContext ctx, MeBody b) =>
        {
            var a = c.Accounts.Update(Me(ctx).Id, x => x with
            {
                DisplayName = b.DisplayName?.Trim() is { } n ? n[..Math.Min(n.Length, 40)] : x.DisplayName,
                Color = b.Color is { } col ? Math.Clamp(col, 0, Colors.Length - 1) : x.Color,
            });
            return Results.Ok(Public(a!, true));
        });

        app.MapPost("/api/me/password", (HttpContext ctx, PasswordBody b) =>
        {
            var me = Me(ctx);
            if (me.PasswordHash.Length > 0 && !AccountStore.VerifySecret(b.Current ?? "", me.PasswordHash))
            {
                return Error("Your current password isn't right.");
            }
            if (AccountStore.CheckPassword(b.Password) is { } pe)
            {
                return Error(pe);
            }
            c.Accounts.Update(me.Id, x => x with { PasswordHash = AccountStore.HashSecret(b.Password!) });
            return Results.Ok();
        });

        app.MapPost("/api/me/pin", (HttpContext ctx, PinBody b) =>
        {
            var pin = (b.Pin ?? "").Trim();
            if (pin.Length > 0 && (pin.Length != 4 || !pin.All(char.IsAsciiDigit)))
            {
                return Error("A PIN is 4 digits.");
            }
            c.Accounts.Update(Me(ctx).Id, x => x with { PinHash = pin.Length == 0 ? "" : AccountStore.HashSecret(pin) });
            return Results.Ok();
        });

        app.MapGet("/api/devices", (HttpContext ctx) =>
        {
            var me = Me(ctx);
            var cur = Dev(ctx)?.Id;
            return Results.Ok(c.Pairing.Devices.Where(d => me.IsAdmin || d.AccountId == me.Id).Select(d => new
            {
                d.Id, d.Name, d.Paired, d.LastSeen, d.Kind, current = d.Id == cur,
                account = c.Accounts.Get(d.AccountId)?.Name,
            }));
        });

        app.MapPost("/api/devices/{id}/rename", (HttpContext ctx, string id, NameBody b) =>
            OwnsDevice(c, ctx, id) && c.Pairing.Rename(id, b.Name ?? "") ? Results.Ok() : Results.NotFound());

        app.MapDelete("/api/devices/{id}", (HttpContext ctx, string id) =>
        {
            if (!OwnsDevice(c, ctx, id))
            {
                return Results.NotFound();
            }
            var self = Dev(ctx)?.Id == id;
            var ok = c.Pairing.Revoke(id);
            if (self)
            {
                ctx.Response.Cookies.Delete(Pairing.Cookie);
            }
            return ok ? Results.Ok() : Results.NotFound();
        });
    }

    private static bool OwnsDevice(ServerContext c, HttpContext ctx, string id)
    {
        var me = Me(ctx);
        return me.IsAdmin || c.Pairing.Devices.Any(d => d.Id == id && d.AccountId == me.Id);
    }

    /// <summary>Switching to an account on a paired device: its PIN when it has one, else its password when it has one.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int Fails, DateTime Until)> PinFails = new();

    private static bool MaySwitch(ServerContext c, Account a, string? pin, string? password, out string? why)
    {
        why = null;
        if (a.HasPin)
        {
            // Four digits are quick to guess: five tries, then a minute's wait.
            var now = DateTime.UtcNow;
            var (fails, until) = PinFails.GetValueOrDefault(a.Id);
            if (until > now)
            {
                why = "Too many wrong PINs. Wait a minute.";
                return false;
            }
            if (!AccountStore.VerifySecret(pin ?? "", a.PinHash))
            {
                fails++;
                PinFails[a.Id] = (fails >= 5 ? 0 : fails, fails >= 5 ? now.AddMinutes(1) : DateTime.MinValue);
                why = fails >= 5 ? "Too many wrong PINs. Wait a minute." : "Wrong PIN.";
                return false;
            }
            PinFails.TryRemove(a.Id, out _);
            return true;
        }
        if (a.PasswordHash.Length > 0 && a.IsAdmin)
        {
            // Admins without a PIN confirm with their password, so a shared TV can't become an admin by a tap.
            if (c.Accounts.Verify(a.Username, password ?? "", out var locked) == null)
            {
                why = locked ? "Too many tries. Wait a minute." : "Enter the password for this account.";
                return false;
            }
        }
        return true;
    }

    internal static async Task<(Account? Account, string? Error)> CreateAccountAsync(ServerContext c, string username, string? displayName, string? password, Role role,
        int? maxRating, string? pin, int color, bool mayUpload, CancellationToken ct)
    {
        var name = AccountStore.Normalize(username);
        if (AccountStore.CheckUsername(name) is { } ue)
        {
            return (null, ue);
        }
        if (name == "lightcone-admin" || c.Accounts.ByName(name) != null)
        {
            return (null, "That user name is taken.");
        }
        if (password is { Length: > 0 } && AccountStore.CheckPassword(password) is { } pe)
        {
            return (null, pe);
        }
        if (pin is { Length: > 0 } && (pin.Length != 4 || !pin.All(char.IsAsciiDigit)))
        {
            return (null, "A PIN is 4 digits.");
        }
        var jfPassword = AccountStore.NewSecret();
        string jfId;
        try
        {
            jfId = await c.Jellyfin.CreateUserAsync(name, jfPassword, role == Role.Kids ? maxRating ?? 10 : null, ct);
        }
        catch (HttpRequestException e)
        {
            return (null, "Jellyfin couldn't create the user: " + e.Message);
        }
        var a = c.Accounts.Add(new Account
        {
            Id = AccountStore.NewId(),
            Username = name,
            DisplayName = (displayName ?? "").Trim(),
            Role = role,
            PasswordHash = password is { Length: > 0 } ? AccountStore.HashSecret(password) : "",
            PinHash = pin is { Length: > 0 } ? AccountStore.HashSecret(pin) : "",
            MaxRating = role == Role.Kids ? maxRating ?? 10 : null,
            Color = Math.Clamp(color, 0, Colors.Length - 1),
            MayUpload = mayUpload && role != Role.Kids,
            JellyfinUserId = jfId,
            JellyfinPassword = jfPassword,
        });
        AppLog.Info($"server: account {a.Username} ({a.Role}) created");
        return (a, null);
    }

    private static string UpdaterVersion() =>
        (System.Reflection.Assembly.GetEntryAssembly()?.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "0.1.0").Split('+')[0];

    // ================================================================== the native app

    private static void MapNative(WebApplication app, ServerContext c)
    {
        // Step 1: the app trades a pairing code for a device key (sent as a bearer token from then on).
        app.MapPost("/api/native/pair", (PairCodeBody b) =>
        {
            var r = c.Pairing.TryPair(b.Code ?? "", b.Name ?? "Lightcone", out var token, out var device);
            if (r != Pairing.PairResult.Ok)
            {
                return Error(r == Pairing.PairResult.Locked ? "Too many wrong codes. Wait a minute and try again." : "That code isn't right, or it has expired.", r == Pairing.PairResult.Locked ? 429 : 400);
            }
            c.Pairing.SetAccount(device!.Id, null, kind: "app");
            AppLog.Info($"server: paired the Lightcone app on {device.Name}");
            return Results.Ok(new { deviceKey = token, server = "Lightcone Server", profiles = c.Accounts.All.Select(a => Public(a)) });
        });

        // Or in one go with a user name and password: pairs the app and signs it in as that account.
        app.MapPost("/api/native/login", async (HttpContext ctx, LoginBody b) =>
        {
            var a = c.Accounts.Verify(b.Username ?? "", b.Password ?? "", out var locked);
            if (locked)
            {
                return Error("Too many wrong passwords. Wait a minute and try again.", 429);
            }
            if (a == null)
            {
                return Error("Wrong user name or password.");
            }
            if (!c.Jellyfin.Ready)
            {
                return Error("The server is still starting. Try again in a moment.", 503);
            }
            var token = c.Pairing.Issue(b.DeviceName ?? "Lightcone", a.Id, "app", out var d);
            JellyfinLoginResult login;
            try
            {
                login = await LoginAsync(c, a, "lc-app-" + d.Id, d.Name, ctx.RequestAborted);
            }
            catch (HttpRequestException e)
            {
                c.Pairing.Revoke(d.Id);
                return Error("Couldn't sign in to the server's library: " + e.Message, 502);
            }
            c.Pairing.SetAccount(d.Id, a.Id, login.Token, "app");
            AppLog.Info($"server: {a.Username} signed in the Lightcone app on {d.Name}");
            return Results.Ok(new
            {
                deviceKey = token,
                server = "Lightcone Server",
                account = Public(a),
                profiles = c.Accounts.All.Select(x => Public(x)),
                jellyfin = new { path = "/jellyfin", serverId = c.Jellyfin.ServerId, userId = login.UserId, userName = a.Username, token = login.Token, deviceId = "lc-app-" + d.Id },
            });
        });

        // Step 2: Who's watching? on the app; it gets a Jellyfin sign-in for that account, used through /jellyfin.
        app.MapPost("/api/native/profile", async (HttpContext ctx, SelectBody b) =>
        {
            if (Dev(ctx) is not { } d || c.Accounts.Get(b.Id) is not { } a)
            {
                return Results.NotFound();
            }
            if (!MaySwitch(c, a, b.Pin, b.Password, out var why))
            {
                return Error(why!);
            }
            if (!c.Jellyfin.Ready)
            {
                return Error("The server is still starting. Try again in a moment.", 503);
            }
            JellyfinLoginResult login;
            try
            {
                login = await LoginAsync(c, a, "lc-app-" + d.Id, d.Name, ctx.RequestAborted);
            }
            catch (HttpRequestException e)
            {
                return Error("Couldn't sign in to the server's library: " + e.Message, 502);
            }
            c.Pairing.SetAccount(d.Id, a.Id, login.Token, "app");
            return Results.Ok(new
            {
                account = Public(a),
                jellyfin = new { path = "/jellyfin", serverId = c.Jellyfin.ServerId, userId = login.UserId, userName = a.Username, token = login.Token, deviceId = "lc-app-" + d.Id },
            });
        });
    }

    public sealed record JellyfinLoginResult(string Token, string UserId);

    /// <summary>Signs in to Jellyfin as an account's user with its own device id (each app keeps its own session).</summary>
    private static async Task<JellyfinLoginResult> LoginAsync(ServerContext c, Account a, string deviceId, string deviceName, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, c.Jellyfin.Url + "/Users/AuthenticateByName");
        req.Headers.TryAddWithoutValidation("Authorization",
            $"MediaBrowser Client=\"Lightcone\", Device=\"{deviceName.Replace("\"", "")}\", DeviceId=\"{deviceId}\", Version=\"1\"");
        req.Content = System.Net.Http.Json.JsonContent.Create(new { Username = a.Username, Pw = a.JellyfinPassword });
        using var res = await c.Http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Jellyfin answered {(int)res.StatusCode}");
        }
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        return new JellyfinLoginResult(doc.RootElement.GetProperty("AccessToken").GetString()!, doc.RootElement.GetProperty("User").GetProperty("Id").GetString()!);
    }

    // ================================================================== admin

    private static void MapAdmin(WebApplication app, ServerContext c)
    {
        // ---- accounts
        app.MapGet("/api/admin/accounts", () => Results.Ok(c.Accounts.All.Select(a => Public(a, true))));

        app.MapPost("/api/admin/accounts", async (HttpContext ctx, AccountBody b) =>
        {
            var role = ParseRole(b.Role) ?? Role.Member;
            if (role == Role.Owner)
            {
                return Error("There is one owner. Make this account an admin instead.");
            }
            if (role == Role.Admin && Me(ctx).Role != Role.Owner)
            {
                return Error("Only the owner can add admins.", 403);
            }
            var r = await CreateAccountAsync(c, b.Username ?? "", b.DisplayName, b.Password, role, b.MaxRating, b.Pin, b.Color ?? c.Accounts.All.Count % Colors.Length, b.MayUpload ?? true, ctx.RequestAborted);
            return r.Error != null ? Error(r.Error) : Results.Ok(Public(r.Account!, true));
        });

        app.MapPut("/api/admin/accounts/{id}", async (HttpContext ctx, string id, AccountBody b) =>
        {
            if (c.Accounts.Get(id) is not { } a)
            {
                return Results.NotFound();
            }
            var role = ParseRole(b.Role) ?? a.Role;
            if (a.Role == Role.Owner && role != Role.Owner || role == Role.Owner && a.Role != Role.Owner)
            {
                return Error("The owner stays the owner.");
            }
            if (!MayManage(Me(ctx), a, role))
            {
                return Error("Only the owner can change admins.", 403);
            }
            if (b.Password is { Length: > 0 } && AccountStore.CheckPassword(b.Password) is { } pe)
            {
                return Error(pe);
            }
            if (b.Pin is { Length: > 0 } pin && (pin.Length != 4 || !pin.All(char.IsAsciiDigit)))
            {
                return Error("A PIN is 4 digits.");
            }
            var updated = c.Accounts.Update(id, x => x with
            {
                DisplayName = b.DisplayName?.Trim() ?? x.DisplayName,
                Role = role,
                MaxRating = role == Role.Kids ? b.MaxRating ?? x.MaxRating ?? 10 : null,
                Color = b.Color is { } col ? Math.Clamp(col, 0, Colors.Length - 1) : x.Color,
                MayUpload = role != Role.Kids && (b.MayUpload ?? x.MayUpload),
                PasswordHash = b.Password is { Length: > 0 } ? AccountStore.HashSecret(b.Password) : x.PasswordHash,
                PinHash = b.Pin == null ? x.PinHash : b.Pin.Length == 0 ? "" : AccountStore.HashSecret(b.Pin),
            })!;
            try
            {
                await c.Jellyfin.SetPolicyAsync(updated.JellyfinUserId, updated.Role == Role.Kids ? updated.MaxRating : null, ctx.RequestAborted);
            }
            catch (HttpRequestException e)
            {
                AppLog.Warn($"server: policy for {updated.Username}: {e.Message}");
            }
            return Results.Ok(Public(updated, true));
        });

        app.MapDelete("/api/admin/accounts/{id}", async (HttpContext ctx, string id) =>
        {
            if (c.Accounts.Get(id) is not { } a)
            {
                return Results.NotFound();
            }
            if (a.Role == Role.Owner)
            {
                return Error("The owner's account can't be deleted.");
            }
            if (!MayManage(Me(ctx), a, a.Role))
            {
                return Error("Only the owner can remove admins.", 403);
            }
            await c.Jellyfin.DeleteUserAsync(a.JellyfinUserId, ctx.RequestAborted);
            c.Accounts.Remove(id);
            c.Pairing.ForgetAccount(id);
            c.ClipKeys.ForgetAccount(id);
            c.Clips.ForgetAccount(id);
            c.Households.Remove(id);
            AppLog.Info($"server: account {a.Username} deleted");
            return Results.Ok();
        });

        // ---- libraries
        app.MapGet("/api/admin/libraries", async (CancellationToken ct) =>
        {
            var libs = await c.Jellyfin.LibrariesAsync(ct);
            return Results.Ok(libs.EnumerateArray().Select(l => new
            {
                name = l.GetProperty("Name").GetString(),
                type = l.TryGetProperty("CollectionType", out var t) ? t.GetString() : null,
                id = l.TryGetProperty("ItemId", out var i) ? i.GetString() : null,
                paths = l.TryGetProperty("Locations", out var p) ? p.EnumerateArray().Select(x => new
                {
                    path = x.GetString(),
                    exists = Directory.Exists(x.GetString()),
                    readable = Readable(x.GetString()),
                    free = Ingest.FreeBytes(x.GetString() ?? "/"),
                    network = IsNetwork(x.GetString() ?? ""),
                }).ToList() : null,
            }));
        });

        app.MapPost("/api/admin/libraries", async (LibraryBody b, CancellationToken ct) =>
        {
            var type = b.Type is "movies" or "tvshows" or "music" ? b.Type : null;
            var name = (b.Name ?? "").Trim();
            if (type == null || name.Length == 0)
            {
                return Error("Give the library a name and a type.");
            }
            var paths = (b.Paths ?? []).Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            foreach (var p in paths)
            {
                if (!c.Server.MayBrowse(p) || !Directory.Exists(p))
                {
                    return Error($"Lightcone Server can't see {p}.");
                }
            }
            string? warning = null;
            foreach (var p in paths)
            {
                warning ??= await EnsureReadableAsync(c, p, ct);
            }
            await c.Jellyfin.AddLibraryAsync(name, type, paths, ct);
            return Results.Ok(new { warning });
        });

        app.MapPost("/api/admin/libraries/{name}/paths", async (string name, PathBody b, CancellationToken ct) =>
        {
            var p = (b.Path ?? "").Trim();
            if (!c.Server.MayBrowse(p) || !Directory.Exists(p))
            {
                return Error($"Lightcone Server can't see {p}.");
            }
            var warning = await EnsureReadableAsync(c, p, ct);
            await c.Jellyfin.AddLibraryPathAsync(name, p, ct);
            return Results.Ok(new { warning });
        });

        // ---- folders outside /srv, /mnt and /media, and read access (the host helper does both)
        app.MapGet("/api/admin/folders", async (CancellationToken ct) => await Helper(c, "folders.list", null, ct));
        app.MapPost("/api/admin/folders", async (PathBody b, CancellationToken ct) =>
            await Helper(c, "folders.add", new { path = b.Path, grant = true }, ct, TimeSpan.FromHours(1)));
        app.MapPost("/api/admin/folders/access", async (PathBody b, CancellationToken ct) =>
            await Helper(c, "folders.grant", new { path = b.Path }, ct, TimeSpan.FromHours(1)));
        app.MapDelete("/api/admin/folders", async (string path, CancellationToken ct) =>
            await Helper(c, "folders.remove", new { path }, ct));

        app.MapDelete("/api/admin/libraries/{name}/paths", async (string name, string path, CancellationToken ct) =>
        {
            await c.Jellyfin.RemoveLibraryPathAsync(name, path, ct);
            return Results.Ok();
        });

        app.MapDelete("/api/admin/libraries/{name}", async (string name, CancellationToken ct) =>
        {
            await c.Jellyfin.RemoveLibraryAsync(name, ct);
            c.Households.RefreshAll();
            return Results.Ok();
        });

        app.MapPost("/api/admin/scan", async (CancellationToken ct) =>
        {
            await c.Jellyfin.ScanAllAsync(ct);
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(40));
                c.Households.RefreshAll();
            });
            return Results.Ok();
        });

        // ---- folder picker (only inside the folders the installer shared with both containers)
        app.MapGet("/api/admin/fs", (string? path) =>
        {
            if (string.IsNullOrEmpty(path))
            {
                return Results.Ok(new
                {
                    path = "",
                    parent = (string?)null,
                    dirs = c.Server.BrowseRoots.Where(Directory.Exists).Select(r => new { name = r, path = r, free = Ingest.FreeBytes(r) }),
                });
            }
            var full = Path.GetFullPath(path);
            if (!c.Server.MayBrowse(full) || !Directory.Exists(full))
            {
                return Results.NotFound();
            }
            var dirs = new DirectoryInfo(full).EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden })
                .Where(d => !d.Name.StartsWith('.'))
                .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .Take(500)
                .Select(d => new { name = d.Name, path = d.FullName, free = (long?)null });
            var parent = c.Server.BrowseRoots.Contains(full) ? "" : Path.GetDirectoryName(full);
            return Results.Ok(new { path = full, parent, dirs });
        });

        app.MapPost("/api/admin/fs/mkdir", (PathBody b) =>
        {
            var full = Path.GetFullPath(b.Path ?? "");
            if (!c.Server.MayBrowse(full) || c.Server.BrowseRoots.Contains(full))
            {
                return Error("Folders can only be made inside the shared folders.");
            }
            Directory.CreateDirectory(full);
            return Results.Ok(new { path = full });
        });

        // ---- items: fix match, details, artwork, versions
        app.MapGet("/api/admin/resolve", (string id) =>
        {
            // A Lightcone item id ("<source id>:<jellyfin id>") from the user's library → the Jellyfin id.
            var item = Cur.Host.Library.Find(id);
            if (item == null || !item.SourceId.StartsWith("jellyfin", StringComparison.OrdinalIgnoreCase) && !item.SourceId.Contains(c.Jellyfin.ServerId, StringComparison.Ordinal))
            {
                return Results.NotFound();
            }
            var key = item.Id.Length > item.SourceId.Length + 1 ? item.Id[(item.SourceId.Length + 1)..] : item.Id;
            return Results.Ok(new { id = key });
        });

        app.MapGet("/api/admin/items", async (string? q, string? type, int? start, CancellationToken ct) =>
            Results.Ok(await c.Jellyfin.ItemsAsync(q, type, null, start ?? 0, 60, ct)));

        app.MapGet("/api/admin/attention", async (CancellationToken ct) =>
        {
            var list = await c.Jellyfin.NeedsAttentionAsync(ct);
            return Results.Ok(new { items = list, inbox = c.Ingest.Entries.Count(e => e.Status is InboxStatus.Review or InboxStatus.Failed) });
        });

        app.MapGet("/api/admin/item/{id}", async (string id, CancellationToken ct) =>
            await c.Jellyfin.ItemAsync(id, ct) is { } item ? Results.Text(item.ToJsonString(), "application/json") : Results.NotFound());

        app.MapPut("/api/admin/item/{id}", async (string id, HttpContext ctx) =>
        {
            var body = await JsonNode.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted) as JsonObject;
            if (body == null)
            {
                return Error("Nothing to change.");
            }
            var allowed = new HashSet<string> { "Name", "SortName", "OriginalTitle", "Overview", "ProductionYear", "PremiereDate", "OfficialRating", "Genres", "Tags", "Taglines", "DisplayOrder", "CommunityRating" };
            var changes = body.Where(kv => allowed.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
            await c.Jellyfin.UpdateItemAsync(id, changes, ctx.RequestAborted);
            Later(c);
            return Results.Ok();
        });

        app.MapPost("/api/admin/item/{id}/search", async (string id, ItemSearchBody b, CancellationToken ct) =>
            Results.Text((await c.Jellyfin.RemoteSearchAsync(b.Kind ?? "Movie", b.Name ?? "", b.Year, id, ct)).GetRawText(), "application/json"));

        app.MapPost("/api/admin/item/{id}/match", async (string id, HttpContext ctx) =>
        {
            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            await c.Jellyfin.ApplyMatchAsync(id, doc.RootElement, ctx.RequestAborted);
            Later(c);
            return Results.Ok();
        });

        app.MapGet("/api/admin/item/{id}/images", async (string id, string? type, CancellationToken ct) =>
            Results.Text((await c.Jellyfin.RemoteImagesAsync(id, type ?? "Primary", ct)).GetRawText(), "application/json"));

        app.MapPost("/api/admin/item/{id}/image", async (string id, ImageBody b, CancellationToken ct) =>
        {
            if (b.Url is not { Length: > 0 } || !b.Url.StartsWith("http", StringComparison.Ordinal))
            {
                return Error("Pick a picture.");
            }
            await c.Jellyfin.DownloadImageAsync(id, ImageType(b.Type), b.Url, ct);
            Later(c);
            return Results.Ok();
        });

        app.MapPost("/api/admin/item/{id}/image/upload", async (string id, string? type, HttpContext ctx) =>
        {
            var ct = ctx.Request.ContentType ?? "";
            if (!ct.StartsWith("image/jpeg", StringComparison.Ordinal) && !ct.StartsWith("image/png", StringComparison.Ordinal) && !ct.StartsWith("image/webp", StringComparison.Ordinal))
            {
                return Error("Use a JPEG, PNG or WebP picture.");
            }
            using var ms = new MemoryStream();
            await ctx.Request.Body.CopyToAsync(ms, ctx.RequestAborted);
            if (ms.Length > 25 * 1024 * 1024)
            {
                return Error("That picture is too big (25 MB at most).");
            }
            await c.Jellyfin.UploadImageAsync(id, ImageType(type), ms.ToArray(), ct.Split(';')[0], ctx.RequestAborted);
            Later(c);
            return Results.Ok();
        });

        app.MapPost("/api/admin/item/{id}/refresh", async (string id, bool? replace, CancellationToken ct) =>
        {
            await c.Jellyfin.RefreshItemAsync(id, replace == true, ct);
            Later(c, 30);
            return Results.Ok();
        });

        app.MapDelete("/api/admin/item/{id}", async (HttpContext ctx, string id, string? password) =>
        {
            // Deleting files from disk: confirm with the password (or PIN) of the person doing it.
            var me = Me(ctx);
            var ok = me.PasswordHash.Length > 0 && AccountStore.VerifySecret(password ?? "", me.PasswordHash) || me.HasPin && AccountStore.VerifySecret(password ?? "", me.PinHash);
            if (!ok)
            {
                return Error("Enter your password to delete files.", 403);
            }
            if (await EnsureDeletableAsync(c, id, ctx.RequestAborted) is { } why)
            {
                return Error(why, 409);
            }
            try
            {
                await c.Jellyfin.DeleteItemAsync(id, ctx.RequestAborted);
            }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.InternalServerError)
            {
                AppLog.Warn($"server: deleting item {id}: {e.Message}");
                return Error("Jellyfin couldn't delete the files. Its log says why: run lightcone-server logs jellyfin on the server.", 502);
            }
            AppLog.Info($"server: {me.Username} deleted item {id}");
            await Cur.Host.Jellyfin.RefreshAllAsync();   // so the page they go back to no longer has it
            Later(c, 0);
            return Results.Ok();
        });

        app.MapPost("/api/admin/merge", async (IdsBody b, CancellationToken ct) =>
        {
            if (b.Ids is not { Count: >= 2 })
            {
                return Error("Pick at least two copies.");
            }
            await c.Jellyfin.MergeVersionsAsync(b.Ids, ct);
            Later(c);
            return Results.Ok();
        });

        app.MapPost("/api/admin/item/{id}/split", async (string id, CancellationToken ct) =>
        {
            await c.Jellyfin.SplitVersionsAsync(id, ct);
            Later(c);
            return Results.Ok();
        });

        app.MapGet("/api/admin/img/{id}", async (string id, string? type, int? h, HttpContext ctx) =>
        {
            using var res = await c.Jellyfin.ImageAsync(id, ImageType(type), Math.Clamp(h ?? 360, 60, 1080), ctx.RequestAborted);
            if (!res.IsSuccessStatusCode)
            {
                ctx.Response.StatusCode = 404;
                return;
            }
            ctx.Response.ContentType = res.Content.Headers.ContentType?.ToString() ?? "image/jpeg";
            ctx.Response.Headers.CacheControl = "private, max-age=300";
            await res.Content.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
        });

        // ---- health and server settings
        app.MapGet("/api/admin/health", async (CancellationToken ct) =>
        {
            object? system = null, tasks = null, sessions = null;
            string? jfError = c.Jellyfin.Error;
            if (c.Jellyfin.Ready)
            {
                try
                {
                    var info = await c.Jellyfin.SystemInfoAsync(ct);
                    system = new
                    {
                        version = info.GetProperty("Version").GetString(),
                        os = info.TryGetProperty("OperatingSystemDisplayName", out var os) ? os.GetString() : null,
                        restartPending = info.TryGetProperty("HasPendingRestart", out var hr) && hr.GetBoolean(),
                    };
                    tasks = (await c.Jellyfin.TasksAsync(ct)).EnumerateArray()
                        .Where(t => t.GetProperty("State").GetString() != "Idle" || t.GetProperty("Key").GetString() is "RefreshLibrary" or "RefreshTrickplayImages")
                        .Select(t => new
                        {
                            key = t.GetProperty("Key").GetString(),
                            name = t.GetProperty("Name").GetString(),
                            state = t.GetProperty("State").GetString(),
                            progress = t.TryGetProperty("CurrentProgressPercentage", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : (double?)null,
                            lastEnded = t.TryGetProperty("LastExecutionResult", out var l) && l.ValueKind == JsonValueKind.Object && l.TryGetProperty("EndTimeUtc", out var e) ? e.GetString() : null,
                            lastStatus = t.TryGetProperty("LastExecutionResult", out var l2) && l2.ValueKind == JsonValueKind.Object && l2.TryGetProperty("Status", out var s) ? s.GetString() : null,
                        }).ToList();
                    sessions = (await c.Jellyfin.SessionsAsync(ct)).EnumerateArray()
                        .Where(s => s.TryGetProperty("NowPlayingItem", out _))
                        .Select(s => new
                        {
                            user = s.TryGetProperty("UserName", out var u) ? u.GetString() : null,
                            device = s.TryGetProperty("DeviceName", out var d) ? d.GetString() : null,
                            title = s.GetProperty("NowPlayingItem").TryGetProperty("Name", out var n) ? n.GetString() : null,
                            transcoding = s.TryGetProperty("TranscodingInfo", out var ti) && ti.ValueKind == JsonValueKind.Object,
                            hardware = s.TryGetProperty("TranscodingInfo", out var t2) && t2.ValueKind == JsonValueKind.Object && t2.TryGetProperty("HardwareAccelerationType", out var hw) ? hw.GetString() : null,
                        }).ToList();
                }
                catch (HttpRequestException e)
                {
                    jfError = e.Message;
                }
            }
            var disks = Stats.Disks(c);
            object? helper = null;
            if (c.Helper.Available)
            {
                try
                {
                    helper = await c.Helper.CallAsync("status", timeout: TimeSpan.FromSeconds(5), ct: ct);
                }
                catch (HostHelperException e)
                {
                    helper = new { error = e.Message };
                }
            }
            return Results.Ok(new
            {
                companion = new { version = UpdaterVersion(), install = c.Options.InstallKind, accounts = c.Accounts.All.Count, devices = c.Pairing.Devices.Count },
                jellyfin = new { state = c.Jellyfin.State, error = jfError, url = c.Jellyfin.Url, system, tasks, sessions },
                transcoding = new { hwAccel = c.Server.HwAccel, gpu = c.Server.GpuName },
                disks,
                helper,
                inbox = new { dir = c.Server.InboxDir, waiting = c.Ingest.Entries.Count(e => e.Status == InboxStatus.Waiting), review = c.Ingest.Entries.Count(e => e.Status is InboxStatus.Review or InboxStatus.Failed) },
            });
        });

        app.MapGet("/api/admin/server", async (CancellationToken ct) =>
        {
            var enc = c.Jellyfin.Ready ? await c.Jellyfin.EncodingAsync(ct) : default;
            return Results.Ok(new
            {
                language = c.Server.MetadataLanguage,
                country = c.Server.MetadataCountry,
                hwAccel = enc.ValueKind == JsonValueKind.Object ? enc.GetProperty("HardwareAccelerationType").GetString() : c.Server.HwAccel,
                detected = c.Server.HwAccel,
                gpu = c.Server.GpuName,
                browseRoots = c.Server.BrowseRoots,
                inbox = c.Server.InboxDir,
                media = c.Server.MediaDir,
                helper = c.Helper.Available,
            });
        });

        app.MapPost("/api/admin/hwaccel", async (HwBody b, CancellationToken ct) =>
        {
            await c.Jellyfin.ApplyHwAccelAsync(b.Value ?? "none", ct, force: true);
            return Results.Ok();
        });

        // ---- NAS shares and the Samba Inbox (through the host helper)
        app.MapGet("/api/admin/mounts", async (CancellationToken ct) => await Helper(c, "mounts.list", null, ct));
        app.MapPost("/api/admin/mounts", async (MountBody b, CancellationToken ct) => await Helper(c, "mounts.add", b, ct, TimeSpan.FromMinutes(10)));
        app.MapDelete("/api/admin/mounts/{name}", async (string name, CancellationToken ct) => await Helper(c, "mounts.remove", new { name }, ct));
        app.MapGet("/api/admin/samba", async (CancellationToken ct) => await Helper(c, "samba.status", null, ct));
        app.MapPost("/api/admin/samba", async (SambaBody b, CancellationToken ct) =>
            await Helper(c, b.Enabled == false ? "samba.disable" : "samba.enable", new { password = b.Password }, ct, TimeSpan.FromMinutes(10)));
    }

    /// <summary>Can this process (and so Jellyfin: same user and groups) list the folder?</summary>
    internal static bool Readable(string? path)
    {
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
        {
            return false;
        }
        try
        {
            using var e = Directory.EnumerateFileSystemEntries(path).GetEnumerator();
            e.MoveNext();
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Library folders on this machine are shared read-only, so Jellyfin can't remove files from them.
    /// Opens just the folders of this title through the helper. Null when it can be deleted.
    /// </summary>
    private static async Task<string?> EnsureDeletableAsync(ServerContext c, string id, CancellationToken ct)
    {
        if ((await c.Jellyfin.ItemAsync(id, ct))?["Path"]?.GetValue<string>() is not { Length: > 0 } path)
        {
            return null;
        }
        var roots = (await c.Jellyfin.LibrariesAsync(ct)).EnumerateArray()
            .Where(l => l.TryGetProperty("Locations", out _))
            .SelectMany(l => l.GetProperty("Locations").EnumerateArray().Select(x => x.GetString() ?? "")).ToList();
        var (dir, whole) = DeleteScope(path, Directory.Exists(path), roots);
        try
        {
            if (!Directory.Exists(dir) || Deletable(dir, whole))
            {
                return null;
            }
            await c.Helper.CallAsync("folders.unlock", new { path = dir, parent = whole }, TimeSpan.FromMinutes(10), ct);
            return Deletable(dir, whole) ? null : $"Lightcone Server isn't allowed to delete files in {dir}. Check the folder's permissions.";
        }
        catch (HostHelperException e)
        {
            return $"Lightcone Server isn't allowed to delete files in {dir}: {e.Message}";
        }
    }

    /// <summary>
    /// The folder a title is deleted from, and whether Jellyfin may remove that folder too: it does when
    /// the title has it to itself. A library's own folder always stays.
    /// </summary>
    internal static (string Dir, bool Whole) DeleteScope(string path, bool isFolder, IEnumerable<string> libraryRoots)
    {
        var dir = (isFolder ? path : Path.GetDirectoryName(path) ?? path).TrimEnd('/');
        return (dir, !libraryRoots.Any(r => r.TrimEnd('/') == dir));
    }

    private static bool Deletable(string dir, bool whole)
    {
        if (!Ingest.Writable(dir))
        {
            return false;
        }
        if (!whole)
        {
            return true;
        }
        try
        {
            return Ingest.Writable(Path.GetDirectoryName(dir) ?? dir)
                && Directory.EnumerateDirectories(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint }).All(Ingest.Writable);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>A folder added to a library that Lightcone can't read gets read access from the helper. Null when fine.</summary>
    private static async Task<string?> EnsureReadableAsync(ServerContext c, string path, CancellationToken ct)
    {
        if (Readable(path))
        {
            return null;
        }
        try
        {
            var r = await c.Helper.CallAsync("folders.grant", new { path }, TimeSpan.FromHours(1), ct);
            return r["readable"]?.GetValue<bool>() == true ? null : $"Lightcone Server still can't read {path}. Check its permissions.";
        }
        catch (HostHelperException e)
        {
            return $"Lightcone Server can't read {path}: {e.Message}";
        }
    }

    private static async Task<IResult> Helper(ServerContext c, string cmd, object? args, CancellationToken ct, TimeSpan? timeout = null)
    {
        try
        {
            var r = await c.Helper.CallAsync(cmd, args, timeout, ct);
            return Results.Text(r.ToJsonString(), "application/json");
        }
        catch (HostHelperException e)
        {
            return Error(e.Message, 502);
        }
    }

    /// <summary>Admins look after members and kids; the owner and other admins are the owner's to change (themselves excepted).</summary>
    private static bool MayManage(Account me, Account target, Role newRole) =>
        me.Role == Role.Owner || target.Id == me.Id && newRole == target.Role || target.Role is Role.Member or Role.Kids && newRole is Role.Member or Role.Kids;

    private static Role? ParseRole(string? r) => r?.ToLowerInvariant() switch
    {
        "owner" => Role.Owner,
        "admin" => Role.Admin,
        "member" => Role.Member,
        "kids" => Role.Kids,
        _ => null,
    };

    private static string ImageType(string? t) => t switch
    {
        "Backdrop" or "backdrop" => "Backdrop",
        "Logo" or "logo" => "Logo",
        "Thumb" or "thumb" => "Thumb",
        _ => "Primary",
    };

    internal static bool IsNetwork(string path)
    {
        try
        {
            var fmt = new DriveInfo(path).DriveFormat.ToLowerInvariant();
            return fmt.Contains("cifs") || fmt.Contains("smb") || fmt.Contains("nfs") || fmt.Contains("fuse");
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Re-reads everyone's library a little later (after Jellyfin applied a change).</summary>
    private static void Later(ServerContext c, int seconds = 6) => _ = Task.Run(async () =>
    {
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        c.Households.RefreshAll();
    });

    // ================================================================== adding media

    private static bool MayUpload(HttpContext ctx) => Me(ctx) is { } a && (a.IsAdmin || a.MayUpload);

    private static void MapMedia(WebApplication app, ServerContext c)
    {
        app.MapGet("/api/media/destinations", async (HttpContext ctx, CancellationToken ct) =>
        {
            if (!MayUpload(ctx))
            {
                return Error("Your account can't add media. Ask the server's owner.", 403);
            }
            var dests = await c.Ingest.DestinationsAsync(ct);
            return Results.Ok(new
            {
                destinations = dests.Select(d => new { d.Type, d.Library, d.Path, d.Free, d.Total, d.Network, d.Writable }),
                best = new[] { "movies", "tvshows", "music" }.ToDictionary(t => t, t => Ingest.Choose(dests, t, null, null)?.Path),
            });
        });

        app.MapPost("/api/media/uploads", async (HttpContext ctx, UploadStartBody b, CancellationToken ct) =>
        {
            if (!MayUpload(ctx))
            {
                return Error("Your account can't add media. Ask the server's owner.", 403);
            }
            try
            {
                var picks = new Dictionary<string, string?> { ["movies"] = b.Movies, ["tvshows"] = b.Shows, ["music"] = b.Music };
                var u = await c.Ingest.StartUploadAsync(b.Name ?? "", b.Size, Me(ctx).Id, b.Kind, picks, ct);
                return Results.Ok(new { id = u.Id, name = u.Name, offset = 0L, chunk = 16 * 1024 * 1024, type = u.Type, library = u.Library });
            }
            catch (InvalidOperationException e)
            {
                return Error(e.Message);
            }
        });

        app.MapGet("/api/media/uploads/{id}", (HttpContext ctx, string id) =>
            c.Ingest.Upload(id) is { } u && (u.AccountId == Me(ctx).Id || Me(ctx).IsAdmin)
                ? Results.Ok(new { id = u.Id, name = u.Name, size = u.Size, offset = c.Ingest.Offset(id), type = u.Type, library = u.Library })
                : Results.NotFound());

        app.MapPatch("/api/media/uploads/{id}", async (HttpContext ctx, string id, long offset) =>
        {
            if (c.Ingest.Upload(id) is not { } u || u.AccountId != Me(ctx).Id)
            {
                return Results.NotFound();
            }
            try
            {
                var (now, done) = await c.Ingest.AppendAsync(u, offset, ctx.Request.Body, ctx.RequestAborted);
                return Results.Ok(new { offset = now, done = done != null });
            }
            catch (InvalidOperationException e)
            {
                return Error(e.Message);
            }
            catch (IOException e)
            {
                return Error("Writing the file failed: " + e.Message, 507);
            }
        });

        app.MapDelete("/api/media/uploads/{id}", (HttpContext ctx, string id) =>
        {
            if (c.Ingest.Upload(id) is { } u && (u.AccountId == Me(ctx).Id || Me(ctx).IsAdmin))
            {
                c.Ingest.CancelUpload(id);
            }
            return Results.Ok();
        });

        app.MapGet("/api/media/inbox", (HttpContext ctx) =>
        {
            var me = Me(ctx);
            var entries = c.Ingest.Entries.Where(e => me.IsAdmin || e.AddedBy == me.Id).OrderByDescending(e => e.Added).Select(e => new
            {
                e.Id,
                name = Path.GetFileName(e.Path),
                e.Size,
                e.Added,
                status = e.Status.ToString().ToLowerInvariant(),
                e.Guess,
                e.Candidates,
                e.Message,
                target = e.Target == null ? null : Path.GetFileName(Path.GetDirectoryName(e.Target)) + "/" + Path.GetFileName(e.Target),
                e.Duplicate,
                wantKind = e.WantKind,
                library = e.WantLibrary,
            });
            return Results.Ok(new
            {
                entries,
                watched = me.IsAdmin ? c.Ingest.Settings.Watched : null,
                autoFile = c.Ingest.Settings.AutoFile,
                inbox = me.IsAdmin ? c.Server.InboxDir : null,
                free = Ingest.FreeBytes(c.Server.InboxDir),
            });
        });

        app.MapPost("/api/media/inbox/search", async (ItemSearchBody b, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await c.Ingest.SearchAsync(b.Kind == "episode" ? "Series" : "Movie", b.Name ?? "", b.Year, ct));
            }
            catch (HttpRequestException e)
            {
                return Error(e.Message, 502);
            }
        });

        app.MapPost("/api/media/inbox/{id}/file", async (HttpContext ctx, string id, ResolveBody b) =>
        {
            if (!MayUpload(ctx) || c.Ingest.Entry(id) is not { } e || !Me(ctx).IsAdmin && e.AddedBy != Me(ctx).Id)
            {
                return Results.NotFound();
            }
            if (string.IsNullOrWhiteSpace(b.Title))
            {
                return Error("Enter a title.");
            }
            var done = await c.Ingest.ResolveAsync(id, b.Kind ?? "movie", b.Title!, b.Year, b.Season, b.Episode, b.Pick, b.Mode ?? "", b.Library, ctx.RequestAborted);
            return done == null ? Results.NotFound() : Results.Ok(new { status = done.Status.ToString().ToLowerInvariant(), done.Message });
        });

        app.MapDelete("/api/media/inbox/{id}", (HttpContext ctx, string id) =>
        {
            if (c.Ingest.Entry(id) is not { } e || !Me(ctx).IsAdmin && e.AddedBy != Me(ctx).Id)
            {
                return Results.NotFound();
            }
            return c.Ingest.Discard(id) ? Results.Ok() : Results.NotFound();
        });

        app.MapPut("/api/admin/watched", (WatchedBody b) =>
        {
            c.Ingest.SetWatched(b.Folders ?? [], b.AutoFile ?? true);
            return Results.Ok(new { watched = c.Ingest.Settings.Watched, autoFile = c.Ingest.Settings.AutoFile });
        });
    }
}
