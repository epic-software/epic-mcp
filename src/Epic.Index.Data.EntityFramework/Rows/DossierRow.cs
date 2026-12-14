namespace Epic.Index.Data.EntityFramework.Rows;

/// <summary>
/// Binds a dossier identity to one workspace index independently of its revisions.
/// </summary>
internal sealed class DossierRow
{
    /// <summary>
    /// The storage identity used by the dossier's pins.
    /// </summary>
    public required Guid DossierRowId { get; init; }

    /// <summary>
    /// The caller's dossier identity within the owning workspace.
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
