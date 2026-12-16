using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Verifies provider identity before retaining links and checks access again on read.
/// </summary>
public sealed class DesignerWorkItems(
    IDesignerStore<IDesignerWorkItemReader, IDesignerWorkItemWriter> store,
    IWorkspaceCatalogQueryService catalog,
    IWorkspaceProviderConnections connections,
    WorkItemMetadata metadata) : IDesignerWorkItems
{
    /// <inheritdoc />
    public Task<WorkItemProviderConnection[]> ListProvidersAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return Task.FromResult(connections.List(workspaceId, cancellationToken).Where(connection => metadata.Supports(connection.Provider))
            .Select(connection => new WorkItemProviderConnection(connection.Id, connection.Provider, connection.ServiceUrl)).ToArray());
    }

    /// <inheritdoc />
    public async Task<WorkItemLinks> ReadScenarioAsync(Guid workspaceId, string domainId, string scenarioId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        WorkItemReference[] references = await store.ReadAsync(workspaceId, async reader =>
        {
            await RequireScenarioAsync(reader, workspaceId, domainId, scenarioId, cancellationToken).ConfigureAwait(false);
            return await reader.ScenarioWorkItemsAsync(workspaceId, domainId, scenarioId, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<Guid, WorkItemLinkDetail> visible = await metadata.ResolveAsync(workspaceId, references, cancellationToken).ConfigureAwait(false);
        return new(references.Select(reference => visible[reference.Id]).ToArray());
    }

    /// <inheritdoc />
    public Task<WorkItemLinkDetail> LinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, Guid providerConnectionId,
        string locator, CancellationToken cancellationToken) =>
        LinkAsync(workspaceId, providerConnectionId, locator,
            reader => RequireScenarioAsync(reader, workspaceId, domainId, scenarioId, cancellationToken),
            (writer, id) => writer.LinkAsync(new ScenarioWorkItemLink(workspaceId, domainId, scenarioId, id), cancellationToken), cancellationToken);

    /// <inheritdoc />
    public Task<WorkItemLinkDetail> LinkRequirementAsync(Guid workspaceId, string requirementId, Guid providerConnectionId,
        string locator, CancellationToken cancellationToken)
    {
        string id = DesignerRules.Validate(() => Requirement.NormalizeId(requirementId));
        return LinkAsync(workspaceId, providerConnectionId, locator,
            reader => RequireRequirementAsync(reader, workspaceId, id, cancellationToken),
            (writer, referenceId) => writer.LinkAsync(new RequirementWorkItemLink(workspaceId, id, referenceId), cancellationToken), cancellationToken);
    }

    /// <inheritdoc />
    public Task UnlinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, Guid referenceId, CancellationToken cancellationToken) =>
        UnlinkAsync(workspaceId, referenceId, async writer =>
        {
            await RequireScenarioAsync(writer, workspaceId, domainId, scenarioId, cancellationToken).ConfigureAwait(false);
            await writer.UnlinkAsync(new ScenarioWorkItemLink(workspaceId, domainId, scenarioId, referenceId), cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    /// <inheritdoc />
    public async Task UnlinkRequirementAsync(Guid workspaceId, string requirementId, Guid referenceId, CancellationToken cancellationToken)
    {
        string id = DesignerRules.Validate(() => Requirement.NormalizeId(requirementId));
        await UnlinkAsync(workspaceId, referenceId, async writer =>
        {
            await RequireRequirementAsync(writer, workspaceId, id, cancellationToken).ConfigureAwait(false);
            await writer.UnlinkAsync(new RequirementWorkItemLink(workspaceId, id, referenceId), cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<WorkItemLinkDetail> LinkAsync(Guid workspaceId, Guid providerConnectionId, string locator,
        Func<IDesignerWorkItemReader, Task> verifyOwner, Func<IDesignerWorkItemWriter, Guid, Task> link, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        await store.ReadAsync(workspaceId, async reader =>
        {
            await verifyOwner(reader).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);

        WorkspaceProviderConnection connection = connections.Find(workspaceId, providerConnectionId, cancellationToken)
            ?? throw new DesignerNotFoundException("The provider connection is unavailable.");
        WorkItemSummary item = await metadata.ResolveAsync(connection, DesignerRules.Text(locator, "Work-item ID or URL"), cancellationToken)
            .ConfigureAwait(false);
        Guid id = await store.WriteAsync(workspaceId, async writer =>
        {
            Guid referenceId = await writer.SaveReferenceAsync(workspaceId, providerConnectionId, item.ExternalId, item.Title, cancellationToken)
                .ConfigureAwait(false);
            await link(writer, referenceId).ConfigureAwait(false);
            return referenceId;
        }, cancellationToken).ConfigureAwait(false);
        return new(id, item);
    }

    private async Task UnlinkAsync(Guid workspaceId, Guid referenceId, Func<IDesignerWorkItemWriter, Task> unlink, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        DesignerRules.RequireId(referenceId, "Work-item reference ID");
        await store.WriteAsync(workspaceId, async writer =>
        {
            await unlink(writer).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static async Task RequireScenarioAsync(IDesignerWorkItemReader reader, Guid workspaceId, string domainId, string scenarioId,
        CancellationToken cancellationToken)
    {
        if (!await reader.ScenarioExistsAsync(workspaceId, domainId, scenarioId, cancellationToken).ConfigureAwait(false))
        {
            throw new DesignerNotFoundException("The scenario is unavailable.");
        }
    }

    private static async Task RequireRequirementAsync(IDesignerWorkItemReader reader, Guid workspaceId, string requirementId,
        CancellationToken cancellationToken)
    {
        if (!await reader.RequirementExistsAsync(workspaceId, requirementId, cancellationToken).ConfigureAwait(false))
        {
            throw new DesignerNotFoundException("The requirement is unavailable.");
        }
    }
}
