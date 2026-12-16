namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Retains applicability through unlinking so review history keeps its owner.
/// </summary>
internal sealed class StepRequirementRow
{
    /// <summary>
    /// The workspace that owns the step and the requirement. Part of the key.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The step that adopts the requirement. Part of the key.
    /// </summary>
    public required Guid StepId { get; init; }

    /// <summary>
    /// The requirement the step adopts. Part of the key.
    /// </summary>
    public required string RequirementId { get; init; }

    /// <summary>
    /// The moment the step stopped adopting the requirement, or null while it applies. Stored as
    /// UTC ticks.
    /// </summary>
    public required DateTimeOffset? UnlinkedAtUtc { get; init; }
}
