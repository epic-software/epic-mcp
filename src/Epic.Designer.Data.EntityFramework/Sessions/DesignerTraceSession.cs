using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.EntityFramework.Sessions;

/// <summary>
/// Serves the trace port inside one operation context.
/// </summary>
/// <param name="db">The operation-owned context.</param>
public sealed class DesignerTraceSession(DbContext db) : IDesignerTraceReader
{
    private readonly DesignerProcessesSession _processes = new(db);
    private readonly DesignerRequirementsSession _requirements = new(db);
    private readonly DesignerSourcesSession _sources = new(db);
    private readonly DesignerEvidenceSession _evidence = new(db);
    private readonly DesignerWorkItemSession _workItems = new(db);

    /// <inheritdoc />
    public (string RequirementId, WorkItemReference Reference)[] RequirementWorkItems(Guid workspaceId, string[] requirementIds) =>
        _workItems.RequirementWorkItems(workspaceId, requirementIds);

    /// <inheritdoc />
    public Scenario? Scenario(Guid workspaceId, string domainId, string id) =>
        _processes.Scenario(workspaceId, domainId, id);

    /// <inheritdoc />
    public ProcessFlow? FindFlow(Guid workspaceId, string domainId, Guid id) =>
        _processes.FindFlow(workspaceId, domainId, id);

    /// <inheritdoc />
    public ProcessFlow[] ChildFlows(Guid workspaceId, string domainId, Guid[] parents) =>
        _processes.ChildFlows(workspaceId, domainId, parents);

    /// <inheritdoc />
    public ProcessStep[] Steps(Guid workspaceId, string domainId, Guid[] flows, bool includeRetired) =>
        _processes.Steps(workspaceId, domainId, flows, includeRetired);

    /// <inheritdoc />
    public ProcessStep[] StepsForRequirement(Guid workspaceId, string requirementId) =>
        _requirements.StepsForRequirement(workspaceId, requirementId);

    /// <inheritdoc />
    public Requirement[] Requirements(Guid workspaceId, string[]? ids) =>
        _requirements.Requirements(workspaceId, ids);

    /// <inheritdoc />
    public StepRequirement[] Links(Guid workspaceId, Guid[] steps) =>
        _requirements.Links(workspaceId, steps);

    /// <inheritdoc />
    public Requirement? Requirement(Guid workspaceId, string id) =>
        _requirements.Requirement(workspaceId, id);

    /// <inheritdoc />
    public GitRepositorySource[] Sources(Guid workspaceId, Guid[]? ids) =>
        _sources.Sources(workspaceId, ids);

    /// <inheritdoc />
    public AssessmentRecord[] LatestUpdates(Guid workspaceId, Guid[] steps, string? requirementId) =>
        _evidence.LatestUpdates(workspaceId, steps, requirementId);
}
