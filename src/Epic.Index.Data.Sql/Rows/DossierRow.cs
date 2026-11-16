namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Binds a dossier identity to one workspace index independently of its revisions.
/// </summary>
internal sealed record DossierRow(string DossierId, string WorkspaceId, string IndexKey);
