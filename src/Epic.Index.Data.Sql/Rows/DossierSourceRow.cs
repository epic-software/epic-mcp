namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Limits source reads to uploads attached to the selected composition and index.
/// </summary>
internal sealed class DossierSourceRow
{
    /// <summary>
    /// The saved composition that attaches the document.
    /// </summary>
    public required Guid RevisionId { get; init; }

    /// <summary>
    /// The workspace of the index that holds the document.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The key of the index that holds the document.
    /// </summary>
    public required string IndexKey { get; init; }

    /// <summary>
    /// The attached document.
    /// </summary>
    public required string DocumentId { get; init; }
}
