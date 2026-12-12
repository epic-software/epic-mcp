using System.Text.Json;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Applies the Workspace connection and failure contracts to each operation.
/// </summary>
internal sealed class WorkspaceUnitOfWork(IDbContextFactory<WorkspaceDbContext> factory)
{
    private readonly SqliteUnitOfWork<WorkspaceDbContext> _work = new(factory, QueryTrackingBehavior.NoTrackingWithIdentityResolution, readOnly: true);

    /// <summary>
    /// Reads an identity-resolved snapshot without keeping a pooled read-only handle.
    /// </summary>
    internal T Read<T>(Func<WorkspaceDbContext, T> read, CancellationToken cancellationToken) =>
        _work.Read(read, error => IsStorageFailure(error)
            ? new WorkspaceStorageException(false, error, readFailure: true)
            : null, cancellationToken);

    /// <summary>
    /// Commits the staged Workspace rows after checking retained state under the writer lock.
    /// </summary>
    internal T Write<T>(Func<WorkspaceDbContext, T> write, CancellationToken cancellationToken) =>
        _work.Write(db =>
        {
            T result = write(db);
            return new SqliteWrite<T>(result, db.ChangeTracker.HasChanges());
        }, Translate, cancellationToken);

    private static Exception? Translate(Exception error, SqliteOperationPhase phase)
    {
        bool committing = phase == SqliteOperationPhase.Commit;
        if (!committing && SqliteFailures.IsWorkspaceDeletionConflict(error))
        {
            return new WorkspaceDeletionException(WorkspaceDeletionFailure.Busy, SqliteFailures.WorkspaceDeletionGuardMessage, error);
        }

        return (committing ? SqliteFailures.IsCommitFailure(error) : IsStorageFailure(error))
            ? new WorkspaceStorageException(committing, error)
            : null;
    }

    private static bool IsStorageFailure(Exception error) => SqliteFailures.IsStorageFailure(error) || error is JsonException;
}
