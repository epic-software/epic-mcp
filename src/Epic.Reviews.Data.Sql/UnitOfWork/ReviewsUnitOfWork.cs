using System.Diagnostics.CodeAnalysis;
using Epic.Reviews.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Runs every Reviews storage operation with its own context, one transaction rule and one failure policy.
/// </summary>
/// <remarks>
/// Readers use a deferred transaction, so one operation reads one committed state, and they do not track what
/// they load. Writers take the SQLite writer lock before they read, so competing writers wait instead of
/// deciding on stale state. <see cref="ReviewStorageFailures"/> decides how a failure is reported. Business
/// exceptions thrown by the operation itself pass through unchanged. Instances hold no state besides the
/// factory and are safe for concurrent calls.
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
        ReviewsTransaction transaction = await BeginAsync(deferred: true, cancellationToken).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            // Nothing a read loads is saved, so nothing is tracked. Identity resolution still gives one instance per row.
            transaction.Session.Db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTrackingWithIdentityResolution;
            return await transaction.ReadAsync(read).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Saves one change that protects itself with a row version instead of the writer lock.
    /// </summary>
    /// <typeparam name="T">The result of the operation.</typeparam>
    /// <param name="change">Loads and changes rows; the changes are saved once when it returns.</param>
    /// <param name="cancellationToken">Cancels before the save.</param>
    /// <returns>The result of the operation.</returns>
    /// <exception cref="ReviewConflictException">Another writer changed a versioned row first.</exception>
    /// <exception cref="ReviewStorageException">The store is unavailable or holds invalid data.</exception>
    /// <remarks>
    /// The rows are read outside a transaction. Use this only for rows with a concurrency token; every other
    /// write belongs under the writer lock.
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
        catch (Exception error) when (ReviewStorageFailures.Translate(error) is { } translated)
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
        ReviewsTransaction transaction = await BeginAsync(deferred: false, cancellationToken).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            return await transaction.CompleteAsync(write, uncertainMessage, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Takes the writer lock, loads what a decision needs and hands the open transaction to a caller that
    /// decides in several steps.
    /// </summary>
    /// <typeparam name="TLoaded">What the operation loads before the caller decides.</typeparam>
    /// <typeparam name="TTransaction">The port transaction the caller receives.</typeparam>
    /// <param name="load">Reads under the writer lock and the shared failure policy.</param>
    /// <param name="open">Wraps the open transaction and what was loaded. The result owns the transaction.</param>
    /// <param name="cancellationToken">Cancels writer acquisition.</param>
    /// <returns>A transaction the caller must dispose. Disposing without completing rolls back.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable, for example because another writer holds the lock.</exception>
    /// <remarks>When loading fails, the transaction is rolled back and released before the failure leaves.</remarks>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Ownership passes to the transaction that open returns. A failed load disposes it here.")]
    internal async Task<TTransaction> BeginWriteAsync<TLoaded, TTransaction>(
        Func<ReviewsSession, Task<TLoaded>> load,
        Func<ReviewsTransaction, TLoaded, TTransaction> open,
        CancellationToken cancellationToken)
    {
        ReviewsTransaction transaction = await BeginAsync(deferred: false, cancellationToken).ConfigureAwait(false);
        try
        {
            TLoaded loaded = await transaction.ReadAsync(load).ConfigureAwait(false);
            return open(transaction, loaded);
        }
        catch
        {
            await transaction.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    [SuppressMessage("Performance", "CA1849:Call async methods when in an async method", Justification = "Microsoft.Data.Sqlite has no asynchronous BeginTransaction that takes a lock mode.")]
    private async Task<ReviewsTransaction> BeginAsync(bool deferred, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReviewsDbContext? db = null;
        try
        {
            db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            // Microsoft.Data.Sqlite has no asynchronous way to begin a transaction with a chosen lock mode, and
            // EF Core's own BeginTransaction takes an isolation level, not a lock mode. An immediate transaction
            // waits here for the writer lock.
            SqliteTransaction transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred);
            IDbContextTransaction? enlistment = await db.Database.UseTransactionAsync(transaction, cancellationToken).ConfigureAwait(false);
            return new ReviewsTransaction(db, transaction, enlistment);
        }
        catch (Exception error)
        {
            if (db is not null)
            {
                // Disposing the context closes its connection, which rolls back a transaction that was begun.
                await db.DisposeAsync().ConfigureAwait(false);
            }

            if (ReviewStorageFailures.Translate(error) is { } translated)
            {
                throw translated;
            }

            throw;
        }
    }
}
