namespace Epic.Workspace.Data.Sql.Rows;

/// <summary>
/// Stores one workspace: its identity, the organization that owns it, its code and its display name.
/// </summary>
internal sealed class WorkspaceRow
{
    /// <summary>
    /// The workspace identity. The key.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The organization that owns the workspace. Checkouts and context bindings reference it together with the identity.
    /// </summary>
    public required Guid OrganizationId { get; init; }

    /// <summary>
    /// The code used in workspace URLs. Unique within the organization.
    /// </summary>
    public required string Code { get; init; }

    /// <summary>
    /// The display name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The checkouts assigned to the workspace.
    /// Empty unless a query included them or the registering operation filled them.
    /// </summary>
    public List<WorkspaceRepositoryRow> Checkouts { get; init; } = [];
}
