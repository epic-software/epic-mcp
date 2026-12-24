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
    public Task<Guid> LinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, ResolvedWorkItem item,
        CancellationToken cancellationToken) =>
        LinkAsync(workspaceId, item, writer => WorkItemOwners.RequireScenarioAsync(writer, workspaceId, domainId, scenarioId, cancellationToken),
            (writer, id) => writer.LinkAsync(new ScenarioWorkItemLink(workspaceId, domainId, scenarioId, id), cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<Guid> LinkRequirementAsync(Guid workspaceId, string requirementId, ResolvedWorkItem item, CancellationToken cancellationToken)
    {
        string requirement = DesignerRules.Validate(() => Requirement.NormalizeId(requirementId));
        return LinkAsync(workspaceId, item, writer => WorkItemOwners.RequireRequirementAsync(writer, workspaceId, requirement, cancellationToken),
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
                await writer.RequirementWorkItemsAsync(workspaceId, [requirement], cancellationToken).ConfigureAwait(false);
            await writer.UnlinkAsync(new RequirementWorkItemLink(workspaceId, requirement, referenceId), cancellationToken).ConfigureAwait(false);
            return linked.Any(pair => pair.Reference.Id == referenceId);
        }, cancellationToken);
    }

    private void Require(Guid workspaceId, Guid referenceId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        DesignerRules.RequireId(referenceId, "Work-item reference ID");
    }

    private async Task<Guid> LinkAsync(Guid workspaceId, ResolvedWorkItem item, Func<IDesignerWorkItemReader, Task> requireOwner,
        Func<IDesignerWorkItemWriter, Guid, Task> link, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        WorkItemReference reference = Admit(workspaceId, item);
        return await store.WriteAsync(workspaceId, async writer =>
        {
            await requireOwner(writer).ConfigureAwait(false);
            Guid id = await writer.SaveReferenceAsync(reference, cancellationToken).ConfigureAwait(false);
            await link(writer, id).ConfigureAwait(false);
            return id;
        }, cancellationToken).ConfigureAwait(false);
    }

    // A reader opens the address of the item, so it lies below the service that the request names.
    private WorkItemReference Admit(Guid workspaceId, ResolvedWorkItem item)
    {
        ProviderService.Require(item.Provider, item.ServiceUrl);
        if (!HostedServiceAddress.Contains(item.ServiceUrl, item.Item.Url))
        {
            throw new DesignerValidationException("The address of the work item must be an HTTPS address below the service URL.");
        }

        return new(workspaceId, Guid.NewGuid(), ProviderService.IdentityOf(item.Provider, item.ServiceUrl),
            ProviderService.Label(item.Item.ExternalId, "Work-item ID"), ProviderService.Text(item.Item.Title, "Work-item title"))
        {
            Origin = new(item.Provider, item.ServiceUrl.AbsoluteUri, ProviderService.Label(item.Item.DisplayKey, "Work-item key"),
                ProviderService.Text(item.Item.Url.AbsoluteUri, "Work-item address"), ProviderService.Label(item.Item.Organization, "Organization"),
                clock.GetUtcNow())
        };
    }
}
