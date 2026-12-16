namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Constrains a reference to the scenario's workspace and domain.
/// </summary>
internal sealed class ScenarioWorkItemRow
{
    /// <summary>
    /// The workspace that owns the scenario and the reference. Part of the key.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The domain of the scenario. Part of the key.
    /// </summary>
    public required string DomainId { get; init; }

    /// <summary>
    /// The scenario the work item is linked to. Part of the key.
    /// </summary>
    public required string ScenarioId { get; init; }

    /// <summary>
    /// The work item reference that is linked. Part of the key.
    /// </summary>
    public required Guid WorkItemReferenceId { get; init; }
}
