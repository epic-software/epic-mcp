namespace Epic.Workspace.Data.Sql.Rows;

/// <summary>
/// Stores that one workspace uses one provider endpoint of its organization.
/// </summary>
/// <remarks>
/// An endpoint is stored once per organization, so that every hosted remote on it refers to one identity.
/// A workspace sees and uses an endpoint only through a row of this table.
/// </remarks>
internal sealed class WorkspaceProviderConnectionRow
{
    /// <summary>
    /// The workspace that uses the endpoint. Part of the key.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The identity of the endpoint. Part of the key.
    /// </summary>
    public required Guid ConnectionId { get; init; }

    /// <summary>
    /// The organization that owns both the workspace and the endpoint.
    /// </summary>
    public required Guid OrganizationId { get; init; }
}
