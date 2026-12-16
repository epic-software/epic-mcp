namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Constrains a reference to the requirement's workspace.
/// </summary>
internal sealed class RequirementWorkItemRow
{
    /// <summary>
    /// The workspace that owns the requirement and the reference. Part of the key.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The requirement the work item is linked to. Part of the key.
    /// </summary>
    public required string RequirementId { get; init; }

    /// <summary>
    /// The work item reference that is linked. Part of the key.
    /// </summary>
    public required Guid WorkItemReferenceId { get; init; }
}
