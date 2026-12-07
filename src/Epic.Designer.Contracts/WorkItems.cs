using System.ComponentModel;

namespace Epic.Designer.Contracts;

/// <summary>
/// Presents provider metadata only when the work item can be read.
/// </summary>
/// <remarks>
/// The member descriptions are what a model reads in the output schemas of the tools that carry this record.
/// </remarks>
public sealed record WorkItemSummary(
    [property: Description("The provider's ID of the work item.")] string ExternalId,
    [property: Description("Short key a person recognizes the work item by.")] string DisplayKey,
    [property: Description("Title of the work item, as written at the provider.")] string Title,
    [property: Description("Web address of the work item at the provider.")] Uri Url,
    [property: Description("Organization or owner at the provider.")] string Organization);

/// <summary>
/// Keeps a local unlink target even when provider metadata is unavailable.
/// </summary>
public sealed record WorkItemLinkDetail(
    [property: Description("Reference ID. Pass it as referenceId to unlink the work item.")] Guid ReferenceId,
    [property: Description("The work item as the provider reports it now; null when the caller cannot read it.")] WorkItemSummary? Item);

/// <summary>
/// Groups links returned for one scenario or requirement.
/// </summary>
public sealed record WorkItemLinks(
    [property: Description("The linked work items.")] WorkItemLinkDetail[] References);

/// <summary>
/// Supplies a provider verified against a workspace before linking.
/// </summary>
public sealed record WorkItemProviderConnection(
    [property: Description("Provider connection ID. Pass it as providerConnectionId to link a work item.")] Guid Id,
    [property: Description("The provider, such as GitHub or AzureDevOps.")] string Provider,
    [property: Description("Base URL of the provider.")] Uri ServiceUrl);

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
