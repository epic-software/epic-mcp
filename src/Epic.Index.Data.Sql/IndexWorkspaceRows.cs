using Epic.Infra.Sqlite;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Defines the workspace ownership path and deletion order for the Index SQL model.
/// </summary>
internal static class IndexWorkspaceRows
{
    private const string DossierWorkspace = "(SELECT WorkspaceId FROM IndexDossiers WHERE DossierId = @.DossierId)";

    /// <summary>
    /// Lists dependents before their principals.
    /// </summary>
    internal static IReadOnlyList<WorkspaceOwnedTable> Tables { get; } =
    [
        new("IndexDossierSources"),
        new("IndexDossierPageLinks", "(SELECT WorkspaceId FROM IndexDossierRevisions WHERE RevisionId = @.RevisionId)"),
        new("IndexDossierRevisions"),
        new("IndexRecordingRevisions", DossierWorkspace),
        new("IndexStatementRevisions", DossierWorkspace),
        new("IndexRecordings", DossierWorkspace),
        new("IndexDossiers"),
        new("IndexSummaryRequests"),
        new("IndexUploadReceipts"),
        new("IndexDocumentPayloads"),
        new("IndexDocuments"),
        new("IndexFolders"),
        new("Indexes"),
    ];
}
