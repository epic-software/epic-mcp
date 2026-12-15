using Epic.Index.Data.EntityFramework.Rows;

namespace Epic.Index.Data.EntityFramework.Constraints;

/// <summary>
/// Names the unique index that keeps each page in one dossier of a workspace.
/// </summary>
/// <remarks>
/// A storage recognises a violation of this index in the error of its own database, by these names, and answers it
/// with <see cref="DossierSaveRules.PageOfAnotherDossier"/>, the same refusal as the rule of the application. Any
/// other unique violation keeps the answer the storage gives it.
/// </remarks>
public static class PageOwnerIndex
{
    /// <summary>
    /// The table of the pages.
    /// </summary>
    public const string Table = "IndexRecordings";

    /// <summary>
    /// The name of the index in the database.
    /// </summary>
    public const string Name = "IX_IndexRecordings_WorkspaceId_RecordingId";

    /// <summary>
    /// The columns of the index, in their order: the workspace, then the page.
    /// </summary>
    public static IReadOnlyList<string> Columns { get; } = [nameof(DossierRecordingRow.WorkspaceId), nameof(DossierRecordingRow.RecordingId)];
}
