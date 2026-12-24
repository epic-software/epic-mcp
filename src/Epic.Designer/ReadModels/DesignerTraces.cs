using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Projects a scenario or requirement from a scoped snapshot, with the sources and work items that the composition lets
/// a reader see.
/// </summary>
/// <param name="store">The store of the snapshot.</param>
/// <param name="catalog">The workspaces that the installation serves.</param>
/// <param name="sourceAccess">Decides which sources are shown: those the provider allows now, or all as recorded.</param>
/// <param name="workItemMetadata">Completes the work items: from the provider, or as recorded.</param>
public sealed class DesignerTraces(IDesignerReadStore<IDesignerTraceReader> store, IWorkspaceCatalogQueryService catalog,
    ISourceVisibility sourceAccess, IWorkItemDetails workItemMetadata) : IDesignerTraces
{
    /// <inheritdoc />
    public async Task<ScenarioTrace> ReadScenarioTraceAsync(Guid workspaceId, string domainId, string scenarioId,
        CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        TraceSnapshot snapshot = await store.ReadAsync(workspaceId,
            reader => ReadTraceAsync(reader, workspaceId, domainId, scenarioId, cancellationToken), cancellationToken).ConfigureAwait(false);
        VisibleSources access = await sourceAccess.VisibleAsync(snapshot.Sources, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<Guid, WorkItemLinkDetail> visibleWorkItems = await workItemMetadata.ResolveAsync(workspaceId,
            snapshot.WorkItems.Select(pair => pair.Reference), cancellationToken).ConfigureAwait(false);
        var workItemsByRequirement = snapshot.WorkItems.GroupBy(pair => pair.RequirementId).ToDictionary(group => group.Key,
            group => group.Select(pair => visibleWorkItems[pair.Reference.Id]).ToArray());
        IReadOnlyDictionary<Guid, GitRepositorySource> sources = access.Sources;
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
            (string RequirementId, WorkItemReference Reference)[] workItems) = await store.ReadAsync(workspaceId, async reader =>
        {
            Requirement item = await DesignerRules.GetRequirementAsync(reader, workspaceId, id, cancellationToken).ConfigureAwait(false);
            ProcessStep[] uses = await reader.StepsForRequirementAsync(workspaceId, id, cancellationToken).ConfigureAwait(false);
            AssessmentRecord[] assessments = await reader.LatestUpdatesAsync(workspaceId, uses.Select(step => step.Id).ToArray(), id,
                cancellationToken).ConfigureAwait(false);
            GitRepositorySource[] reviewed = await SourcesForUpdatesAsync(reader, workspaceId, assessments, cancellationToken).ConfigureAwait(false);
            return (item, uses, assessments, reviewed,
                await reader.RequirementWorkItemsAsync(workspaceId, [id], cancellationToken).ConfigureAwait(false));
        }, cancellationToken).ConfigureAwait(false);

        VisibleSources access = await sourceAccess.VisibleAsync(sources, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<Guid, WorkItemLinkDetail> visibleWorkItems = await workItemMetadata.ResolveAsync(workspaceId,
            workItems.Select(pair => pair.Reference), cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<Guid, GitRepositorySource> visible = access.Sources;
        ILookup<Guid, AssessmentRecord> byStep = updates.Where(update => visible.ContainsKey(update.Baseline.GitRepositorySourceId))
            .ToLookup(update => update.StepId);
        return new(DesignerViews.Map(requirement), steps.Select(step => new RequirementApplicability(step.DomainId, DesignerViews.Map(step), byStep[step.Id]
            .Select(update => DesignerViews.Summarize(update, visible[update.Baseline.GitRepositorySourceId], requirement, step)).ToArray())).ToArray(), access.EvidenceUnavailable,
            workItems.Select(pair => visibleWorkItems[pair.Reference.Id]).ToArray());
    }

    private static Task<GitRepositorySource[]> SourcesForUpdatesAsync(IDesignerTraceReader reader, Guid workspaceId, AssessmentRecord[] updates,
        CancellationToken cancellationToken)
    {
        Guid[] sourceIds = updates.Select(update => update.Baseline.GitRepositorySourceId).Distinct().ToArray();
        return reader.SourcesAsync(workspaceId, sourceIds, cancellationToken);
    }

    private static async Task<TraceSnapshot> ReadTraceAsync(IDesignerTraceReader reader, Guid workspaceId, string domainId, string scenarioId,
        CancellationToken cancellationToken)
    {
        Scenario scenario = await DesignerRules.GetScenarioAsync(reader, workspaceId, domainId, scenarioId, cancellationToken).ConfigureAwait(false);
        if (scenario.ProcessFlowId is not { } root)
        {
            return new(scenario, [], [], [], [], [], [], []);
        }

        ProcessFlow[] next = [await reader.FindFlowAsync(workspaceId, domainId, root, cancellationToken).ConfigureAwait(false)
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

            next = await reader.ChildFlowsAsync(workspaceId, domainId, next.Select(flow => flow.Id).ToArray(), cancellationToken).ConfigureAwait(false);
        }

        ProcessStep[] steps = await reader.StepsAsync(workspaceId, domainId, flows.Keys.ToArray(), includeRetired: false, cancellationToken)
            .ConfigureAwait(false);
        Guid[] ids = steps.Select(step => step.Id).ToArray();
        StepRequirement[] links = (await reader.LinksAsync(workspaceId, ids, cancellationToken).ConfigureAwait(false))
            .Where(link => link.UnlinkedAtUtc is null).ToArray();
        AssessmentRecord[] updates = await reader.LatestUpdatesAsync(workspaceId, ids, null, cancellationToken).ConfigureAwait(false);
        string[] requirementIds = links.Select(link => link.RequirementId).Distinct().ToArray();
        Requirement[] requirements = await reader.RequirementsAsync(workspaceId, requirementIds, cancellationToken).ConfigureAwait(false);
        GitRepositorySource[] sources = await SourcesForUpdatesAsync(reader, workspaceId, updates, cancellationToken).ConfigureAwait(false);
        return new(scenario, flows.Values.ToArray(), steps, links, requirements.ToDictionary(item => item.Id), updates, sources,
            await reader.RequirementWorkItemsAsync(workspaceId, requirementIds, cancellationToken).ConfigureAwait(false));
    }

    private sealed record TraceSnapshot(Scenario Scenario, ProcessFlow[] Flows, ProcessStep[] Steps, StepRequirement[] Links,
        Dictionary<string, Requirement> Requirements, AssessmentRecord[] Updates, GitRepositorySource[] Sources,
        (string RequirementId, WorkItemReference Reference)[] WorkItems);
}
