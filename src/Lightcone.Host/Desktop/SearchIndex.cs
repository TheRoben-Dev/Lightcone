using System.Globalization;
using System.Text;

namespace Lightcone.Host.Desktop;

/// <summary>
/// The library as `lightcone search` reads it: a small tab-separated file the app rewrites (a few
/// seconds after the library changes) in its cache folder. Reading it is a few milliseconds even
/// for tens of thousands of items, where loading every source's full cache took most of a second.
/// One entry per line: id, kind, title, owner, subtitle, year, source, order, season, index, art
/// paths (separated by U+001F). Tabs, newlines and backslashes in values are escaped.
/// </summary>
public static class SearchIndex
{
    private const string Header = "lightcone-search-index\t1";
    private const char ArtSeparator = '\u001f';

    public static void Write(string path, IEnumerable<SearchEntry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        using (var w = new StreamWriter(tmp, false, new UTF8Encoding(false)))
        {
            w.Write(Header);
            w.Write('\n');
            foreach (var e in entries)
            {
                w.Write(Escape(e.Id));
                w.Write('\t');
                w.Write(e.Kind);
                w.Write('\t');
                w.Write(Escape(e.Title));
                w.Write('\t');
                w.Write(Escape(e.Owner ?? ""));
                w.Write('\t');
                w.Write(Escape(e.Subtitle ?? ""));
                w.Write('\t');
                w.Write(e.Year?.ToString(CultureInfo.InvariantCulture) ?? "");
                w.Write('\t');
                w.Write(e.Source);
                w.Write('\t');
                w.Write(e.Order.ToString(CultureInfo.InvariantCulture));
                w.Write('\t');
                w.Write(e.Season.ToString(CultureInfo.InvariantCulture));
                w.Write('\t');
                w.Write(e.Index.ToString(CultureInfo.InvariantCulture));
                w.Write('\t');
                w.Write(Escape(string.Join(ArtSeparator, e.Art)));
                w.Write('\n');
            }
        }
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>The entries in an index file; null when there is none (or it's from another version).</summary>
    public static IReadOnlyList<SearchEntry>? Read(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        using var r = new StreamReader(path, Encoding.UTF8);
        if (r.ReadLine() != Header)
        {
            return null;
        }
        var list = new List<SearchEntry>();
        while (r.ReadLine() is { } line)
        {
            var f = line.Split('\t');
            if (f.Length != 11)
            {
                continue;
            }
            static string? Opt(string s) => s.Length == 0 ? null : Unescape(s);
            static int Num(string s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
            var art = Unescape(f[10]);
            list.Add(new SearchEntry(Unescape(f[0]), f[1], Unescape(f[2]), Opt(f[3]), Opt(f[4]),
                f[5].Length > 0 ? Num(f[5]) : null, f[6], Num(f[7]), Num(f[8]), Num(f[9]),
                art.Length == 0 ? [] : art.Split(ArtSeparator)));
        }
        return list;
    }

    private static string Escape(string s) =>
        s.IndexOfAny(['\\', '\t', '\n', '\r']) < 0 ? s : s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "\\r");

    private static string Unescape(string s)
    {
        if (!s.Contains('\\'))
        {
            return s;
        }
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                i++;
                sb.Append(s[i] switch { 't' => '\t', 'n' => '\n', 'r' => '\r', _ => s[i] });
            }
            else
            {
                sb.Append(s[i]);
            }
        }
        return sb.ToString();
    }
}
