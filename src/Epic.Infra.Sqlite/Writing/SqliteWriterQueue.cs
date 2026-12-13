using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace Epic.Infra.Sqlite;

/// <summary>
/// Makes a write wait for its turn on a database file, first among the writers of this process and then in SQLite
/// itself for a writer of another process.
/// </summary>
/// <remarks>
/// <para>
/// SQLite lets one connection write at a time. The provider answers a busy database by sleeping for a fixed 150
/// milliseconds and trying again (<c>SqliteCommand</c> and <c>SqliteDataReader</c> of version 11.0.0), however short the
/// other write is. Writers that arrive together then miss each other's end again and again.
/// </para>
/// <para>
/// Writers of one process therefore queue here and start as soon as the write before them ends. For a writer of another
/// process SQLite waits inside the call, with pauses that start at one millisecond. The lock of SQLite stays the only
/// thing that keeps two writes apart: a writer that does not come through this queue is slower and never unsafe.
/// </para>
/// <para>
/// Safe for use from any thread. A turn may end on another thread than the one it began on.
/// </para>
/// </remarks>
internal static class SqliteWriterQueue
{
    private const int BusyCode = 5;

    // One entry for each database file a process writes to, which is one in a host. An entry is never removed.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> s_queues =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>
    /// Waits until no other write of this process is busy on the database of a connection, and lets SQLite wait for
    /// other processes after that.
    /// </summary>
    /// <param name="connection">The open connection that is about to begin its write.</param>
    /// <param name="cancellationToken">Ends the wait for the writers of this process.</param>
    /// <returns>
    /// The turn, which the caller disposes when its transaction has ended, or <see langword="null"/> for a database
    /// without a file, which no other connection writes to.
    /// </returns>
    /// <exception cref="SqliteException">
    /// The writers before this one took longer than the timeout of the connection. It has the code of a busy database,
    /// as the provider reports it.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller gave up while it waited.</exception>
    internal static IDisposable? Enter(SqliteConnection connection, CancellationToken cancellationToken)
    {
        // The provider reads zero as a wait without an end.
        int timeout = connection.DefaultTimeout is > 0 and <= int.MaxValue / 1000 ? connection.DefaultTimeout * 1000 : int.MaxValue;
        raw.sqlite3_busy_timeout(connection.Handle, timeout);
        string file = connection.DataSource;
        if (string.IsNullOrEmpty(file) || file == ":memory:")
        {
            return null;
        }

        SemaphoreSlim queue = s_queues.GetOrAdd(file, static _ => new SemaphoreSlim(1, 1));
        return queue.Wait(timeout, cancellationToken)
            ? new Turn(queue)
            : throw new SqliteException("SQLite Error 5: 'database is locked'. Other writes of this process did not end in time.", BusyCode);
    }

    private sealed class Turn(SemaphoreSlim queue) : IDisposable
    {
        private SemaphoreSlim? _queue = queue;

        public void Dispose() => Interlocked.Exchange(ref _queue, null)?.Release();
    }
}
