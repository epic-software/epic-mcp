using System.Runtime.ExceptionServices;
using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.Sql.Requests;

/// <summary>
/// The open write of a typed request, which the reads and writes of the Designer stores join while its operation runs.
/// </summary>
/// <remarks>
/// <para>
/// A joined call runs on the context of the request, inside its transaction, and commits nothing. It starts and ends
/// with nothing tracked, as a call in a unit of its own starts with a new context: a read tracks nothing, and a write
/// saves what it staged when its delegate returns and then forgets the rows it tracked. So a later call of the same
/// operation reads what an earlier one wrote, from the database, and never meets a row that an earlier call left
/// behind.
/// </para>
/// <para>
/// One context serves one call at a time. A second call that starts while one runs, in parallel or from inside the
/// delegate of the first, is refused.
/// </para>
/// </remarks>
/// <param name="context">The context of the request, inside its transaction.</param>
internal sealed class DesignerRequestUnit(DesignerDbContext context)
{
    private int _busy;
    private ExceptionDispatchInfo? _failedSave;

    /// <summary>
    /// Reads on the context of the request, without tracking what it reads.
    /// </summary>
    /// <typeparam name="T">The type of the answer.</typeparam>
    /// <param name="read">Reads through the context.</param>
    /// <param name="translate">Turns a failure of the storage into one of Designer, or gives <see langword="null"/> to let it through.</param>
    /// <param name="cancellationToken">Ends the read.</param>
    /// <returns>The answer of <paramref name="read"/>.</returns>
    internal async Task<T> ReadAsync<T>(Func<DesignerDbContext, Task<T>> read, Func<Exception, SqliteOperationPhase, Exception?> translate,
        CancellationToken cancellationToken)
    {
        Enter();
        context.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            T result = await read(context).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        catch (Exception error) when (translate(error, SqliteOperationPhase.BeforeCommit) is { } translated)
        {
            throw translated;
        }
        finally
        {
            // A find tracks what it finds whatever the behaviour of queries, so the read forgets it here.
            context.ChangeTracker.Clear();
            context.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.TrackAll;
            Leave();
        }
    }

    /// <summary>
    /// Runs a write on the context of the request and saves what it staged inside the transaction, without a commit.
    /// </summary>
    /// <typeparam name="T">The type of the answer.</typeparam>
    /// <param name="write">Reads, decides and stages changes through the context.</param>
    /// <param name="translate">Turns a failure of the storage into one of Designer, or gives <see langword="null"/> to let it through.</param>
    /// <param name="cancellationToken">Ends the write.</param>
    /// <returns>The answer of <paramref name="write"/>.</returns>
    /// <remarks>
    /// A write that fails before its save leaves the database as it was, and what it staged is dropped. A save that
    /// fails may leave part of its changes in the transaction, so the request can no longer commit: see
    /// <see cref="ThrowIfSaveFailed"/>.
    /// </remarks>
    internal async Task<T> WriteAsync<T>(Func<DesignerDbContext, Task<T>> write, Func<Exception, SqliteOperationPhase, Exception?> translate,
        CancellationToken cancellationToken)
    {
        Enter();
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            T result = await write(context).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (context.ChangeTracker.HasChanges())
            {
                await SaveAsync(cancellationToken).ConfigureAwait(false);
            }

            return result;
        }
        catch (Exception error) when (translate(error, SqliteOperationPhase.BeforeCommit) is { } translated)
        {
            throw translated;
        }
        finally
        {
            context.ChangeTracker.Clear();
            Leave();
        }
    }

    /// <summary>
    /// Throws the failure of a save of a joined write again, so a request whose operation went on after it does not
    /// commit part of a write.
    /// </summary>
    internal void ThrowIfSaveFailed() => _failedSave?.Throw();

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            _failedSave ??= ExceptionDispatchInfo.Capture(error);
            throw;
        }
    }

    private void Enter()
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0)
        {
            throw new InvalidOperationException("A Designer request runs one store call at a time.");
        }
    }

    private void Leave() => Volatile.Write(ref _busy, 0);
}
