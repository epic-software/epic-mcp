using System.Diagnostics;
using System.Text.Json;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Sql.Requests;
using Epic.Infra.Sqlite;
using Epic.Requests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Keeps Designer diagnostics and reconciliation messages at the storage boundary.
/// </summary>
/// <remarks>
/// The tool reports a write conflict without the rejected key or index, so the duplicate is logged here.
/// Other storage failures retain their cause for the caller's diagnostic boundary.
/// </remarks>
/// <param name="factory">Creates one context per operation.</param>
/// <param name="logger">Receives duplicate constraint failures, or null to log nothing.</param>
/// <param name="clock">Gives the time of the commit of a typed request, or null for the clock of the system.</param>
internal sealed class DesignerUnitOfWork(IDbContextFactory<DesignerDbContext> factory, ILogger<DesignerUnitOfWork>? logger = null,
    TimeProvider? clock = null)
{
    // The read-only mode applies to the snapshots of reads only. A write, and so a typed request, opens its own connection.
    private readonly SqliteUnitOfWork<DesignerDbContext> _work = new(factory, QueryTrackingBehavior.NoTracking, readOnly: true);
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    // The one deliberate ambient state of this storage: the open write of the typed request that runs in this asynchronous
    // flow, or null. RequestAsync sets it around the operation of a request only, so it flows into the calls that the
    // operation awaits and into nothing that was started before, and it is null again when the operation ends, also when it
    // fails. A field of the instance keeps the requests of one database apart from those of another.
    private readonly AsyncLocal<DesignerRequestUnit?> _request = new();

    /// <summary>
    /// Reads Designer rows in a read-only snapshot, or inside the write of the typed request that runs in this flow.
    /// </summary>
    internal Task<T> ReadAsync<T>(Func<DesignerDbContext, Task<T>> read, CancellationToken cancellationToken) =>
        _request.Value is { } request
            ? request.ReadAsync(read, Translate, cancellationToken)
            : _work.ReadAsync(read, error => Translate(error, SqliteOperationPhase.BeforeCommit), cancellationToken);

    /// <summary>
    /// Runs the edit under the writer lock, or inside the write of the typed request that runs in this flow, which
    /// commits it.
    /// </summary>
    internal Task<T> WriteAsync<T>(Func<DesignerDbContext, Task<T>> write, CancellationToken cancellationToken) =>
        _request.Value is { } request
            ? request.WriteAsync(write, Translate, cancellationToken)
            : _work.WriteAsync(async db =>
            {
                T result = await write(db).ConfigureAwait(false);
                return new SqliteWrite<T>(result, db.ChangeTracker.HasChanges());
            }, Translate, cancellationToken);

    /// <summary>
    /// Runs one operation of a Designer service as a typed request, in one write with the row of the request.
    /// </summary>
    /// <remarks>See <see cref="IDesignerRequestStore.RunAsync{T}"/>.</remarks>
    /// <typeparam name="T">The type of what the operation returns.</typeparam>
    /// <param name="request">What the record keeps of the request.</param>
    /// <param name="budget">The budget of the effect.</param>
    /// <param name="workspaceId">The workspace the request writes in.</param>
    /// <param name="operation">Calls one operation of a Designer service.</param>
    /// <param name="made">Names what the request made from what the operation returned.</param>
    /// <param name="cancellationToken">Ends the request before its commit.</param>
    /// <returns>What became of the request.</returns>
    internal async Task<DesignerRequestWrite<T>> RequestAsync<T>(RequestEntry request, RequestBudget budget, Guid workspaceId,
        Func<CancellationToken, Task<T>> operation, Func<T, RequestMade> made, CancellationToken cancellationToken)
    {
        if (_request.Value is not null)
        {
            // The write of the request holds the writer lock, so a second one would wait for itself.
            throw new InvalidOperationException("A Designer request cannot run inside the operation of another.");
        }

        T? value = default;
        // Designer refuses a request with an exception of its services, so the module has no reasons of its own, and its
        // tables keep no trace of a request ID: the record of requests alone answers a repeat.
        RequestWrite<NoRefusal> written = await new RequestWriter<DesignerDbContext>(_work, clock ?? TimeProvider.System)
            .WriteAsync<NoRefusal>(request, budget, () => workspaceId, trace: null, async db =>
            {
                value = await JoinAsync(db, operation, cancellationToken).ConfigureAwait(false);
                return new RequestStaging<NoRefusal>.Staged(made(value));
            }, Translate, cancellationToken).ConfigureAwait(false);
        return written switch
        {
            RequestWrite<NoRefusal>.Committed { Repeated: true } repeat => new DesignerRequestWrite<T>.Committed(repeat.Made, true, default),
            RequestWrite<NoRefusal>.Committed committed => new DesignerRequestWrite<T>.Committed(committed.Made, false, value),
            RequestWrite<NoRefusal>.Reused => new DesignerRequestWrite<T>.Reused(),
            RequestWrite<NoRefusal>.Damaged damaged => throw Unavailable(damaged.Cause),
            RequestWrite<NoRefusal>.Refused => throw new UnreachableException("A Designer request is never refused by a reason.")
        };
    }

    // Runs the operation with its store calls joined to the write of the request.
    private async Task<T> JoinAsync<T>(DesignerDbContext db, Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        var unit = new DesignerRequestUnit(db);
        _request.Value = unit;
        try
        {
            T value = await operation(cancellationToken).ConfigureAwait(false);
            unit.ThrowIfSaveFailed();
            return value;
        }
        finally
        {
            _request.Value = null;
        }
    }

    private static DesignerStorageException Unavailable(Exception? cause) =>
        new("Designer storage is temporarily unavailable.", false, cause);

    private Exception? Translate(Exception error, SqliteOperationPhase phase)
    {
        if (phase == SqliteOperationPhase.Commit)
        {
            if (!SqliteFailures.IsCommitFailure(error))
            {
                return null;
            }

            return new DesignerStorageException("The Designer commit could not be confirmed. Read the stored state before retrying.", true, error);
        }

        if (SqliteFailures.IsConcurrencyConflict(error))
        {
            return new DesignerConflictException("The model changed. Reload it before editing.", error);
        }

        if (error is DbUpdateException && SqliteFailures.IsUniqueConstraint(error))
        {
            DesignerStorageLog.Duplicate(_logger, error);
            return new DesignerConflictException("The Designer record conflicts with retained data.", error);
        }

        if (!SqliteFailures.IsStorageFailure(error) && error is not JsonException)
        {
            return null;
        }

        return Unavailable(error);
    }

    /// <summary>
    /// The reasons of Designer to refuse a typed request by a result: none, it refuses with exceptions.
    /// </summary>
    private enum NoRefusal
    {
    }
}

/// <summary>
/// Holds the log entries of a failed Designer storage operation.
/// </summary>
internal static partial class DesignerStorageLog
{
    /// <summary>
    /// Logs the rejected key or index behind a conflict with retained data.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Information, Message = "A Designer write was rejected as a duplicate of retained data.")]
    internal static partial void Duplicate(ILogger logger, Exception error);
}
