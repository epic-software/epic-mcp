namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Limits source reads to uploads attached to the selected composition and index.
/// </summary>
internal sealed record DossierSourceRow(string RevisionId, string WorkspaceId, string IndexKey, string DocumentId);
