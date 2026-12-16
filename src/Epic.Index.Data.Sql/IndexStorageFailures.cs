using System.Text.Json;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Maps provider and retained data faults at the Index boundary.
/// </summary>
internal static class IndexStorageFailures
{
    /// <summary>
    /// Reports an unavailable read or a write that failed before commit.
    /// </summary>
    internal static Exception? Translate(Exception error) =>
        SqliteFailures.IsWorkspaceDeletionConflict(error) ? new IndexConflictException(SqliteFailures.WorkspaceDeletionGuardMessage)
        : SqliteFailures.IsStorageFailure(error) || error is JsonException or WorkspaceStorageException { OutcomeUnknown: false }
            ? new IndexStorageException("Epic could not access or update the Index database.", error)
            : null;

    /// <summary>
    /// Gives the caller the identity needed to reconcile an attempted commit.
    /// </summary>
    internal static Exception? Translate(Exception error, SqliteOperationPhase phase, string reconciliation) =>
        phase == SqliteOperationPhase.Commit
            ? SqliteFailures.IsCommitFailure(error) ? new IndexCommitUnknownException(reconciliation, error) : null
            : Translate(error);
}
