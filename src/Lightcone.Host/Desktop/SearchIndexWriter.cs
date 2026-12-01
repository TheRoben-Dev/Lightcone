namespace Lightcone.Host.Desktop;

/// <summary>
/// Keeps <see cref="SearchIndex"/> up to date while the app runs: rewritten in the background a few
/// seconds after the library last changed (a refresh changes it many times in a row), with the
/// library's own settings applied (no music when the Music tab is off).
/// </summary>
public sealed class SearchIndexWriter : IDisposable
{
    private readonly AppHost _host;
    private readonly Timer _timer;
    private int _writing;

    public SearchIndexWriter(AppHost host)
    {
        _host = host;
        _timer = new Timer(_ => Write());
        host.Library.Changed += Kick;
    }

    /// <summary>Writes the index a few seconds from now (again if asked again before then).</summary>
    public void Kick() => _timer.Change(TimeSpan.FromSeconds(3), Timeout.InfiniteTimeSpan);

    /// <summary>Writes the index now (on the calling thread).</summary>
    public void Write()
    {
        if (Interlocked.Exchange(ref _writing, 1) == 1)
        {
            Kick();
            return;
        }
        try
        {
            var lib = _host.Library;
            var types = lib.Sources.ToDictionary(s => s.Id, s => s.Type);
            var entries = DesktopSearch.Entries(lib.All.Where(i => lib.Music || !i.IsMusic), id => types.GetValueOrDefault(id), lib.Find, _host.Paths.ArtCacheDir).ToList();
            SearchIndex.Write(_host.Paths.SearchIndexFile, entries);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLog.Warn($"search index: {e.Message}");
        }
        finally
        {
            Volatile.Write(ref _writing, 0);
        }
    }

    public void Dispose()
    {
        _host.Library.Changed -= Kick;
        _timer.Dispose();
    }
}
