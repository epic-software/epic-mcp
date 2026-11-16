using Epic.Reviews.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Runs every Reviews storage operation with its own context and one failure policy.
/// </summary>
/// <remarks>
/// There are three ways to run an operation. A read uses a deferred transaction, so it reads one committed
/// state, and it does not track what it loads. A write takes the SQLite writer lock before it reads, so
/// competing writers wait instead of deciding on stale state. An optimistic save takes no lock and is rejected
/// when another writer got there first. <see cref="ReviewStorageFailures"/> decides how a failure is reported.
/// Business exceptions thrown by the operation itself pass through unchanged. Instances hold no state besides
/// the factory and are safe for concurrent calls.
/// </remarks>
/// <param name="factory">Creates one context per operation.</param>
public sealed class ReviewsUnitOfWork(IDbContextFactory<ReviewsDbContext> factory)
{
    /// <summary>
    /// Reads from one committed state.
    /// </summary>
    /// <typeparam name="T">The result of the read.</typeparam>
    /// <param name="read">The queries of the operation.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The result of the read.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable or holds invalid data.</exception>
    internal async Task<T> ReadAsync<T>(Func<ReviewsSession, Task<T>> read, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            ReviewsDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                // Nothing a read loads is saved, so nothing is tracked. Identity resolution still gives one instance per row.
                db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTrackingWithIdentityResolution;
                await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                // Deferred: the transaction takes no lock and every query of the operation reads the same committed state.
                SqliteTransaction transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
                await using (transaction.ConfigureAwait(false))
                {
                    await db.Database.UseTransactionAsync(transaction, cancellationToken).ConfigureAwait(false);
                    T result = await read(new ReviewsSession(db)).ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    return result;
                }
            }
        }
        catch (Exception error) when (ReviewStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <summary>
    /// Saves one change without the writer lock.
    /// </summary>
    /// <typeparam name="T">The result of the operation.</typeparam>
    /// <param name="change">Loads and changes rows; the changes are saved once when it returns.</param>
    /// <param name="cancellationToken">Cancels before the save.</param>
    /// <returns>The result of the operation.</returns>
    /// <exception cref="ReviewConflictException">
    /// Another writer got there first: it changed a versioned row, or it inserted a row this save also inserts.
    /// </exception>
    /// <exception cref="ReviewStorageException">The store is unavailable or holds invalid data.</exception>
    /// <remarks>
    /// The rows are read outside a transaction, so the operation decides on state that may be stale. The save
    /// itself is atomic. It is rejected when a row with a concurrency token changed in between, and when a row
    /// it inserts already exists by then.
    /// </remarks>
    internal async Task<T> SaveAsync<T>(Func<ReviewsSession, Task<T>> change, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            ReviewsDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                T result = await change(new ReviewsSession(db)).ConfigureAwait(false);
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return result;
            }
        }
        catch (Exception error) when (ReviewStorageFailures.TranslateOptimistic(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <summary>
    /// Reads and writes under the writer lock and commits when the operation returns.
    /// </summary>
    /// <typeparam name="T">The result of the operation.</typeparam>
    /// <param name="write">Loads and stages rows.</param>
    /// <param name="uncertainMessage">The caller-readable message for a commit whose outcome is unknown.</param>
    /// <param name="cancellationToken">Cancels before commit.</param>
    /// <returns>The result of the operation, after the commit.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable, or the commit outcome is unknown.</exception>
    internal async Task<T> WriteAsync<T>(Func<ReviewsSession, Task<T>> write, string uncertainMessage, CancellationToken cancellationToken)
    {
        ReviewsWriteTransaction transaction = await BeginWriteAsync(cancellationToken).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            return await transaction.CompleteAsync(write, uncertainMessage, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Takes the writer lock and hands the open transaction to a caller that decides in several steps.
    /// </summary>
    /// <param name="cancellationToken">Cancels before the lock is requested. The wait for the lock itself cannot be cancelled.</param>
    /// <returns>A transaction the caller must dispose. Disposing without completing rolls back.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable, for example because another writer holds the lock.</exception>
    internal async Task<ReviewsWriteTransaction> BeginWriteAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReviewsDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            // Immediate: this call waits for the SQLite writer lock. The provider has no asynchronous form of it.
            // EF Core's BeginTransactionAsync begins the same transaction and cannot cancel the wait either.
            SqliteTransaction transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
            await db.Database.UseTransactionAsync(transaction, cancellationToken).ConfigureAwait(false);
            return new ReviewsWriteTransaction(db, transaction);
        }
        catch (Exception error)
        {
            // Disposing the context closes its connection, which rolls back a transaction that was begun.
            await db.DisposeAsync().ConfigureAwait(false);
            if (ReviewStorageFailures.Translate(error) is { } translated)
            {
                throw translated;
            }

            throw;
        }
    }
}
