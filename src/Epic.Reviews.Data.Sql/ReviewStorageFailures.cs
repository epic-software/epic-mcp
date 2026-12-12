using System.Text.Json;
using Epic.Infra.Sqlite;
using Epic.Reviews.Contracts;
using Epic.Workspace.Contracts;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Keeps review conflicts and reconciliation messages independent of SQLite's result codes.
/// </summary>
internal static class ReviewStorageFailures
{
    private const string UnavailableMessage = "The review store is unavailable or contains invalid data.";
    private const string ConflictMessage = "The review was changed by another writer. Reload it and try again.";

    /// <summary>
    /// Translates a failure before a commit was attempted.
    /// </summary>
    internal static Exception? Translate(Exception error)
    {
        if (SqliteFailures.IsWorkspaceDeletionConflict(error))
        {
            return new ReviewConflictException(SqliteFailures.WorkspaceDeletionGuardMessage, error);
        }

        if (SqliteFailures.IsConcurrencyConflict(error))
        {
            return new ReviewConflictException(ConflictMessage, error);
        }

        return SqliteFailures.IsStorageFailure(error) || error is JsonException or WorkspaceStorageException { OutcomeUnknown: false }
            ? new ReviewStorageException(ReviewStorageFailure.Unavailable, UnavailableMessage, error)
            : null;
    }

    /// <summary>
    /// Preserves the distinction between an optimistic race and a commit that requires reconciliation.
    /// </summary>
    internal static Exception? TranslateWrite(Exception error, SqliteOperationPhase phase, string uncertainMessage, bool optimistic = false)
    {
        if (phase == SqliteOperationPhase.Commit)
        {
            return SqliteFailures.IsCommitFailure(error)
                ? new ReviewStorageException(ReviewStorageFailure.OutcomeUnknown, uncertainMessage, error)
                : null;
        }

        return optimistic && SqliteFailures.IsUniqueConstraint(error)
            ? new ReviewConflictException(ConflictMessage, error)
            : Translate(error);
    }
}
