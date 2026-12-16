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
    public WorkItemProviderConnection[] ListProviders(Guid workspaceId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return connections.List(workspaceId, cancellationToken).Where(connection => metadata.Supports(connection.Provider))
            .Select(connection => new WorkItemProviderConnection(connection.Id, connection.Provider, connection.ServiceUrl)).ToArray();
    }

    /// <inheritdoc />
    public async Task<WorkItemLinks> ReadScenarioAsync(Guid workspaceId, string domainId, string scenarioId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        WorkItemReference[] references = store.Read(reader =>
        {
            RequireScenario(reader, workspaceId, domainId, scenarioId);
            return reader.ScenarioWorkItems(workspaceId, domainId, scenarioId);
        }, cancellationToken);
        IReadOnlyDictionary<Guid, WorkItemLinkDetail> visible = await metadata.ResolveAsync(workspaceId, references, cancellationToken).ConfigureAwait(false);
        return new(references.Select(reference => visible[reference.Id]).ToArray());
    }

    /// <inheritdoc />
    public Task<WorkItemLinkDetail> LinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, Guid providerConnectionId,
        string locator, CancellationToken cancellationToken) =>
        LinkAsync(workspaceId, providerConnectionId, locator, reader => RequireScenario(reader, workspaceId, domainId, scenarioId),
            (writer, id) => writer.Link(new ScenarioWorkItemLink(workspaceId, domainId, scenarioId, id)), cancellationToken);

    /// <inheritdoc />
    public Task<WorkItemLinkDetail> LinkRequirementAsync(Guid workspaceId, string requirementId, Guid providerConnectionId,
        string locator, CancellationToken cancellationToken)
    {
        string id = DesignerRules.Validate(() => Requirement.NormalizeId(requirementId));
        return LinkAsync(workspaceId, providerConnectionId, locator, reader => RequireRequirement(reader, workspaceId, id),
            (writer, referenceId) => writer.Link(new RequirementWorkItemLink(workspaceId, id, referenceId)), cancellationToken);
    }

    /// <inheritdoc />
    public void UnlinkScenario(Guid workspaceId, string domainId, string scenarioId, Guid referenceId, CancellationToken cancellationToken) =>
        Unlink(workspaceId, referenceId, writer =>
        {
            RequireScenario(writer, workspaceId, domainId, scenarioId);
            writer.Unlink(new ScenarioWorkItemLink(workspaceId, domainId, scenarioId, referenceId));
        }, cancellationToken);

    /// <inheritdoc />
    public void UnlinkRequirement(Guid workspaceId, string requirementId, Guid referenceId, CancellationToken cancellationToken)
    {
        string id = DesignerRules.Validate(() => Requirement.NormalizeId(requirementId));
        Unlink(workspaceId, referenceId, writer =>
        {
            RequireRequirement(writer, workspaceId, id);
            writer.Unlink(new RequirementWorkItemLink(workspaceId, id, referenceId));
        }, cancellationToken);
    }

    private async Task<WorkItemLinkDetail> LinkAsync(Guid workspaceId, Guid providerConnectionId, string locator,
        Action<IDesignerWorkItemReader> verifyOwner, Action<IDesignerWorkItemWriter, Guid> link, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        store.Read(reader =>
        {
            verifyOwner(reader);
            return true;
        }, cancellationToken);

        WorkspaceProviderConnection connection = connections.Find(workspaceId, providerConnectionId, cancellationToken)
            ?? throw new DesignerNotFoundException("The provider connection is unavailable.");
        WorkItemSummary item = await metadata.ResolveAsync(connection, DesignerRules.Text(locator, "Work-item ID or URL"), cancellationToken)
            .ConfigureAwait(false);
        Guid id = store.Write(writer =>
        {
            verifyOwner(writer);
            Guid referenceId = writer.SaveReference(workspaceId, providerConnectionId, item.ExternalId, item.Title);
            link(writer, referenceId);
            return referenceId;
        }, cancellationToken);
        return new(id, item);
    }

    private void Unlink(Guid workspaceId, Guid referenceId, Action<IDesignerWorkItemWriter> unlink, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        DesignerRules.RequireId(referenceId, "Work-item reference ID");
        store.Write(writer =>
        {
            unlink(writer);
            return true;
        }, cancellationToken);
    }

    private static void RequireScenario(IDesignerWorkItemReader reader, Guid workspaceId, string domainId, string scenarioId)
    {
        if (!reader.ScenarioExists(workspaceId, domainId, scenarioId))
        {
            throw new DesignerNotFoundException("The scenario is unavailable.");
        }
    }

    private static void RequireRequirement(IDesignerWorkItemReader reader, Guid workspaceId, string requirementId)
    {
        if (!reader.RequirementExists(workspaceId, requirementId))
        {
            throw new DesignerNotFoundException("The requirement is unavailable.");
        }
    }
}
