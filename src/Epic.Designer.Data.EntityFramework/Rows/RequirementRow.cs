namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Scopes one canonical requirement ID to the workspace that owns its wording.
/// </summary>
internal sealed class RequirementRow
{
    /// <summary>
    /// The workspace that owns the requirement. Part of the key.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The canonical identity of the requirement within its workspace. Part of the key.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The current wording of the requirement.
    /// </summary>
    public required string Description { get; init; }
}
