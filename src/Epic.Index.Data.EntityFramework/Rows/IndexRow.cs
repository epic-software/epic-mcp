namespace Epic.Index.Data.EntityFramework.Rows;

/// <summary>
/// Identifies an index within its owning workspace.
/// </summary>
internal sealed class IndexRow
{
    /// <summary>
    /// The workspace that owns the index.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The key of the index, unique within its workspace.
    /// </summary>
    public required string IndexKey { get; init; }

    /// <summary>
    /// The title shown for the index.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// The description of the index.
    /// </summary>
    public required string Description { get; init; }
}
