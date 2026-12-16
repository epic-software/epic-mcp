namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Stores the verified native identity and latest title admitted on link.
/// </summary>
internal sealed class WorkItemReferenceRow
{
    /// <summary>
    /// The workspace that owns the reference. Part of the key.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The identity of the reference. Part of the key.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// The provider endpoint that hosts the work item.
    /// </summary>
    public required Guid ProviderConnectionId { get; init; }

    /// <summary>
    /// The provider's own identity of the work item. Unique per workspace and endpoint.
    /// </summary>
    public required string ExternalId { get; init; }

    /// <summary>
    /// The title of the work item as it was last admitted on a link.
    /// </summary>
    public required string Title { get; init; }
}
