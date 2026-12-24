using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Stores links to work items as PCs resolved them. It asks no provider.
/// </summary>
/// <param name="store">The store of the references and links.</param>
/// <param name="catalog">The workspaces that the installation serves.</param>
/// <param name="details">Maps a reference to what a reader sees of the item.</param>
/// <param name="clock">The clock that dates a link.</param>
public sealed class DesignerWorkItemRecords(IDesignerStore<IDesignerWorkItemReader, IDesignerWorkItemWriter> store,
    IWorkspaceCatalogQueryService catalog, IWorkItemDetails details, TimeProvider clock) : IDesignerWorkItemRecords
{
    /// <inheritdoc />
    public Task<WorkItemLinks> ReadScenarioAsync(Guid workspaceId, string domainId, string scenarioId, CancellationToken cancellationToken) =>
        WorkItemOwners.ReadScenarioAsync(store, catalog, details, workspaceId, domainId, scenarioId, cancellationToken);

    /// <inheritdoc />
    public Task<LinkedWorkItem> LinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, ResolvedWorkItem item, string? author,
        CancellationToken cancellationToken) =>
        LinkAsync(workspaceId, item, author, async writer =>
            {
                await WorkItemOwners.RequireScenarioAsync(writer, workspaceId, domainId, scenarioId, cancellationToken).ConfigureAwait(false);
                return [.. (await writer.ScenarioWorkItemsAsync(workspaceId, domainId, scenarioId, cancellationToken).ConfigureAwait(false))
                    .Select(reference => reference.Id)];
            },
            (writer, id) => writer.LinkAsync(new ScenarioWorkItemLink(workspaceId, domainId, scenarioId, id), cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<LinkedWorkItem> LinkRequirementAsync(Guid workspaceId, string requirementId, ResolvedWorkItem item, string? author,
        CancellationToken cancellationToken)
    {
        string requirement = DesignerRules.Validate(() => Requirement.NormalizeId(requirementId));
        return LinkAsync(workspaceId, item, author, async writer =>
            {
                await WorkItemOwners.RequireRequirementAsync(writer, workspaceId, requirement, cancellationToken).ConfigureAwait(false);
                return [.. (await writer.RequirementWorkItemsAsync(workspaceId, [requirement], null, cancellationToken).ConfigureAwait(false))
                    .Select(pair => pair.Reference.Id)];
            },
            (writer, id) => writer.LinkAsync(new RequirementWorkItemLink(workspaceId, requirement, id), cancellationToken), cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> UnlinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, Guid referenceId, CancellationToken cancellationToken)
    {
        Require(workspaceId, referenceId, cancellationToken);
        return store.WriteAsync(workspaceId, async writer =>
        {
            await WorkItemOwners.RequireScenarioAsync(writer, workspaceId, domainId, scenarioId, cancellationToken).ConfigureAwait(false);
            WorkItemReference[] linked = await writer.ScenarioWorkItemsAsync(workspaceId, domainId, scenarioId, cancellationToken).ConfigureAwait(false);
            await writer.UnlinkAsync(new ScenarioWorkItemLink(workspaceId, domainId, scenarioId, referenceId), cancellationToken).ConfigureAwait(false);
            return linked.Any(reference => reference.Id == referenceId);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> UnlinkRequirementAsync(Guid workspaceId, string requirementId, Guid referenceId, CancellationToken cancellationToken)
    {
        string requirement = DesignerRules.Validate(() => Requirement.NormalizeId(requirementId));
        Require(workspaceId, referenceId, cancellationToken);
        return store.WriteAsync(workspaceId, async writer =>
        {
            await WorkItemOwners.RequireRequirementAsync(writer, workspaceId, requirement, cancellationToken).ConfigureAwait(false);
            (string RequirementId, WorkItemReference Reference)[] linked =
                await writer.RequirementWorkItemsAsync(workspaceId, [requirement], null, cancellationToken).ConfigureAwait(false);
            await writer.UnlinkAsync(new RequirementWorkItemLink(workspaceId, requirement, referenceId), cancellationToken).ConfigureAwait(false);
            return linked.Any(pair => pair.Reference.Id == referenceId);
        }, cancellationToken);
    }

    private void Require(Guid workspaceId, Guid referenceId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        DesignerRules.RequireId(referenceId, "Work-item reference ID");
    }

    // The first function requires the owner and names the references that it links already.
    private async Task<LinkedWorkItem> LinkAsync(Guid workspaceId, ResolvedWorkItem item, string? author,
        Func<IDesignerWorkItemReader, Task<Guid[]>> linkedByOwner, Func<IDesignerWorkItemWriter, Guid, Task> link, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        WorkItemReference reference = Admit(workspaceId, item, DesignerRules.Text(author, "Author"));
        return await store.WriteAsync(workspaceId, async writer =>
        {
            Guid[] linked = await linkedByOwner(writer).ConfigureAwait(false);
            WorkItemReference? earlier = await writer.FindReferenceAsync(workspaceId, reference.ProviderConnectionId, reference.ExternalId,
                cancellationToken).ConfigureAwait(false);
            bool linkedBefore = earlier is not null && linked.Contains(earlier.Id);
            if (!linkedBefore && linked.Length >= DesignerTraceLimits.OfHost.WorkItems)
            {
                throw new DesignerValidationException($"A scenario or requirement holds at most {DesignerTraceLimits.OfHost.WorkItems} work-item links. " +
                    "Unlink one before you link another.");
            }

            string? note = earlier is null || Shown(earlier) == Shown(reference)
                ? null
                : NoteOf(await writer.CountLinksAsync(workspaceId, earlier.Id, cancellationToken).ConfigureAwait(false) - (linkedBefore ? 1 : 0));
            Guid id = await writer.SaveReferenceAsync(reference, cancellationToken).ConfigureAwait(false);
            await link(writer, id).ConfigureAwait(false);
            return new LinkedWorkItem(id, note);
        }, cancellationToken).ConfigureAwait(false);
    }

    private static (string Title, string? Url, string? Key) Shown(WorkItemReference reference) =>
        (reference.Title, reference.Origin?.Url, reference.Origin?.DisplayKey);

    // Every link of an item in the workspace shows the one reference, so the person who links it learns of the others.
    private static string? NoteOf(int others) => others switch
    {
        <= 0 => null,
        1 => "The title or address of this work item also changed for 1 other link in the workspace.",
        _ => $"The title or address of this work item also changed for {others} other links in the workspace."
    };

    private WorkItemReference Admit(Guid workspaceId, ResolvedWorkItem item, string author)
    {
        item = ProviderService.Admit(item);
        return new(workspaceId, Guid.NewGuid(), ProviderService.IdentityOf(item.Provider, item.ServiceUrl), item.Item.ExternalId, item.Item.Title)
        {
            Origin = new(item.Provider, item.ServiceUrl.AbsoluteUri, item.Item.DisplayKey, item.Item.Url.AbsoluteUri, item.Item.Organization,
                clock.GetUtcNow(), author)
        };
    }
}
