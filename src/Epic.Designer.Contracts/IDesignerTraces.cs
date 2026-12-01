namespace Epic.Designer.Contracts;

/// <summary>
/// Defines the Designer operations for traces.
/// </summary>
public interface IDesignerTraces
{
    /// <summary>
    /// Resolves the scenario's current steps, requirements and latest authorized evidence.
    /// </summary>
    Task<ScenarioTrace> ReadScenarioTraceAsync(Guid workspaceId, string domainId, string scenarioId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the requirements' active uses and each use's latest authorized evidence.
    /// </summary>
    Task<RequirementTrace> ReadRequirementAsync(Guid workspaceId, string requirementId, CancellationToken cancellationToken);
}
