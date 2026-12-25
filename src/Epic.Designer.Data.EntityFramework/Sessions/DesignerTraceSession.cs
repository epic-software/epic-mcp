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
    public Task<(string RequirementId, WorkItemReference Reference)[]> RequirementWorkItemsAsync(Guid workspaceId, string[] requirementIds, int? most,
        CancellationToken cancellationToken) =>
        _workItems.RequirementWorkItemsAsync(workspaceId, requirementIds, most, cancellationToken);

    /// <inheritdoc />
    public Task<Scenario?> ScenarioAsync(Guid workspaceId, string domainId, string id, CancellationToken cancellationToken) =>
        _processes.ScenarioAsync(workspaceId, domainId, id, cancellationToken);

    /// <inheritdoc />
    public Task<ProcessFlow?> FindFlowAsync(Guid workspaceId, string domainId, Guid id, CancellationToken cancellationToken) =>
        _processes.FindFlowAsync(workspaceId, domainId, id, cancellationToken);

    /// <inheritdoc />
    public Task<ProcessFlow[]> ChildFlowsAsync(Guid workspaceId, string domainId, Guid[] parents, CancellationToken cancellationToken) =>
        _processes.ChildFlowsAsync(workspaceId, domainId, parents, cancellationToken);

    /// <inheritdoc />
    public Task<ProcessStep[]> StepsAsync(Guid workspaceId, string domainId, Guid[] flows, bool includeRetired, CancellationToken cancellationToken) =>
        _processes.StepsAsync(workspaceId, domainId, flows, includeRetired, cancellationToken);

    /// <inheritdoc />
    public Task<ProcessStep[]> StepsForRequirementAsync(Guid workspaceId, string requirementId, CancellationToken cancellationToken) =>
        _requirements.StepsForRequirementAsync(workspaceId, requirementId, cancellationToken);

    /// <inheritdoc />
    public Task<Requirement[]> RequirementsAsync(Guid workspaceId, string[]? ids, CancellationToken cancellationToken) =>
        _requirements.RequirementsAsync(workspaceId, ids, cancellationToken);

    /// <inheritdoc />
    public Task<StepRequirement[]> LinksAsync(Guid workspaceId, Guid[] steps, CancellationToken cancellationToken) =>
        _requirements.LinksAsync(workspaceId, steps, cancellationToken);

    /// <inheritdoc />
    public Task<Requirement?> RequirementAsync(Guid workspaceId, string id, CancellationToken cancellationToken) =>
        _requirements.RequirementAsync(workspaceId, id, cancellationToken);

    /// <inheritdoc />
    public Task<GitRepositorySource[]> SourcesAsync(Guid workspaceId, Guid[]? ids, CancellationToken cancellationToken) =>
        _sources.SourcesAsync(workspaceId, ids, cancellationToken);

    /// <inheritdoc />
    public Task<AssessmentRecord[]> LatestUpdatesAsync(Guid workspaceId, Guid[] steps, string? requirementId, int? most,
        CancellationToken cancellationToken) =>
        _evidence.LatestUpdatesAsync(workspaceId, steps, requirementId, most, cancellationToken);
}
