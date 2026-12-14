using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Infra.Sqlite;

/// <summary>
/// Distinguishes failures before a commit from failures of its acknowledgement.
/// </summary>
public enum SqliteOperationPhase
{
    /// <summary>
    /// The operation has yet to attempt a commit.
    /// </summary>
    BeforeCommit,

    /// <summary>
    /// The operation called commit and needs its acknowledgement.
    /// </summary>
    Commit
}

/// <summary>
/// Carries the operation result and whether it wrote or staged data, including writes outside EF tracking.
/// </summary>
public readonly record struct SqliteWrite<T>(T Value, bool HasWrite);

/// <summary>
/// Owns the context and transaction for one SQLite storage operation.
/// </summary>
public sealed class SqliteUnitOfWork<TContext>(
    IDbContextFactory<TContext> factory,
    QueryTrackingBehavior readTracking,
    bool readOnly = false) where TContext : DbContext
{
    /// <summary>
    /// Materializes a result in one deferred snapshot.
    /// </summary>
    public T Read<T>(Func<TContext, T> read, Func<Exception, Exception?> translate, CancellationToken cancellationToken) =>
        Run(lease =>
        {
            T result = read(BeginSnapshot(lease, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }, (error, _) => translate(error), cancellationToken);

    /// <summary>
    /// Awaits the caller's cancellable read in the same deferred snapshot used by synchronous reads.
    /// </summary>
    public async Task<T> ReadAsync<T>(Func<TContext, Task<T>> read, Func<Exception, Exception?> translate,
        CancellationToken cancellationToken)
    {
        WriteLease? lease = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            lease = new WriteLease(factory.CreateDbContext());
            T result = await read(BeginSnapshot(lease, cancellationToken)).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            lease.Close();
            return result;
        }
        catch (Exception error)
        {
            lease?.Close(error);
            if (translate(error) is { } translated)
            {
                throw translated;
            }

            throw;
        }
    }

    private TContext BeginSnapshot(WriteLease lease, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TContext db = PrepareRead(lease.Context);
        // Microsoft.Data.Sqlite opens and enlists synchronously even through its async API.
        db.Database.OpenConnection();
        lease.Snapshot = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
        lease.Transaction = db.Database.UseTransaction(lease.Snapshot);
        return db;
    }

    private TContext PrepareRead(TContext db)
    {
        db.ChangeTracker.QueryTrackingBehavior = readTracking;
        if (readOnly)
        {
            // A pooled read-only handle can close last and leave WAL sidecars after a file handoff.
            db.Database.SetConnectionString(new SqliteConnectionStringBuilder(db.Database.GetConnectionString())
            {
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString());
        }

        return db;
    }

    /// <summary>
    /// Takes the writer lock before a decision that depends on retained state.
    /// </summary>
    public T Write<T>(Func<TContext, SqliteWrite<T>> write, Func<Exception, SqliteOperationPhase, Exception?> translate,
        CancellationToken cancellationToken) => Run(lease =>
        {
            lease.BeginWrite(cancellationToken);
            return Finish(lease, write(lease.Context), cancellationToken);
        }, translate, cancellationToken);

    /// <summary>
    /// Takes the writer lock before an awaited decision that depends on retained state.
    /// </summary>
    /// <typeparam name="T">The type of the answer.</typeparam>
    /// <param name="write">Reads, decides and stages changes on the context of the operation.</param>
    /// <param name="translate">Gives the exception a caller gets for a failure in the given phase, or null to pass it on.</param>
    /// <param name="cancellationToken">Ends the write before its commit, also while it waits for the writer lock.</param>
    /// <returns>The answer of <paramref name="write"/>.</returns>
    /// <remarks>
    /// The provider runs its commands synchronously, so the wait for the lock and the commit hold the calling thread
    /// as they do in <see cref="Write"/>. The turn among the writers belongs to no thread, so a continuation of
    /// <paramref name="write"/> on another thread still gives it back.
    /// </remarks>
    public async Task<T> WriteAsync<T>(Func<TContext, Task<SqliteWrite<T>>> write,
        Func<Exception, SqliteOperationPhase, Exception?> translate, CancellationToken cancellationToken)
    {
        WriteLease? lease = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            lease = new WriteLease(factory.CreateDbContext());
            lease.BeginWrite(cancellationToken);
            T result = Finish(lease, await write(lease.Context).ConfigureAwait(false), cancellationToken);
            lease.Close();
            return result;
        }
        catch (Exception error)
        {
            lease?.Close(error);
            if (translate(error, lease?.Phase ?? SqliteOperationPhase.BeforeCommit) is { } translated)
            {
                throw translated;
            }

            throw;
        }
    }

    /// <summary>
    /// Makes a version-protected decision before taking the writer lock for its save.
    /// </summary>
    public T SaveOptimistic<T>(Func<TContext, SqliteWrite<T>> change, Func<Exception, SqliteOperationPhase, Exception?> translate,
        CancellationToken cancellationToken) => Run(lease =>
        {
            SqliteWrite<T> result = change(lease.Context);
            if (result.HasWrite)
            {
                lease.BeginWrite(cancellationToken);
            }

            return Finish(lease, result, cancellationToken);
        }, translate, cancellationToken);

    /// <summary>
    /// Keeps the writer lock across a staged registration decision and its save.
    /// </summary>
    public WriteLease StageWrite(Func<Exception, Exception?> translate, CancellationToken cancellationToken)
    {
        WriteLease? lease = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            lease = new WriteLease(factory.CreateDbContext());
            lease.BeginWrite(cancellationToken);
            return lease;
        }
        catch (Exception error)
        {
            lease?.Close(error);
            if (translate(error) is { } translated)
            {
                throw translated;
            }

            throw;
        }
    }

    private T Run<T>(Func<WriteLease, T> operation, Func<Exception, SqliteOperationPhase, Exception?> translate,
        CancellationToken cancellationToken)
    {
        WriteLease? lease = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            lease = new WriteLease(factory.CreateDbContext());
            T result = operation(lease);
            lease.Close();
            return result;
        }
        catch (Exception error)
        {
            lease?.Close(error);
            if (translate(error, lease?.Phase ?? SqliteOperationPhase.BeforeCommit) is { } translated)
            {
                throw translated;
            }

            throw;
        }
    }

    private static T Finish<T>(WriteLease lease, SqliteWrite<T> result, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (result.HasWrite)
        {
            lease.SaveAndCommit(cancellationToken);
        }

        return result.Value;
    }

    /// <summary>
    /// Rolls back an abandoned registration and guards its single save attempt.
    /// </summary>
    public sealed class WriteLease : IDisposable
    {
        private readonly TContext _context;
        private IDisposable? _turn;
        private bool _closed;
        private bool _committed;
        private long _queued;
        private long _admitted;
        private long _acquired;

        internal WriteLease(TContext context)
        {
            _context = context;
        }

        /// <summary>
        /// Gives the registration adapter access to its retained rows.
        /// </summary>
        public TContext Context => !_closed ? _context : throw new ObjectDisposedException(nameof(WriteLease));

        /// <summary>
        /// Tracks the native transaction behind a deferred snapshot.
        /// </summary>
        internal SqliteTransaction? Snapshot { get; set; }

        /// <summary>
        /// Tracks the transaction enlisted with EF.
        /// </summary>
        internal IDbContextTransaction? Transaction { get; set; }

        /// <summary>
        /// Identifies whether EF reached the commit call.
        /// </summary>
        internal SqliteOperationPhase Phase { get; private set; }

        /// <summary>
        /// Stages the registration and confirms its commit before releasing the writer lock.
        /// </summary>
        public T Commit<T>(Func<TContext, T> stage, Func<Exception, SqliteOperationPhase, Exception?> translate,
            CancellationToken cancellationToken)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                T result = stage(Context);
                SaveAndCommit(cancellationToken);
                Close();
                return result;
            }
            catch (Exception error)
            {
                Close(error);
                if (translate(error, Phase) is { } translated)
                {
                    throw translated;
                }

                throw;
            }
        }

        /// <summary>
        /// Waits for its turn among the writers, then uses the provider's immediate write transaction.
        /// </summary>
        internal void BeginWrite(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Context.Database.OpenConnection();
            var connection = (SqliteConnection)Context.Database.GetDbConnection();
            int timeout = connection.DefaultTimeout;
            _queued = Stopwatch.GetTimestamp();
            _turn = SqliteWriterQueue.Enter(connection, out int beginTimeout, cancellationToken);
            _admitted = Stopwatch.GetTimestamp();
            cancellationToken.ThrowIfCancellationRequested();

            // A provider timeout is a whole number of seconds. Zero means unlimited. Use its shortest finite
            // wait for cancellable calls and retain the original deadline across attempts.
            int attempt = cancellationToken.CanBeCanceled ? 1 : beginTimeout;
            connection.DefaultTimeout = attempt;
            SqliteWriterQueue.SetNativeTimeout(connection, attempt);
            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        Transaction = Context.Database.BeginTransaction();
                        _acquired = Stopwatch.GetTimestamp();
                        cancellationToken.ThrowIfCancellationRequested();
                        break;
                    }
                    catch (SqliteException error) when (cancellationToken.CanBeCanceled && error.SqliteErrorCode is 5 or 6)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (beginTimeout != 0 && Stopwatch.GetElapsedTime(_admitted) >= TimeSpan.FromSeconds(beginTimeout))
                        {
                            throw;
                        }
                    }
                }
            }
            finally
            {
                connection.DefaultTimeout = timeout;
                SqliteWriterQueue.SetNativeTimeout(connection, timeout);
            }
        }

        /// <summary>
        /// Checks cancellation on both sides of the save, then observes the commit to completion.
        /// </summary>
        internal void SaveAndCommit(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Context.SaveChanges();
            cancellationToken.ThrowIfCancellationRequested();
            Phase = SqliteOperationPhase.Commit;
            Transaction!.Commit();
            _committed = true;
        }

        /// <summary>
        /// Attempts every disposal while preserving the original operation error and a confirmed commit.
        /// </summary>
        internal void Close(Exception? primary = null, bool suppressCleanupError = false)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            Exception? cleanup = null;
            Release(Transaction);
            long released = _queued == 0 ? 0 : Stopwatch.GetTimestamp();
            Release(Snapshot);
            Release(_context);

            // The turn ends after the transaction, so the next writer of this process finds the database free.
            Release(_turn);
            if (_queued != 0)
            {
                // Emit only after releasing the queue. A listener must never extend the writer lock.
                string outcome = _committed ? "committed" : primary is OperationCanceledException ? "cancelled"
                    : primary is not null ? "failed" : "aborted";
                SqliteWriteMetrics.Record(typeof(TContext).Name, outcome, _queued, _admitted, _acquired, released);
            }

            if (cleanup is not null && primary is not null)
            {
                primary.Data["SQLite cleanup failure"] = cleanup;
            }
            else if (cleanup is not null && !_committed && !suppressCleanupError)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(cleanup);
            }

            void Release(IDisposable? resource)
            {
                try
                {
                    resource?.Dispose();
                }
                catch (Exception error)
                {
                    cleanup ??= error;
                }
            }
        }

        /// <inheritdoc />
        public void Dispose() => Close(suppressCleanupError: true);
    }
}

