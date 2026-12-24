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

    /// <summary>
    /// The name of the provider, for a reference that was recorded without a provider connection. Null otherwise, as
    /// are the members that follow.
    /// </summary>
    public string? Provider { get; init; }

    /// <summary>
    /// The base URL of the provider.
    /// </summary>
    public string? ServiceUrl { get; init; }

    /// <summary>
    /// The short key a person recognizes the work item by.
    /// </summary>
    public string? DisplayKey { get; init; }

    /// <summary>
    /// The web address of the work item.
    /// </summary>
    public string? Url { get; init; }

    /// <summary>
    /// The organization of the work item at its provider.
    /// </summary>
    public string? Organization { get; init; }

    /// <summary>
    /// When the work item was last linked.
    /// </summary>
    public DateTimeOffset? RecordedAtUtc { get; init; }

    /// <summary>
    /// Who linked the work item last, for a reference that was recorded without a provider connection. Null otherwise, and for a row that was stored before the name was kept.
    /// </summary>
    public string? RecordedBy { get; init; }
}
