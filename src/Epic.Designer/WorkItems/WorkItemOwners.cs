using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Shares the reads of work-item links and the checks of their owners between the service that asks the provider and
/// the one that shows what was recorded.
/// </summary>
internal static class WorkItemOwners
{
    /// <summary>
    /// Reads the direct links of a scenario, completed by <paramref name="details"/>.
    /// </summary>
    internal static async Task<WorkItemLinks> ReadScenarioAsync(IDesignerReadStore<IDesignerWorkItemReader> store, IWorkspaceCatalogQueryService catalog,
        IWorkItemDetails details, Guid workspaceId, string domainId, string scenarioId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        WorkItemReference[] references = await store.ReadAsync(workspaceId, async reader =>
        {
            await RequireScenarioAsync(reader, workspaceId, domainId, scenarioId, cancellationToken).ConfigureAwait(false);
            return await reader.ScenarioWorkItemsAsync(workspaceId, domainId, scenarioId, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<Guid, WorkItemLinkDetail> visible = await details.ResolveAsync(workspaceId, references, cancellationToken).ConfigureAwait(false);
        return new(references.Select(reference => visible[reference.Id]).ToArray());
    }

    /// <summary>
    /// Requires the scenario that a link belongs to.
    /// </summary>
    internal static async Task RequireScenarioAsync(IDesignerWorkItemReader reader, Guid workspaceId, string domainId, string scenarioId,
        CancellationToken cancellationToken)
    {
        if (!await reader.ScenarioExistsAsync(workspaceId, domainId, scenarioId, cancellationToken).ConfigureAwait(false))
        {
            throw new DesignerNotFoundException("The scenario is unavailable.");
        }
    }

    /// <summary>
    /// Requires the requirement that a link belongs to.
    /// </summary>
    internal static async Task RequireRequirementAsync(IDesignerWorkItemReader reader, Guid workspaceId, string requirementId,
        CancellationToken cancellationToken)
    {
        if (!await reader.RequirementExistsAsync(workspaceId, requirementId, cancellationToken).ConfigureAwait(false))
        {
            throw new DesignerNotFoundException("The requirement is unavailable.");
        }
    }
}
