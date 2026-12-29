using Epic.Reviews.Contracts;

namespace Epic.Modules.Reviews.Live;

/// <summary>The agent and executable probe consume immutable committed strings. Invalidate the check on a transient checkout edit.</summary>
internal sealed class ReviewIsolation : IDisposable
{
    private readonly FileSystemWatcher _watch;
    private int _changed;

    /// <summary>Start before capture. The signed target is validated again after the independent response.</summary>
    internal ReviewIsolation(string root)
    {
        _watch = new(root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName |
            NotifyFilters.DirectoryName | NotifyFilters.Size
        };
        _watch.Changed += Changed;
        _watch.Created += Changed;
        _watch.Deleted += Changed;
        _watch.Renamed += (_, _) => Interlocked.Exchange(ref _changed, 1);
        _watch.Error += (_, _) => Interlocked.Exchange(ref _changed, 1);
        _watch.EnableRaisingEvents = true;
    }

    private void Changed(object sender, FileSystemEventArgs e)
    {
        // Git may update internal caches. The index, refs and checkout are inputs.
        string? path = e.Name?.Replace('\\', '/');
        if (path == null || !path.StartsWith(".git/", StringComparison.OrdinalIgnoreCase) ||
            path is ".git/index" or ".git/HEAD" || path.StartsWith(".git/refs/", StringComparison.OrdinalIgnoreCase))
        {
            Interlocked.Exchange(ref _changed, 1);
        }
    }

    /// <summary>A watcher error is also a loss of evidence.</summary>
    internal void RequireUnchanged()
    {
        if (Volatile.Read(ref _changed) != 0)
        {
            throw new ReviewValidationException("The checkout changed during verification. No proof was saved.");
        }
    }

    /// <inheritdoc />
    public void Dispose() => _watch.Dispose();
}
