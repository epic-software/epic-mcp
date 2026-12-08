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
    ProcessStep? FindStep(Guid workspaceId, Guid stepId);
}

/// <summary>
/// Resolves a requirement's shared wording.
/// </summary>
public interface IDesignerRequirementLookup
{
    /// <summary>
    /// Reads the shared wording of one requirement.
    /// </summary>
    Requirement? Requirement(Guid workspaceId, string id);
}

/// <summary>
/// Resolves the wording and applicability needed to edit or assess a requirement.
/// </summary>
public interface IDesignerRequirementLinkLookup : IDesignerRequirementLookup
{
    /// <summary>
    /// Reads a retained step and requirement pair.
    /// </summary>
    StepRequirement? Link(Guid workspaceId, Guid stepId, string requirementId);
}

/// <summary>
/// Resolves a source within its workspace.
/// </summary>
public interface IDesignerSourceLookup
{
    /// <summary>
    /// Resolves one source within the workspace.
    /// </summary>
    GitRepositorySource? Source(Guid workspaceId, Guid id);
}

/// <summary>
/// Resolves a scenario within its catalogue.
/// </summary>
public interface IDesignerScenarioLookup
{
    /// <summary>
    /// Reads one scenario in its workspace and domain.
    /// </summary>
    Scenario? Scenario(Guid workspaceId, string domainId, string id);
}

/// <summary>
/// Traverses the selected scenario hierarchy.
/// </summary>
public interface IDesignerHierarchyReader : IDesignerScenarioLookup
{

    /// <summary>
    /// Reads a single flow in the selected hierarchy.
    /// </summary>
    ProcessFlow? FindFlow(Guid workspaceId, string domainId, Guid id);

    /// <summary>
    /// Loads only the direct children of the requested parents.
    /// </summary>
    ProcessFlow[] ChildFlows(Guid workspaceId, string domainId, Guid[] parents);

    /// <summary>
    /// Reads directly owned steps in a hierarchy, including retired records.
    /// </summary>
    ProcessStep[] Steps(Guid workspaceId, string domainId, Guid[] flows, bool includeRetired);
}
