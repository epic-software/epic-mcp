namespace Epic.Designer.Contracts;

/// <summary>
/// Presents provider metadata only when the work item can be read.
/// </summary>
public sealed record WorkItemSummary(string ExternalId, string DisplayKey, string Title, Uri Url, string Organization);

/// <summary>
/// Keeps a local unlink target even when provider metadata is unavailable.
/// </summary>
public sealed record WorkItemLinkDetail(Guid ReferenceId, WorkItemSummary? Item);

/// <summary>
/// Groups links returned for one scenario or requirement.
/// </summary>
public sealed record WorkItemLinks(WorkItemLinkDetail[] References);

/// <summary>
/// Supplies a provider verified against a workspace before linking.
/// </summary>
public sealed record WorkItemProviderConnection(Guid Id, string Provider, Uri ServiceUrl);

/// <summary>
/// Exposes work-item association workflows independently of Git sources.
/// </summary>
public interface IDesignerWorkItems
{
    /// <summary>
    /// Offers the connections with a work-item adapter.
    /// </summary>
    WorkItemProviderConnection[] ListProviders(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads direct scenario links with currently accessible provider metadata.
    /// </summary>
    Task<WorkItemLinks> ReadScenarioAsync(Guid workspaceId, string domainId, string scenarioId, CancellationToken cancellationToken);

    /// <summary>
    /// Links a provider-verified item to the selected scenario.
    /// </summary>
    Task<WorkItemLinkDetail> LinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, Guid providerConnectionId,
        string locator, CancellationToken cancellationToken);

    /// <summary>
    /// Links a provider-verified item to the shared requirement.
    /// </summary>
    Task<WorkItemLinkDetail> LinkRequirementAsync(Guid workspaceId, string requirementId, Guid providerConnectionId,
        string locator, CancellationToken cancellationToken);

    /// <summary>
    /// Removes only this scenario's association.
    /// </summary>
    void UnlinkScenario(Guid workspaceId, string domainId, string scenarioId, Guid referenceId, CancellationToken cancellationToken);

    /// <summary>
    /// Removes only this requirement's association.
    /// </summary>
    void UnlinkRequirement(Guid workspaceId, string requirementId, Guid referenceId, CancellationToken cancellationToken);
}
