using System.Collections.Concurrent;
using System.Diagnostics;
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
    // One entry for each database file a process writes to, which is one in a host. An entry is never removed.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> s_queues =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>
    /// Waits until no other write of this process is busy on the database of a connection, and lets SQLite wait for
    /// other processes after that.
    /// </summary>
    /// <param name="connection">The open connection that is about to begin its write.</param>
    /// <param name="beginTimeout">The remaining provider timeout, in whole seconds.</param>
    /// <param name="cancellationToken">Ends the wait for the writers of this process.</param>
    /// <returns>The turn, if acquired. Dispose it once the transaction ends.</returns>
    /// <exception cref="OperationCanceledException">The caller gave up while it waited.</exception>
    internal static IDisposable? Enter(SqliteConnection connection, out int beginTimeout, CancellationToken cancellationToken)
    {
        beginTimeout = connection.DefaultTimeout;
        string file = connection.DataSource;
        if (string.IsNullOrEmpty(file) || file == ":memory:")
        {
            return null;
        }

        SemaphoreSlim queue = s_queues.GetOrAdd(file, static _ => new SemaphoreSlim(1, 1));
        if (queue.Wait(0, cancellationToken))
        {
            return new Turn(queue);
        }

        // BeginTransaction uses a whole-second provider timeout. Reserve its last second so a queued writer
        // still gets one chance to acquire the SQLite lock. With one second total, go to SQLite immediately.
        if (beginTimeout == 0)
        {
            queue.Wait(cancellationToken);
            return new Turn(queue);
        }

        if (beginTimeout == 1)
        {
            return null;
        }

        long started = Stopwatch.GetTimestamp();
        bool entered = queue.Wait((int)Math.Min(int.MaxValue, (beginTimeout - 1L) * 1000), cancellationToken);
        beginTimeout = Math.Max(1, beginTimeout - (int)Math.Ceiling(Stopwatch.GetElapsedTime(started).TotalSeconds));
        return entered ? new Turn(queue) : null;
    }

    /// <summary>
    /// Gives SQLite the same timeout as the provider so native waiting cannot add a second full wait.
    /// </summary>
    internal static void SetNativeTimeout(SqliteConnection connection, int seconds)
    {
        // The provider reads zero as an unlimited wait. SQLite accepts milliseconds in a signed integer.
        int milliseconds = seconds == 0 ? int.MaxValue : (int)Math.Min(int.MaxValue, seconds * 1000L);
        raw.sqlite3_busy_timeout(connection.Handle, milliseconds);
    }

    private sealed class Turn(SemaphoreSlim queue) : IDisposable
    {
        private SemaphoreSlim? _queue = queue;

        public void Dispose() => Interlocked.Exchange(ref _queue, null)?.Release();
    }
}
