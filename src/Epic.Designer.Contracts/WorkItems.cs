using System.Text.Json.Serialization;

namespace Epic.Designer.Contracts;

/// <summary>
/// Presents provider metadata only when the work item can be read.
/// </summary>
/// <param name="ExternalId">The provider's ID of the work item.</param>
/// <param name="DisplayKey">Short key a person recognizes the work item by.</param>
/// <param name="Title">Title of the work item, as written at the provider.</param>
/// <param name="Url">Web address of the work item at the provider.</param>
/// <param name="Organization">Organization or owner at the provider.</param>
public sealed record WorkItemSummary(string ExternalId, string DisplayKey, string Title, Uri Url, string Organization);

/// <summary>
/// Keeps a local unlink target even when provider metadata is unavailable.
/// </summary>
/// <param name="ReferenceId">Reference ID.</param>
/// <param name="Item">The work item as the provider reports it now, or as it was recorded when <paramref name="Recorded"/> is present; null when the caller cannot read it.</param>
/// <param name="Recorded">Where and when the item was recorded, for a link that is read without the provider; null for one that was read at the provider.</param>
/// <param name="Note">Only in the answer to a link: what it changed for other links of the same item; null when nothing.</param>
public sealed record WorkItemLinkDetail(
    Guid ReferenceId,
    WorkItemSummary? Item,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RecordedWorkItem? Recorded = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note = null);

/// <summary>
/// States that a work item is shown as it was at its last link, and which provider service it belongs to.
/// </summary>
/// <param name="Provider">The provider, such as AzureDevOps.</param>
/// <param name="ServiceUrl">Base URL of the provider.</param>
/// <param name="RecordedAtUtc">When the item was last linked, in UTC. Its title is the title of that moment.</param>
/// <param name="RecordedBy">Who linked it then.</param>
public sealed record RecordedWorkItem(
    string Provider,
    Uri ServiceUrl,
    DateTimeOffset RecordedAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RecordedBy = null);

/// <summary>
/// Groups links returned for one scenario or requirement.
/// </summary>
/// <param name="References">The linked work items.</param>
public sealed record WorkItemLinks(WorkItemLinkDetail[] References);

/// <summary>
/// Supplies a provider verified against a workspace before linking.
/// </summary>
/// <param name="Id">Provider connection ID.</param>
/// <param name="Provider">The provider, such as GitHub or AzureDevOps.</param>
/// <param name="ServiceUrl">Base URL of the provider.</param>
public sealed record WorkItemProviderConnection(Guid Id, string Provider, Uri ServiceUrl);

/// <summary>
/// Exposes work-item association workflows independently of Git sources.
/// </summary>
public interface IDesignerWorkItems
{
    /// <summary>
    /// Offers the connections with a work-item adapter.
    /// </summary>
    Task<WorkItemProviderConnection[]> ListProvidersAsync(Guid workspaceId, CancellationToken cancellationToken);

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
    Task UnlinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, Guid referenceId, CancellationToken cancellationToken);

    /// <summary>
    /// Removes only this requirement's association.
    /// </summary>
    Task UnlinkRequirementAsync(Guid workspaceId, string requirementId, Guid referenceId, CancellationToken cancellationToken);
}
