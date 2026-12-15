using System.Text.Json;
using Epic.Index;
using Epic.Index.Data.EntityFramework.Constraints;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Maps provider and retained data faults at the Index boundary.
/// </summary>
internal static class IndexStorageFailures
{
    // SQLite names the table and the columns of a rejected unique index, not the index itself.
    private static readonly string s_pageOwnerViolation =
        $"UNIQUE constraint failed: {string.Join(", ", PageOwnerIndex.Columns.Select(column => $"{PageOwnerIndex.Table}.{column}"))}'";

    /// <summary>
    /// Restates a page that another dossier of the workspace has as the rule of the application, and reports an
    /// unavailable read or a write that failed before commit.
    /// </summary>
    internal static Exception? Translate(Exception error) =>
        IsPageOwnerViolation(error) ? DossierSaveRules.PageOfAnotherDossier(error)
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

    // A save that SQLite refused on the index of the owners of pages, and on no other unique index.
    private static bool IsPageOwnerViolation(Exception error) =>
        error is DbUpdateException { InnerException: SqliteException { SqliteExtendedErrorCode: 2067 } provider }
        && provider.Message.Contains(s_pageOwnerViolation, StringComparison.Ordinal);
}
