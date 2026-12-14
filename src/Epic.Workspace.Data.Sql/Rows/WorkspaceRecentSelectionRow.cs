namespace Epic.Workspace.Data.Sql.Rows;

/// <summary>
/// Stores the workspace that one host account selected most recently.
/// </summary>
/// <remarks>
/// The organization and the authority form the key. The empty authority stands for the installation
/// itself, for a host that supplies no context; the domain admits no blank authority, so it cannot collide.
/// </remarks>
internal sealed class WorkspaceRecentSelectionRow
{
    /// <summary>
    /// The organization the selection belongs to. Part of the key.
    /// </summary>
    public required Guid OrganizationId { get; init; }

    /// <summary>
    /// The provider and account namespace, or empty for the installation. Part of the key.
    /// </summary>
    public required string Authority { get; init; }

    /// <summary>
    /// The workspace selected most recently. A later selection replaces it.
    /// </summary>
    public required Guid WorkspaceId { get; set; }
}
