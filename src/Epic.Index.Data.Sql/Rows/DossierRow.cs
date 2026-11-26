namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Binds a dossier identity to one workspace index independently of its revisions.
/// </summary>
internal sealed class DossierRow
{
    /// <summary>
    /// The identity of the dossier.
    /// </summary>
    public required Guid DossierId { get; init; }

    /// <summary>
    /// The workspace of the index that holds the dossier.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The key of the index that holds the dossier.
    /// </summary>
    public required string IndexKey { get; init; }
}
