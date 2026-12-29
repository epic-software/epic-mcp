using Epic.Designer.Contracts;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Links work items on the host a PC is connected to: the PC resolves the item at its provider, the host keeps the link.
/// </summary>
/// <param name="host">The work-item links of the host.</param>
/// <param name="local">The work items of this PC, which own the provider connections.</param>
/// <param name="connections">The provider connections of the workspace on this PC.</param>
/// <param name="metadata">Reads an item at its provider with the credentials of this PC.</param>
public sealed class ConnectedDesignerWorkItems(IDesignerWorkItemRecords host, IDesignerWorkItems local, IWorkspaceProviderConnections connections,
    WorkItemMetadata metadata) : IDesignerWorkItems
{
    /// <inheritdoc />
    public Task<WorkItemProviderConnection[]> ListProvidersAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        local.ListProvidersAsync(workspaceId, cancellationToken);

    /// <inheritdoc />
    /// <remarks>The items are shown as the host recorded them. No provider is asked.</remarks>
    public Task<WorkItemLinks> ReadScenarioAsync(Guid workspaceId, string domainId, string scenarioId, CancellationToken cancellationToken) =>
        host.ReadScenarioAsync(workspaceId, domainId, scenarioId, cancellationToken);

    /// <inheritdoc />
    public async Task<WorkItemLinkDetail> LinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, Guid providerConnectionId,
        string locator, CancellationToken cancellationToken)
    {
        ResolvedWorkItem item = await ResolveAsync(workspaceId, providerConnectionId, locator, cancellationToken).ConfigureAwait(false);
        return Linked(await host.LinkScenarioAsync(workspaceId, domainId, scenarioId, item, author: null, cancellationToken).ConfigureAwait(false), item);
    }

    /// <inheritdoc />
    public async Task<WorkItemLinkDetail> LinkRequirementAsync(Guid workspaceId, string requirementId, Guid providerConnectionId, string locator,
        CancellationToken cancellationToken)
    {
        ResolvedWorkItem item = await ResolveAsync(workspaceId, providerConnectionId, locator, cancellationToken).ConfigureAwait(false);
        return Linked(await host.LinkRequirementAsync(workspaceId, requirementId, item, author: null, cancellationToken).ConfigureAwait(false), item);
    }

    /// <inheritdoc />
    public Task UnlinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, Guid referenceId, CancellationToken cancellationToken) =>
        host.UnlinkScenarioAsync(workspaceId, domainId, scenarioId, referenceId, cancellationToken);

    /// <inheritdoc />
    public Task UnlinkRequirementAsync(Guid workspaceId, string requirementId, Guid referenceId, CancellationToken cancellationToken) =>
        host.UnlinkRequirementAsync(workspaceId, requirementId, referenceId, cancellationToken);

    private static WorkItemLinkDetail Linked(LinkedWorkItem linked, ResolvedWorkItem item) => new(linked.ReferenceId, item.Item, Note: linked.Note);

    private async Task<ResolvedWorkItem> ResolveAsync(Guid workspaceId, Guid providerConnectionId, string locator, CancellationToken cancellationToken)
    {
        WorkspaceProviderConnection connection = connections.Find(workspaceId, providerConnectionId, cancellationToken)
            ?? throw new DesignerNotFoundException("The provider connection is unavailable.");
        WorkItemSummary item = await metadata.ResolveAsync(connection, DesignerRules.Text(locator, "Work-item ID or URL"), cancellationToken)
            .ConfigureAwait(false);
        // The title is somebody else's text, which this person cannot correct here. So it is made fit to store, not refused.
        return new(connection.Provider, connection.ServiceUrl, item with { Title = StoredText.TitleOf(item.Title) });
    }
}