/// <summary>
/// Separates process contention from provider wait and transaction duration without recording database paths.
/// </summary>
internal static class SqliteWriteMetrics
{
    private static readonly Meter s_meter = new("Epic.Infra.Sqlite");

    private static readonly Histogram<double>? s_duration = CreateDuration();

    private static Histogram<double>? CreateDuration()
    {
        try
        {
            return s_meter.CreateHistogram<double>("epic.sqlite.write.duration", "s");
        }
        catch (Exception)
        {
            // A listener can throw on publication. Do not poison the type initializer for every later write.
            return null;
        }
    }

    /// <summary>
    /// Includes failed attempts only for the phases they reached.
    /// </summary>
    internal static void Record(string context, string outcome, long queued, long admitted, long acquired, long released)
    {
        try
        {
            if (s_duration is not { Enabled: true } duration)
            {
                return;
            }

            Measure("queue", queued, admitted == 0 ? released : admitted);
            if (admitted != 0)
            {
                Measure("acquire", admitted, acquired == 0 ? released : acquired);
            }

            if (acquired != 0)
            {
                Measure("hold", acquired, released);
            }

            void Measure(string phase, long start, long end) =>
                duration.Record(Stopwatch.GetElapsedTime(start, end).TotalSeconds, new("context", context), new("phase", phase), new("outcome", outcome));
        }
        catch (Exception)
        {
            // An observer cannot turn a committed write into an apparent failure.
        }
    }
}
