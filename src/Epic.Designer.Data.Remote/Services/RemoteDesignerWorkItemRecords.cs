using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;
using Epic.Designer.Requests;
using Epic.Requests;

namespace Epic.Designer.Data.Remote.Services;

/// <summary>
/// The work-item links that the host keeps: read by route, linked and unlinked by typed request.
/// </summary>
/// <param name="host">The Designer API of the host.</param>
/// <param name="requests">Sends the typed requests.</param>
internal sealed class RemoteDesignerWorkItemRecords(DesignerHost host, DesignerHostRequests requests) : IDesignerWorkItemRecords
{
    /// <inheritdoc />
    public Task<WorkItemLinks> ReadScenarioAsync(Guid workspaceId, string domainId, string scenarioId, CancellationToken cancellationToken) =>
        host.ReadEvidenceAsync<WorkItemLinks>(DesignerHostPaths.ScenarioWorkItems(workspaceId, domainId, scenarioId), cancellationToken);

    /// <inheritdoc />
    /// <remarks>The author is not sent: the host records the person it signed in.</remarks>
    public Task<LinkedWorkItem> LinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, ResolvedWorkItem item, string? author,
        CancellationToken cancellationToken) =>
        LinkAsync(LinkScenarioWorkItemRequest.TypeName, Scenario(workspaceId, domainId, scenarioId), item, cancellationToken);

    /// <inheritdoc />
    /// <remarks>The author is not sent: the host records the person it signed in.</remarks>
    public Task<LinkedWorkItem> LinkRequirementAsync(Guid workspaceId, string requirementId, ResolvedWorkItem item, string? author,
        CancellationToken cancellationToken) =>
        LinkAsync(LinkRequirementWorkItemRequest.TypeName, Requirement(workspaceId, requirementId), item, cancellationToken);

    /// <inheritdoc />
    public Task<bool> UnlinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, Guid referenceId,
        CancellationToken cancellationToken) =>
        UnlinkAsync(UnlinkScenarioWorkItemRequest.TypeName, Scenario(workspaceId, domainId, scenarioId), referenceId, cancellationToken);

    /// <inheritdoc />
    public Task<bool> UnlinkRequirementAsync(Guid workspaceId, string requirementId, Guid referenceId, CancellationToken cancellationToken) =>
        UnlinkAsync(UnlinkRequirementWorkItemRequest.TypeName, Requirement(workspaceId, requirementId), referenceId, cancellationToken);

    private async Task<LinkedWorkItem> LinkAsync(string type, string owner, ResolvedWorkItem item, CancellationToken cancellationToken)
    {
        WorkItemSummary summary = item.Item;
        RequestMade made = await requests.SendAsync(type, owner, new WorkItemInput(item.Provider, item.ServiceUrl.AbsoluteUri, summary.ExternalId,
            summary.DisplayKey, summary.Title, summary.Url.AbsoluteUri, summary.Organization), cancellationToken).ConfigureAwait(false);
        return made.Effects.FirstOrDefault(effect => Guid.TryParseExact(effect.Name, "D", out _)) is { Name: { } name } linked
            ? new(Guid.ParseExact(name, "D"), linked.Reason)
            : throw DesignerReadBack.Unread("The host linked the work item");
    }

    private async Task<bool> UnlinkAsync(string type, string owner, Guid referenceId, CancellationToken cancellationToken) =>
        (await requests.SendAsync(type, owner, new UnlinkWorkItemInput(referenceId.ToString("D")), cancellationToken).ConfigureAwait(false))
        .Effects.Count > 0;

    private static string Scenario(Guid workspaceId, string domainId, string scenarioId) =>
        DesignerAddress.OfScenario(workspaceId, Required(domainId), Required(scenarioId));

    private static string Requirement(Guid workspaceId, string requirementId) => DesignerAddress.OfRequirement(workspaceId, Required(requirementId));

    // The local service refuses a blank ID with the same failure, and trims an ID the same way.
    private static string Required(string id) => string.IsNullOrWhiteSpace(id) ? throw new DesignerValidationException("The ID is required.") : id.Trim();
}
