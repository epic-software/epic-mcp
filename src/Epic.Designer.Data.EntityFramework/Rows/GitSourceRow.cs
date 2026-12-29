namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Keeps the provider-owned repository identity separate from Workspace checkouts.
/// </summary>
internal sealed class GitSourceRow
{
    /// <summary>
    /// The identity of the source. The key.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// The workspace that owns the source.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The provider endpoint that hosts the repository.
    /// </summary>
    public required Guid ProviderConnectionId { get; init; }

    /// <summary>
    /// The name of the provider that hosts the repository.
    /// </summary>
    public required string Provider { get; init; }

    /// <summary>
    /// The organization of the repository at its provider.
    /// </summary>
    public required string ProviderOrganization { get; init; }

    /// <summary>
    /// The provider's own stable identity of the repository. Unique per workspace, endpoint and
    /// provider.
    /// </summary>
    public required string NativeRepositoryId { get; init; }

    /// <summary>
    /// The locator that routes requests to the repository at its provider.
    /// </summary>
    public required string RepositoryLocator { get; init; }

    /// <summary>
    /// The name of the repository at its provider.
    /// </summary>
    public required string RepositoryName { get; init; }

    /// <summary>
    /// The base URL of the provider, for a source that was registered without a provider connection. Null otherwise.
    /// </summary>
    public string? ServiceUrl { get; init; }

    /// <summary>
    /// When the source got its labels, for a source that was registered without a provider connection. Null otherwise.
    /// </summary>
    public DateTimeOffset? RecordedAtUtc { get; init; }

    /// <summary>
    /// Who registered the source with its labels, for a source that was registered without a provider connection. Null otherwise, and for a row that was stored before the name was kept.
    /// </summary>
    public string? RecordedBy { get; init; }
}
