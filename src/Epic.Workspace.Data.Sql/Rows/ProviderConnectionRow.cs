using Epic.Workspace.Domain;


namespace Epic.Workspace.Data.Sql.Rows;

/// <summary>
/// Stores one provider endpoint of an organization, which hosted remotes refer to.
/// </summary>

internal sealed class ProviderConnectionRow
{
    /// <summary>
    /// The identity of the endpoint. The key.
    /// </summary>
    public required Guid ConnectionId { get; init; }

    /// <summary>
    /// The organization that owns the endpoint. Remotes reference it together with the identity.
    /// </summary>
    public required Guid OrganizationId { get; init; }

    /// <summary>
    /// The provider. Stored under frozen names.
    /// </summary>
    public required RemoteProvider Provider { get; init; }

    /// <summary>
    /// The address of the provider service. Unique per organization and provider.
    /// </summary>
    public required string ServiceUrl { get; init; }
}
