using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Looks up the step that owns applicability or evidence.
/// </summary>
public interface IDesignerStepLookup
{
    /// <summary>
    /// Resolves a step within its workspace.
    /// </summary>
    Task<ProcessStep?> FindStepAsync(Guid workspaceId, Guid stepId, CancellationToken cancellationToken);
}

/// <summary>
/// Resolves a requirement's shared wording.
/// </summary>
public interface IDesignerRequirementLookup
{
    /// <summary>
    /// Reads the shared wording of one requirement.
    /// </summary>
    Task<Requirement?> RequirementAsync(Guid workspaceId, string id, CancellationToken cancellationToken);
}

/// <summary>
/// Resolves the wording and applicability needed to edit or assess a requirement.
/// </summary>
public interface IDesignerRequirementLinkLookup : IDesignerRequirementLookup
{
    /// <summary>
    /// Reads a retained step and requirement pair.
    /// </summary>
    Task<StepRequirement?> LinkAsync(Guid workspaceId, Guid stepId, string requirementId, CancellationToken cancellationToken);
}

/// <summary>
/// Resolves a source within its workspace.
/// </summary>
public interface IDesignerSourceLookup
{
    /// <summary>
    /// Resolves one source within the workspace.
    /// </summary>
    Task<GitRepositorySource?> SourceAsync(Guid workspaceId, Guid id, CancellationToken cancellationToken);
}

/// <summary>
/// Resolves a scenario within its catalogue.
/// </summary>
public interface IDesignerScenarioLookup
{
    /// <summary>
    /// Reads one scenario in its workspace and domain.
    /// </summary>
    Task<Scenario?> ScenarioAsync(Guid workspaceId, string domainId, string id, CancellationToken cancellationToken);
}

/// <summary>
/// Traverses the selected scenario hierarchy.
/// </summary>
public interface IDesignerHierarchyReader : IDesignerScenarioLookup
{

    /// <summary>
    /// Reads a single flow in the selected hierarchy.
    /// </summary>
    Task<ProcessFlow?> FindFlowAsync(Guid workspaceId, string domainId, Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Loads only the direct children of the requested parents.
    /// </summary>
    Task<ProcessFlow[]> ChildFlowsAsync(Guid workspaceId, string domainId, Guid[] parents, CancellationToken cancellationToken);

    /// <summary>
    /// Reads directly owned steps in a hierarchy, including retired records.
    /// </summary>
    Task<ProcessStep[]> StepsAsync(Guid workspaceId, string domainId, Guid[] flows, bool includeRetired, CancellationToken cancellationToken);
}
