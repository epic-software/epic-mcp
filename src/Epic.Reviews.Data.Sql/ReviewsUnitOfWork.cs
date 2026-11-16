using System.Text.Json;
using Epic.Reviews.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Runs every Reviews storage operation with its own context, one transaction rule and one failure policy.
/// </summary>
/// <remarks>
/// Readers use a deferred transaction, so one operation reads one committed state. Writers take the SQLite
/// writer lock before they read, so competing writers wait instead of deciding on stale state.
/// A provider fault, a damaged row and a failed integrity check become <see cref="ReviewStorageException"/>
/// with <see cref="ReviewStorageFailure.Unavailable"/>. A commit that fails after everything was written
/// becomes <see cref="ReviewStorageFailure.OutcomeUnknown"/>, because nothing tells whether it was applied.
/// A lost optimistic update becomes <see cref="ReviewConflictException"/>. Business exceptions thrown by the
/// operation itself pass through unchanged. Instances are safe for concurrent calls.
/// </remarks>
/// <param name="factory">Creates one context per operation.</param>
public sealed class ReviewsUnitOfWork(IDbContextFactory<ReviewsDbContext> factory)
{
    private const string UnavailableMessage = "The review store is unavailable or contains invalid data.";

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
            await using ReviewsDbContext db = await factory.CreateDbContextAsync(cancellationToken);
            await db.Database.OpenConnectionAsync(cancellationToken);
            await using SqliteTransaction transaction = Begin(db, deferred: true);
            await using IDbContextTransaction? enlistment = await db.Database.UseTransactionAsync(transaction, cancellationToken);
            T result = await read(new ReviewsSession(db));
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (Exception error) when (Translate(error) is { } translated)
        {
            throw translated;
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
    internal async Task<T> SaveAsync<T>(Func<ReviewsSession, Task<T>> change, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await using ReviewsDbContext db = await factory.CreateDbContextAsync(cancellationToken);
            T result = await change(new ReviewsSession(db));
            await db.SaveChangesAsync(cancellationToken);
            return result;
        }
        catch (Exception error) when (Translate(error) is { } translated)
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
        await using ReviewsWriteTransaction transaction = await BeginWriteAsync(cancellationToken);
        T? result = default;
        await transaction.CompleteAsync(async session => result = await write(session), uncertainMessage, cancellationToken);
        return result!;
    }

    /// <summary>
    /// Takes the writer lock and hands the open transaction to a caller that decides in several steps.
    /// </summary>
    /// <param name="cancellationToken">Cancels writer acquisition.</param>
    /// <returns>A transaction the caller must dispose. Disposing without completing rolls back.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable, for example because another writer holds the lock.</exception>
    internal async Task<ReviewsWriteTransaction> BeginWriteAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReviewsDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        try
        {
            await db.Database.OpenConnectionAsync(cancellationToken);
            SqliteTransaction transaction = Begin(db, deferred: false);
            IDbContextTransaction? enlistment = await db.Database.UseTransactionAsync(transaction, cancellationToken);
            return new ReviewsWriteTransaction(db, transaction, enlistment);
        }
        catch (Exception error)
        {
            await db.DisposeAsync();
            if (Translate(error) is { } translated)
            {
                throw translated;
            }

            throw;
        }
    }

    /// <summary>
    /// Applies the one failure policy of the Reviews store to a provider or integrity failure.
    /// </summary>
    /// <param name="error">The failure of a storage operation.</param>
    /// <returns>The exception to throw instead, or null when the failure is not a storage failure.</returns>
    internal static Exception? Translate(Exception error) => error switch
    {
        DbUpdateConcurrencyException => new ReviewConflictException("The review was changed by another writer. Reload it and try again.", error),
        SqliteException or DbUpdateException or IOException or InvalidDataException or JsonException =>
            new ReviewStorageException(ReviewStorageFailure.Unavailable, UnavailableMessage, error),
        _ => null
    };

    // SQLite has no asynchronous way to begin a transaction with a chosen lock mode.
    private static SqliteTransaction Begin(ReviewsDbContext db, bool deferred) =>
        ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred);
}

/// <summary>
/// Holds the writer lock of one operation until its outcome is committed or abandoned.
/// </summary>
/// <remarks>Instances belong to one operation and are not safe for concurrent use.</remarks>
internal sealed class ReviewsWriteTransaction : IAsyncDisposable
{
    private readonly SqliteTransaction _transaction;
    private readonly IDbContextTransaction? _enlistment;

    /// <summary>
    /// Takes ownership of the context and its open transaction.
    /// </summary>
    /// <param name="db">The operation-owned context.</param>
    /// <param name="transaction">The open immediate transaction.</param>
    /// <param name="enlistment">The context's handle on that transaction, or null.</param>
    internal ReviewsWriteTransaction(ReviewsDbContext db, SqliteTransaction transaction, IDbContextTransaction? enlistment)
    {
        Session = new ReviewsSession(db);
        _transaction = transaction;
        _enlistment = enlistment;
    }

    /// <summary>
    /// The context and stores of this operation.
    /// </summary>
    internal ReviewsSession Session { get; }

    /// <summary>
    /// Reads inside the open transaction.
    /// </summary>
    /// <typeparam name="T">The result of the read.</typeparam>
    /// <param name="read">The queries.</param>
    /// <returns>The result of the read.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable or holds invalid data.</exception>
    internal async Task<T> ReadAsync<T>(Func<ReviewsSession, Task<T>> read)
    {
        try
        {
            return await read(Session);
        }
        catch (Exception error) when (ReviewsUnitOfWork.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <summary>
    /// Stages the outcome, saves it and commits.
    /// </summary>
    /// <param name="stage">Stages rows in the session.</param>
    /// <param name="uncertainMessage">The caller-readable message for a commit whose outcome is unknown.</param>
    /// <param name="cancellationToken">Cancels before commit; an acknowledged commit stays durable.</param>
    /// <returns>Completion after the commit.</returns>
    /// <exception cref="ReviewStorageException">
    /// Unavailable when staging or saving failed and nothing was committed; OutcomeUnknown when the commit itself failed.
    /// </exception>
    internal async Task CompleteAsync(Func<ReviewsSession, Task> stage, string uncertainMessage, CancellationToken cancellationToken)
    {
        try
        {
            await stage(Session);
            await Session.Db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception error) when (ReviewsUnitOfWork.Translate(error) is { } translated)
        {
            throw translated;
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await _transaction.CommitAsync(CancellationToken.None);
        }
        catch (Exception error) when (error is SqliteException or IOException)
        {
            throw new ReviewStorageException(ReviewStorageFailure.OutcomeUnknown, uncertainMessage, error);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_enlistment is not null)
        {
            await _enlistment.DisposeAsync();
        }

        await _transaction.DisposeAsync();
        await Session.Db.DisposeAsync();
    }
}
