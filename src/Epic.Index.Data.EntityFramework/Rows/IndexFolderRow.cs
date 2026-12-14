namespace Epic.Index.Data.EntityFramework.Rows;

/// <summary>
/// Retains a case-insensitive folder name inside an index.
/// </summary>
internal sealed class IndexFolderRow
{
    /// <summary>
    /// The identity of the folder.
    /// </summary>
    public required Guid FolderId { get; init; }

    /// <summary>
    /// The workspace of the index that holds the folder.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The key of the index that holds the folder.
    /// </summary>
    public required string IndexKey { get; init; }

    /// <summary>
    /// The folder name as it was admitted.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The name in its key form, which keeps it unique within the index without regard to case.
    /// </summary>
    public required string NameKey { get; init; }
}
