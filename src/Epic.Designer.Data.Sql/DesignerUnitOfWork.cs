using System.Text.Json;
using Epic.Designer.Contracts;
using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Keeps Designer diagnostics and reconciliation messages at the storage boundary.
/// </summary>
internal sealed class DesignerUnitOfWork(IDbContextFactory<DesignerDbContext> factory, ILogger<DesignerUnitOfWork>? logger = null)
{
    private readonly SqliteUnitOfWork<DesignerDbContext> _work = new(factory, QueryTrackingBehavior.NoTracking, readOnly: true);
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    /// <summary>
    /// Reads Designer rows in a read-only snapshot.
    /// </summary>
    internal T Read<T>(Func<DesignerDbContext, T> read, CancellationToken cancellationToken) =>
        _work.Read(read, error => Translate(error, SqliteOperationPhase.BeforeCommit), cancellationToken);

    /// <summary>
    /// Runs the edit under the writer lock.
    /// </summary>
    internal T Write<T>(Func<DesignerDbContext, T> write, CancellationToken cancellationToken) =>
        _work.Write(db =>
        {
            T result = write(db);
            return new SqliteWrite<T>(result, db.ChangeTracker.HasChanges());
        }, Translate, cancellationToken);

    private Exception? Translate(Exception error, SqliteOperationPhase phase)
    {
        if (phase == SqliteOperationPhase.Commit)
        {
            if (!SqliteFailures.IsCommitFailure(error))
            {
                return null;
            }

            DesignerStorageLog.CommitUnknown(_logger, error);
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

        DesignerStorageLog.Unavailable(_logger, error);
        return new DesignerStorageException("Designer storage is temporarily unavailable.", false, error);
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

    /// <summary>
    /// Logs a failure that came after the commit was attempted, so its outcome is unknown.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Error, Message = "A Designer commit could not be confirmed.")]
    internal static partial void CommitUnknown(ILogger logger, Exception error);

    /// <summary>
    /// Logs a failure that came before the commit, so nothing was written.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "A Designer storage operation failed before its commit.")]
    internal static partial void Unavailable(ILogger logger, Exception error);
}
