using Epic.Reviews.Contracts;
using Microsoft.Data.Sqlite;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Holds the writer lock of one operation until its outcome is committed or abandoned.
/// </summary>
/// <remarks>
/// Disposing without completing rolls back. Instances belong to one operation and are not safe for concurrent use.
/// </remarks>
internal sealed class ReviewsWriteTransaction : IAsyncDisposable
{
    private readonly ReviewsDbContext _db;
    private readonly SqliteTransaction _transaction;
    private readonly ReviewsSession _session;

    /// <summary>
    /// Takes ownership of the context and its open transaction.
    /// </summary>
    /// <param name="db">The operation-owned context, already enlisted in the transaction.</param>
    /// <param name="transaction">The open immediate transaction on the connection of the context.</param>
    internal ReviewsWriteTransaction(ReviewsDbContext db, SqliteTransaction transaction)
    {
        _db = db;
        _transaction = transaction;
        _session = new ReviewsSession(db);
    }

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
            return await read(_session).ConfigureAwait(false);
        }
        catch (Exception error) when (ReviewStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <summary>
    /// Stages the outcome, saves it and commits.
    /// </summary>
    /// <typeparam name="T">The result of the operation.</typeparam>
    /// <param name="stage">Stages rows through the stores and returns the result of the operation.</param>
    /// <param name="uncertainMessage">The caller-readable message for a commit whose outcome is unknown.</param>
    /// <param name="cancellationToken">Cancels before commit; an acknowledged commit stays durable.</param>
    /// <returns>The result of the operation, after the commit.</returns>
    /// <exception cref="ReviewStorageException">
    /// Unavailable when staging or saving failed and nothing was committed; OutcomeUnknown when the commit itself failed.
    /// </exception>
    internal async Task<T> CompleteAsync<T>(Func<ReviewsSession, Task<T>> stage, string uncertainMessage, CancellationToken cancellationToken)
    {
        T result;
        try
        {
            result = await stage(_session).ConfigureAwait(false);
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (ReviewStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            // Once the commit is sent, cancelling it would leave the caller without an answer about a durable write.
            await _transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception error) when (ReviewStorageFailures.TranslateCommit(error, uncertainMessage) is { } translated)
        {
            throw translated;
        }

        return result;
    }

    /// <summary>
    /// Stages the outcome, saves it and commits.
    /// </summary>
    /// <param name="stage">Stages rows through the stores.</param>
    /// <param name="uncertainMessage">The caller-readable message for a commit whose outcome is unknown.</param>
    /// <param name="cancellationToken">Cancels before commit; an acknowledged commit stays durable.</param>
    /// <returns>Completion after the commit.</returns>
    /// <exception cref="ReviewStorageException">
    /// Unavailable when staging or saving failed and nothing was committed; OutcomeUnknown when the commit itself failed.
    /// </exception>
    internal Task CompleteAsync(Func<ReviewsSession, Task> stage, string uncertainMessage, CancellationToken cancellationToken) =>
        CompleteAsync(
            async session =>
            {
                await stage(session).ConfigureAwait(false);
                return true;
            },
            uncertainMessage,
            cancellationToken);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        try
        {
            await _transaction.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            await _db.DisposeAsync().ConfigureAwait(false);
        }
    }
}
