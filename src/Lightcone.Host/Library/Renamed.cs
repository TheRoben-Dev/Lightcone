using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lightcone.Host.Library;

/// <summary>
/// Jellyfin gives a file another id when it gets another place. What is kept about a title names it by id,
/// so when Lightcone Server moves one, every id in what is kept is written anew.
/// </summary>
public static partial class Renamed
{
    [GeneratedRegex("[0-9a-f]{32}")]
    private static partial Regex Id();

    /// <param name="ids">Jellyfin's old id → its new one, 32 hexadecimal digits each.</param>
    public static string Text(string text, IReadOnlyDictionary<string, string> ids) => Id().Replace(text, m => ids.GetValueOrDefault(m.Value, m.Value));

    /// <summary>The same value with the new ids in it, whatever its shape; null when there was nothing to change.</summary>
    public static T? In<T>(T value, IReadOnlyDictionary<string, string> ids, JsonSerializerOptions? options = null) where T : class
    {
        var json = JsonSerializer.Serialize(value, options);
        var next = Text(json, ids);
        return next == json ? null : JsonSerializer.Deserialize<T>(next, options);
    }
}
