namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Keeps one hierarchy member and the optimistic version of its direct structure.
/// </summary>
internal sealed class FlowRow
{
    /// <summary>
    /// The workspace that owns the flow. Part of the key.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The domain the flow belongs to. Part of the key.
    /// </summary>
    public required string DomainId { get; init; }

    /// <summary>
    /// The identity of the flow. Part of the key.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// The name of the flow.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The flow that directly contains this one, or null for a root flow.
    /// </summary>
    public required Guid? ParentFlowId { get; init; }

    /// <summary>
    /// The position of the flow under its parent, from zero. Null exactly when the flow is a
    /// root.
    /// </summary>
    public required int? Position { get; init; }

    /// <summary>
    /// The version of the flow's direct structure that guards against concurrent edits.
    /// </summary>
    public required long StructureVersion { get; init; }
}
