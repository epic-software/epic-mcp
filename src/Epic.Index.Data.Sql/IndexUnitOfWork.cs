using System.Text.Json;
using Epic.Index;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Runs every Index storage operation with its own context, one transaction rule and one failure policy.
/// </summary>
/// <remarks>
/// Readers use a deferred transaction, so one operation reads one committed state without taking the writer lock.
/// Writers take the SQLite writer lock before they read, so a membership check and the insert it guards
/// cannot be separated by another writer. Provider, I/O and stored JSON failures become
/// <see cref="IndexStorageException"/>; exceptions thrown by the operation itself pass through unchanged.
/// There is no retry for a busy database. Instances are safe for concurrent calls.
/// </remarks>
/// <param name="factory">Creates one context per operation.</param>
internal sealed class IndexUnitOfWork(IDbContextFactory<IndexDbContext> factory)
{
    private const int PrimaryKeyConstraint = 1555;
    private const int UniqueConstraint = 2067;

    /// <summary>
    /// Reads from one committed state.
    /// </summary>
    /// <typeparam name="T">The result of the read.</typeparam>
    /// <param name="read">The queries of the operation.</param>
    /// <returns>The result of the read.</returns>
    /// <exception cref="IndexStorageException">The database is unavailable or holds invalid data.</exception>
    internal T Read<T>(Func<IndexDbContext, T> read) => Run(read, deferred: true, CancellationToken.None);

    /// <summary>
    /// Reads and stages rows under the writer lock, then saves and commits when the operation returns.
    /// </summary>
    /// <typeparam name="T">The result of the operation.</typeparam>
    /// <param name="write">Checks retained state and stages rows. It saves earlier only when a later query must see a staged row.</param>
    /// <param name="cancellationToken">Cancels before the lock is taken and before the save; nothing is committed then.</param>
    /// <returns>The result of the operation, after the commit.</returns>
    /// <exception cref="IndexStorageException">The database is unavailable, or a key or unique index rejected a row.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is requested.</exception>
    internal T Write<T>(Func<IndexDbContext, T> write, CancellationToken cancellationToken = default) => Run(db =>
    {
        T result = write(db);
        cancellationToken.ThrowIfCancellationRequested();
        db.SaveChanges();
        return result;
    }, deferred: false, cancellationToken);

    /// <summary>
    /// Stages rows under the writer lock, then saves and commits when the operation returns.
    /// </summary>
    /// <param name="write">Checks retained state and stages rows.</param>
    /// <param name="cancellationToken">Cancels before the lock is taken and before the save; nothing is committed then.</param>
    /// <exception cref="IndexStorageException">The database is unavailable, or a key or unique index rejected a row.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is requested.</exception>
    internal void Write(Action<IndexDbContext> write, CancellationToken cancellationToken = default) => Write(db =>
    {
        write(db);
        return true;
    }, cancellationToken);

    private T Run<T>(Func<IndexDbContext, T> operation, bool deferred, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using IndexDbContext db = factory.CreateDbContext();
            db.Database.OpenConnection();
            // EF Core cannot choose the SQLite lock mode, so the provider connection begins the transaction.
            using SqliteTransaction transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred);
            using IDbContextTransaction? enlistment = db.Database.UseTransaction(transaction);
            T result = operation(db);
            transaction.Commit();
            return result;
        }
        catch (Exception error) when (Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    private static IndexStorageException? Translate(Exception error)
    {
        SqliteException? provider = error as SqliteException ?? (error as DbUpdateException)?.InnerException as SqliteException;
        if (provider?.SqliteExtendedErrorCode is PrimaryKeyConstraint or UniqueConstraint)
        {
            return new("That index, folder, or filename already exists.", error);
        }

        return provider is not null || error is IOException or JsonException
            ? new("Epic could not access or update the Index database.", error)
            : null;
    }
}
