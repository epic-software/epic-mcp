using System.Diagnostics.CodeAnalysis;

namespace Epic.Workspace.Data.Sql.Rows;

/// <summary>
/// Stores one provider endpoint of an organization, which hosted remotes refer to.
/// </summary>
/// <remarks>This adapter neither reads nor writes the rows. The table is mapped for the keys that remotes reference.</remarks>
[SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes",
    Justification = "The type exists for the EF Core model. Nothing in this adapter reads or writes the table.")]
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
    public required string Provider { get; init; }

    /// <summary>
    /// The address of the provider service. Unique per organization and provider.
    /// </summary>
    public required string ServiceUrl { get; init; }
}
