using System.Text.Json;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.Web;

/// <summary>A list of records in one file, read and changed under one lock. A file that can't be read is kept beside it as .broken.</summary>
public abstract class Shelf<T>
{
    private readonly string _file;
    protected readonly object Gate = new();
    protected List<T> Rows { get; private set; }

    protected Shelf(string file)
    {
        _file = file;
        try
        {
            Rows = File.Exists(file) ? JsonSerializer.Deserialize<List<T>>(File.ReadAllText(file), Json.Options) ?? [] : [];
        }
        catch (JsonException e)
        {
            File.Copy(file, file + ".broken", overwrite: true);
            AppLog.Warn($"server: {file} can't be read ({e.Message}); starting over, a copy is in {file}.broken");
            Rows = [];
        }
    }

    public IReadOnlyList<T> All
    {
        get
        {
            lock (Gate)
            {
                return Rows.ToList();
            }
        }
    }

    /// <summary>Titles have other ids now (see <see cref="Renamed"/>).</summary>
    public void Rename(IReadOnlyDictionary<string, string> ids)
    {
        lock (Gate)
        {
            if (Renamed.In(Rows, ids, Json.Options) is { } next)
            {
                Put(next);
            }
        }
    }

    /// <summary>Saves the new list, and only then uses it.</summary>
    protected void Put(List<T> rows)
    {
        Json.Save(_file, rows);
        Json.Private(_file);
        Rows = rows;
    }
}
