using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Epic.ContractTests;

/// <summary>
/// Cancels a write at the moment it asks for the SQLite write lock, and tells the test that it did.
/// </summary>
/// <remarks>
/// The write has passed every check it makes before the lock by then, so the cancellation is one that arrives while
/// it waits, however the threads of the test are scheduled.
/// </remarks>
/// <param name="cancellation">Cancels the write.</param>
internal sealed class CancellationAtTheWriteLock(CancellationTokenSource cancellation) : DbTransactionInterceptor
{
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Completes when the write has asked for the lock and is cancelled.
    /// </summary>
    internal Task Asked => _asked.Task;

    /// <inheritdoc />
    public override InterceptionResult<DbTransaction> TransactionStarting(DbConnection connection, TransactionStartingEventData eventData,
        InterceptionResult<DbTransaction> result)
    {
        cancellation.Cancel();
        _asked.TrySetResult();
        return result;
    }
}
