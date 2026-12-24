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
    Task<ProcessStep[]> StepsForRequirementAsync(Guid workspaceId, string requirementId, CancellationToken cancellationToken);

    /// <summary>
    /// Lists requirements available for reuse. Null for <paramref name="ids"/> lists them all.
    /// </summary>
    Task<Requirement[]> RequirementsAsync(Guid workspaceId, string[]? ids, CancellationToken cancellationToken);

    /// <summary>
    /// Reads retained links for the selected steps.
    /// </summary>
    Task<StepRequirement[]> LinksAsync(Guid workspaceId, Guid[] steps, CancellationToken cancellationToken);

    /// <summary>
    /// Lists hosted source registrations owned by the workspace. Null for <paramref name="ids"/> lists them all.
    /// </summary>
    Task<GitRepositorySource[]> SourcesAsync(Guid workspaceId, Guid[]? ids, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the latest assessment for each active step requirement, source and ref. Null for
    /// <paramref name="requirementId"/> reads them for every requirement of the steps. With <paramref name="most"/> it reads
    /// at most that many, those recorded last.
    /// </summary>
    Task<AssessmentRecord[]> LatestUpdatesAsync(Guid workspaceId, Guid[] steps, string? requirementId, int? most, CancellationToken cancellationToken);
}
