namespace Epic.Workspace.Data.Sql.Rows;

/// <summary>
/// Stores one workspace: its identity, the organization that owns it, its code, its display name and its folder.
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
    /// The folder that holds the workspace's managed repositories and worktrees, or null while none is chosen.
    /// It is judged again before a path below it leaves the adapter.
    /// </summary>
    public string? Folder { get; set; }

    /// <summary>
    /// The checkouts assigned to the workspace.
    /// Empty unless a query included them or the registering operation filled them.
    /// </summary>
    public List<WorkspaceRepositoryRow> Checkouts { get; init; } = [];
}
