namespace Lightcone.Core;

/// <summary>
/// A library item as a URI: <c>lightcone://play/&lt;id&gt;</c> (the id percent-encoded). What
/// `lightcone search --json` hands out and `lightcone play &lt;id&gt;`, MPRIS OpenUri and the command
/// line accept. It never carries a server address or token, so it is safe to show and log.
/// </summary>
public static class ItemUri
{
    public const string Scheme = "lightcone";
    public const string Prefix = "lightcone://play/";

    public static string For(string itemId) => Prefix + Uri.EscapeDataString(itemId);

    public static bool Is(string s) => s.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>The item id in a <c>lightcone://play/</c> URI, or null for anything else (or an empty id).</summary>
    public static string? IdOf(string uri)
    {
        if (!Is(uri))
        {
            return null;
        }
        var rest = uri[Prefix.Length..];
        var cut = rest.IndexOfAny(['?', '#']);
        var id = OpenArgs.PercentDecode(cut >= 0 ? rest[..cut] : rest);
        return id.Length > 0 ? id : null;
    }
}
