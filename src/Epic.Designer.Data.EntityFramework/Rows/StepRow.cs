namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Keeps step identity and history with the owning flow.
/// </summary>
internal sealed class StepRow
{
    /// <summary>
    /// The workspace that owns the step. Part of the key.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The domain of the flow that owns the step.
    /// </summary>
    public required string DomainId { get; init; }

    /// <summary>
    /// The identity of the step. Part of the key.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    /// The flow that directly owns the step.
    /// </summary>
    public required Guid ProcessFlowId { get; init; }

    /// <summary>
    /// The short label of the step.
    /// </summary>
    public required string Label { get; init; }

    /// <summary>
    /// The authored description of the step.
    /// </summary>
    public required string Description { get; init; }

    /// <summary>
    /// The position of the step in its flow, from zero.
    /// </summary>
    public required int Position { get; init; }

    /// <summary>
    /// The moment the step was retired, or null while it is active. Stored as UTC ticks.
    /// </summary>
    public required DateTimeOffset? RetiredAtUtc { get; init; }
}
