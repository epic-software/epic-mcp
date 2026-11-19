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
/// competing registrations can reconcile their receipts. Flag decisions acquire this lock only to apply their guarded write. An optimistic save takes no lock and is rejected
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
    internal async Task<T> ReadAsync<T>(Func<ReviewsDbContext, Task<T>> read, CancellationToken cancellationToken)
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
                    T result = await read(db).ConfigureAwait(false);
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
    internal async Task<T> SaveAsync<T>(Func<ReviewsDbContext, Task<T>> change, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            ReviewsDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (db.ConfigureAwait(false))
            {
                T result = await change(db).ConfigureAwait(false);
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
    internal async Task<T> WriteAsync<T>(Func<ReviewsDbContext, Task<T>> write, string uncertainMessage, CancellationToken cancellationToken)
    {
        await using ReviewsDbContext db = await BeginWriteAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            T result = await write(db).ConfigureAwait(false);
            await SaveAndCommitAsync(db, uncertainMessage, cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (Exception error) when (ReviewStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <summary>
    /// Opens a write transaction owned by the returned context. Disposal rolls back uncommitted work.
    /// </summary>
    internal async Task<ReviewsDbContext> BeginWriteAsync(CancellationToken cancellationToken)
    {
        ReviewsDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            return db;
        }
        catch (Exception error)
        {
            await db.DisposeAsync().ConfigureAwait(false);
            if (ReviewStorageFailures.Translate(error) is { } translated)
            {
                throw translated;
            }
            throw;
        }
    }

    /// <summary>
    /// Distinguishes a rejected save from a commit whose acknowledgement was lost.
    /// </summary>
    internal static async Task SaveAndCommitAsync(ReviewsDbContext db, string uncertainMessage, CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await db.Database.CommitTransactionAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception error) when (ReviewStorageFailures.TranslateCommit(error, uncertainMessage) is { } translated)
        {
            throw translated;
        }
    }
}
