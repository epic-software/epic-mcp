using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Projects a trace from a single local snapshot.
/// </summary>
public interface IDesignerTraceReader : IDesignerHierarchyReader, IDesignerRequirementLookup, IDesignerRequirementWorkItemReader
{
    /// <summary>
    /// Finds active steps across the workspace that adopt this requirement.
    /// </summary>
    ProcessStep[] StepsForRequirement(Guid workspaceId, string requirementId);

    /// <summary>
    /// Lists requirements available for reuse.
    /// </summary>
    Requirement[] Requirements(Guid workspaceId, string[]? ids = null);

    /// <summary>
    /// Reads retained links for the selected steps.
    /// </summary>
    StepRequirement[] Links(Guid workspaceId, Guid[] steps);

    /// <summary>
    /// Lists hosted source registrations owned by the workspace.
    /// </summary>
    GitRepositorySource[] Sources(Guid workspaceId, Guid[]? ids = null);

    /// <summary>
    /// Reads the latest assessment for each active step requirement, source and ref.
    /// </summary>
    AssessmentRecord[] LatestUpdates(Guid workspaceId, Guid[] steps, string? requirementId = null);
}
