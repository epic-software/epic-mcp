namespace Epic.Designer.Contracts;

/// <summary>
/// Previews and commits a new scenario as one use case.
/// </summary>
public interface IDesignerScenarioCreation
{
    /// <summary>
    /// Validates and projects a proposed creation using a read snapshot.
    /// </summary>
    Task<ScenarioCreationPreview> PreviewAsync(ScenarioCreationPlan plan, CancellationToken cancellationToken);

    /// <summary>
    /// Commits the complete creation or returns the original receipt for an exact retry.
    /// </summary>
    Task<ScenarioCreationReceipt> CreateAsync(ScenarioCreationPlan plan, Guid idempotencyKey, CancellationToken cancellationToken);
}
