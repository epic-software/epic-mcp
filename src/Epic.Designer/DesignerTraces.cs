using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Projects a scenario or requirement from a scoped snapshot and current source access.
/// </summary>
public sealed class DesignerTraces(IDesignerReadStore<IDesignerTraceReader> store, IWorkspaceCatalogQueryService catalog,
    HostedSourceAccess sourceAccess, WorkItemMetadata workItemMetadata) : IDesignerTraces
{
    /// <inheritdoc />
    public async Task<ScenarioTrace> ReadScenarioTraceAsync(Guid workspaceId, string domainId, string scenarioId,
        CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        TraceSnapshot snapshot = store.Read(reader => ReadTrace(reader, workspaceId, domainId, scenarioId), cancellationToken);
        HostedSourceAccess.VisibleSources access = await sourceAccess.VisibleAsync(snapshot.Sources, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<Guid, WorkItemLinkDetail> visibleWorkItems = await workItemMetadata.ResolveAsync(workspaceId,
            snapshot.WorkItems.Select(pair => pair.Reference), cancellationToken).ConfigureAwait(false);
        var workItemsByRequirement = snapshot.WorkItems.GroupBy(pair => pair.RequirementId).ToDictionary(group => group.Key,
            group => group.Select(pair => visibleWorkItems[pair.Reference.Id]).ToArray());
        Dictionary<Guid, GitRepositorySource> sources = access.Sources;
        Dictionary<Guid, ProcessStep> steps = snapshot.Steps.ToDictionary(step => step.Id);
        ILookup<(Guid StepId, string RequirementId), AssessmentRecord> updates = snapshot.Updates.Where(update => sources.ContainsKey(update.Baseline.GitRepositorySourceId))
            .ToLookup(update => (update.StepId, update.RequirementId));
        StepRequirementDetail[] links = snapshot.Links.Select(link =>
        {
            Requirement requirement = snapshot.Requirements[link.RequirementId];
            return new StepRequirementDetail(link.StepId, DesignerViews.Map(requirement), null,
                updates[(link.StepId, link.RequirementId)].Select(update =>
                    DesignerViews.Summarize(update, sources[update.Baseline.GitRepositorySourceId], requirement, steps[link.StepId])).ToArray());
        }).ToArray();
        return new(DesignerViews.Map(snapshot.Scenario), snapshot.Flows.Select(DesignerViews.Map).ToArray(), snapshot.Steps.Select(DesignerViews.Map).ToArray(), links,
            access.EvidenceUnavailable, workItemsByRequirement);
    }

    /// <inheritdoc />
    public async Task<RequirementTrace> ReadRequirementAsync(Guid workspaceId, string requirementId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        string id = DesignerRules.Validate(() => Requirement.NormalizeId(requirementId));
        (Requirement requirement, ProcessStep[] steps, AssessmentRecord[] updates, GitRepositorySource[] sources,
            (string RequirementId, WorkItemReference Reference)[] workItems) = store.Read(reader =>
        {
            Requirement item = DesignerRules.GetRequirement(reader, workspaceId, id);
            ProcessStep[] uses = reader.StepsForRequirement(workspaceId, id);
            AssessmentRecord[] assessments = reader.LatestUpdates(workspaceId, uses.Select(step => step.Id).ToArray(), id);
            return (item, uses, assessments, SourcesForUpdates(reader, workspaceId, assessments),
                reader.RequirementWorkItems(workspaceId, [id]));
        }, cancellationToken);

        HostedSourceAccess.VisibleSources access = await sourceAccess.VisibleAsync(sources, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<Guid, WorkItemLinkDetail> visibleWorkItems = await workItemMetadata.ResolveAsync(workspaceId,
            workItems.Select(pair => pair.Reference), cancellationToken).ConfigureAwait(false);
        Dictionary<Guid, GitRepositorySource> visible = access.Sources;
        ILookup<Guid, AssessmentRecord> byStep = updates.Where(update => visible.ContainsKey(update.Baseline.GitRepositorySourceId))
            .ToLookup(update => update.StepId);
        return new(DesignerViews.Map(requirement), steps.Select(step => new RequirementApplicability(step.DomainId, DesignerViews.Map(step), byStep[step.Id]
            .Select(update => DesignerViews.Summarize(update, visible[update.Baseline.GitRepositorySourceId], requirement, step)).ToArray())).ToArray(), access.EvidenceUnavailable,
            workItems.Select(pair => visibleWorkItems[pair.Reference.Id]).ToArray());
    }

    private static GitRepositorySource[] SourcesForUpdates(IDesignerTraceReader reader, Guid workspaceId, AssessmentRecord[] updates)
    {
        Guid[] sourceIds = updates.Select(update => update.Baseline.GitRepositorySourceId).Distinct().ToArray();
        return reader.Sources(workspaceId, sourceIds);
    }

    private static TraceSnapshot ReadTrace(IDesignerTraceReader reader, Guid workspaceId, string domainId, string scenarioId)
    {
        Scenario scenario = DesignerRules.GetScenario(reader, workspaceId, domainId, scenarioId);
        if (scenario.ProcessFlowId is not { } root)
        {
            return new(scenario, [], [], [], [], [], [], []);
        }

        ProcessFlow[] next = [reader.FindFlow(workspaceId, domainId, root)
            ?? throw new DesignerConflictException("The scenario root is unavailable.")];
        var flows = new Dictionary<Guid, ProcessFlow>();
        while (next.Length != 0)
        {
            foreach (ProcessFlow flow in next)
            {
                if (!flows.TryAdd(flow.Id, flow))
                {
                    throw new DesignerConflictException("The retained flow hierarchy contains a cycle.");
                }
            }

            next = reader.ChildFlows(workspaceId, domainId, next.Select(flow => flow.Id).ToArray());
        }

        ProcessStep[] steps = reader.Steps(workspaceId, domainId, flows.Keys.ToArray(), includeRetired: false);
        Guid[] ids = steps.Select(step => step.Id).ToArray();
        StepRequirement[] links = reader.Links(workspaceId, ids).Where(link => link.UnlinkedAtUtc is null).ToArray();
        var pairs = links.Select(link => (link.StepId, link.RequirementId)).ToHashSet();
        AssessmentRecord[] updates = reader.LatestUpdates(workspaceId, ids)
            .Where(update => pairs.Contains((update.StepId, update.RequirementId))).ToArray();
        string[] requirementIds = links.Select(link => link.RequirementId).Distinct().ToArray();
        return new(scenario, flows.Values.ToArray(), steps, links, reader.Requirements(workspaceId, requirementIds).ToDictionary(item => item.Id),
            updates, SourcesForUpdates(reader, workspaceId, updates), reader.RequirementWorkItems(workspaceId, requirementIds));
    }

    private sealed record TraceSnapshot(Scenario Scenario, ProcessFlow[] Flows, ProcessStep[] Steps, StepRequirement[] Links,
        Dictionary<string, Requirement> Requirements, AssessmentRecord[] Updates, GitRepositorySource[] Sources,
        (string RequirementId, WorkItemReference Reference)[] WorkItems);
}
