using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Applies the Reviews failure contract to snapshots, staged registrations and guarded writes.
/// </summary>
public sealed class ReviewsUnitOfWork(IDbContextFactory<ReviewsDbContext> factory)
{
    private readonly SqliteUnitOfWork<ReviewsDbContext> _work = new(factory, QueryTrackingBehavior.NoTrackingWithIdentityResolution);

    /// <summary>
    /// Materializes the read before releasing its snapshot.
    /// </summary>
    internal Task<T> ReadAsync<T>(Func<ReviewsDbContext, T> read, CancellationToken cancellationToken) =>
        CompleteAsync(() => _work.Read(read, ReviewStorageFailures.Translate, cancellationToken));

    /// <summary>
    /// Stops materializing rows as soon as a caller releases its snapshot.
    /// </summary>
    internal static List<T> ReadRows<T>(IEnumerable<T> rows, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new List<T>();
        foreach (T row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Add(row);
        }

        return result;
    }

    /// <summary>
    /// Serializes the admission decision with the write that follows it.
    /// </summary>
    internal Task<T> WriteAsync<T>(Func<ReviewsDbContext, SqliteWrite<T>> write, string uncertainMessage, CancellationToken cancellationToken) =>
        CompleteAsync(() => _work.Write(write,
            (error, phase) => ReviewStorageFailures.TranslateWrite(error, phase, uncertainMessage), cancellationToken));

    /// <summary>
    /// Commits the change only if its version still matches the state that admitted it.
    /// </summary>
    internal Task<T> SaveAsync<T>(Func<ReviewsDbContext, SqliteWrite<T>> change, string uncertainMessage, CancellationToken cancellationToken) =>
        CompleteAsync(() => _work.SaveOptimistic(change,
            (error, phase) => ReviewStorageFailures.TranslateWrite(error, phase, uncertainMessage, optimistic: true), cancellationToken));

    /// <summary>
    /// Holds the writer lock while registration reconciles a receipt or admits new evidence.
    /// </summary>
    internal SqliteUnitOfWork<ReviewsDbContext>.WriteLease StageWrite(CancellationToken cancellationToken) =>
        _work.StageWrite(ReviewStorageFailures.Translate, cancellationToken);

    /// <summary>
    /// Runs SQLite work synchronously while returning operational failures and cancellation through the Task.
    /// </summary>
    internal static Task<T> CompleteAsync<T>(Func<T> operation)
    {
        try
        {
            return Task.FromResult(operation());
        }
        catch (OperationCanceledException error)
        {
            var completion = new TaskCompletionSource<T>();
            completion.SetCanceled(error.CancellationToken);
            return completion.Task;
        }
        catch (Exception error)
        {
            return Task.FromException<T>(error);
        }
    }
}
