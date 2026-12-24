using System.ComponentModel;
using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Workspace.Contracts;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Carries work-item operations across the Designer capability boundary.
/// </summary>
/// <remarks>
/// The class and its tool methods are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text into
/// the input schema, where a model reads it. The tools that return work item titles frame them as third-party text.
/// </remarks>
[McpServerToolType]
internal sealed partial class DesignerWorkItemTools(IDesignerWorkItems service, DesignerEvidenceStorages storages, ICapabilityAuthorization authorization)
{
    private const string ProvidersName = "designer_work_item_provider_list";
    private const string ScenarioReadName = "designer_scenario_work_item_list";
    private const string ScenarioLinkName = "designer_scenario_work_item_link";
    private const string ScenarioUnlinkName = "designer_scenario_work_item_unlink";
    private const string RequirementLinkName = "designer_requirement_work_item_link";
    private const string RequirementUnlinkName = "designer_requirement_work_item_unlink";

    /// <summary>
    /// Declares the tools owned by this workflow.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } =
    [
        new("tool", ProvidersName),
        new("tool", ScenarioReadName),
        new("tool", ScenarioLinkName),
        new("tool", ScenarioUnlinkName),
        new("tool", RequirementLinkName),
        new("tool", RequirementUnlinkName)
    ];

    /// <summary>
    /// Offers the workspace's existing connections that can resolve work items.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The connections, or an error result.</returns>
    [McpServerTool(Name = ProvidersName, Title = "List work item providers", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(WorkItemProviderList))]
    [Description("Lists existing workspace provider connections that support work-item links. Use an ID from it as providerConnectionId.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> ListProviders(Guid workspaceId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Read, DesignerActions.Read], async () =>
            new WorkItemProviderList(await service.ListProvidersAsync(workspaceId, cancellationToken).ConfigureAwait(false)));

    /// <summary>
    /// Reads the scenario's direct references through their providers.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="domainId">ID of the context, from designer_domain_list.</param>
    /// <param name="scenarioId">ID of the scenario, from designer_scenario_list.</param>
    /// <param name="storage">The storage that keeps the record. Omit it to work on this PC.</param>
    /// <param name="cancellationToken">Cancels the provider reads.</param>
    /// <returns>The linked work items, or an error result.</returns>
    [McpServerTool(Name = ScenarioReadName, Title = "List a scenario's work items", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(WorkItemLinksResult))]
    [Description("Lists a scenario's direct work-item references with currently authorized metadata. With storage connected it shows each item as it was recorded on the host, without a check at the provider. " + ThirdPartyText.ToolDescription)]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> ListScenarioAsync(Guid workspaceId, string domainId, string scenarioId,
        [Description(DesignerEvidenceStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, writes: false, storage, async services =>
            WorkItemLinksResult.From(await services.WorkItems.ReadScenarioAsync(workspaceId, domainId, scenarioId, cancellationToken).ConfigureAwait(false)));

    /// <summary>
    /// Links the resolved item to the scenario.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="domainId">ID of the context, from designer_domain_list.</param>
    /// <param name="scenarioId">ID of the scenario, from designer_scenario_list.</param>
    /// <param name="providerConnectionId">ID of the provider connection, from designer_work_item_provider_list.</param>
    /// <param name="locator">The provider's own ID of the work item, or its web address at the provider.</param>
    /// <param name="storage">The storage that keeps the record. Omit it to work on this PC.</param>
    /// <param name="cancellationToken">Cancels the provider read and the save.</param>
    /// <returns>The link with the work item, or an error result.</returns>
    [McpServerTool(Name = ScenarioLinkName, Title = "Link a work item to a scenario", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(WorkItemLinkResult))]
    [Description("Links an item by provider ID or URL to a scenario using its existing provider connection. " + ThirdPartyText.ToolDescription)]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> LinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, Guid providerConnectionId,
        string locator,
        [Description(DesignerEvidenceStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, writes: true, storage, async services =>
            WorkItemLinkResult.From(await services.WorkItems.LinkScenarioAsync(workspaceId, domainId, scenarioId, providerConnectionId, locator, cancellationToken)
                .ConfigureAwait(false)));

    /// <summary>
    /// Removes the selected scenario association locally.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="domainId">ID of the context, from designer_domain_list.</param>
    /// <param name="scenarioId">ID of the scenario, from designer_scenario_list.</param>
    /// <param name="referenceId">Reference ID of the link, from designer_scenario_work_item_list.</param>
    /// <param name="storage">The storage that keeps the record. Omit it to work on this PC.</param>
    /// <param name="cancellationToken">Cancels the removal before it commits.</param>
    /// <returns>A confirmation, or an error result.</returns>
    [McpServerTool(Name = ScenarioUnlinkName, Title = "Unlink a work item from a scenario", ReadOnly = false, Destructive = true, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DesignerRemoved))]
    [Description("Removes a scenario's local work-item association by its reference ID. The work item itself is not changed.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> UnlinkScenario(Guid workspaceId, string domainId, string scenarioId, Guid referenceId,
        [Description(DesignerEvidenceStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, writes: true, storage, async services =>
        {
            await services.WorkItems.UnlinkScenarioAsync(workspaceId, domainId, scenarioId, referenceId, cancellationToken).ConfigureAwait(false);
            return DesignerRemoved.Instance;
        });

    /// <summary>
    /// Links the resolved item to the workspace requirement.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="requirementId">ID of the requirement, from designer_requirement_list.</param>
    /// <param name="providerConnectionId">ID of the provider connection, from designer_work_item_provider_list.</param>
    /// <param name="locator">The provider's own ID of the work item, or its web address at the provider.</param>
    /// <param name="storage">The storage that keeps the record. Omit it to work on this PC.</param>
    /// <param name="cancellationToken">Cancels the provider read and the save.</param>
    /// <returns>The link with the work item, or an error result.</returns>
    [McpServerTool(Name = RequirementLinkName, Title = "Link a work item to a requirement", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(WorkItemLinkResult))]
    [Description("Links an item by provider ID or URL to a workspace requirement, across all its step uses. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> LinkRequirementAsync(Guid workspaceId, string requirementId, Guid providerConnectionId, string locator,
        [Description(DesignerEvidenceStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, writes: true, storage, async services =>
            WorkItemLinkResult.From(await services.WorkItems.LinkRequirementAsync(workspaceId, requirementId, providerConnectionId, locator, cancellationToken)
                .ConfigureAwait(false)));

    /// <summary>
    /// Removes the selected requirement association locally.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="requirementId">ID of the requirement, from designer_requirement_list.</param>
    /// <param name="referenceId">Reference ID of the link, from designer_requirement_read.</param>
    /// <param name="storage">The storage that keeps the record. Omit it to work on this PC.</param>
    /// <param name="cancellationToken">Cancels the removal before it commits.</param>
    /// <returns>A confirmation, or an error result.</returns>
    [McpServerTool(Name = RequirementUnlinkName, Title = "Unlink a work item from a requirement", ReadOnly = false, Destructive = true, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DesignerRemoved))]
    [Description("Removes a requirement's local work-item association by its reference ID. The work item itself is not changed.")]
    public partial Task<CallToolResult> UnlinkRequirement(Guid workspaceId, string requirementId, Guid referenceId,
        [Description(DesignerEvidenceStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, writes: true, storage, async services =>
        {
            await services.WorkItems.UnlinkRequirementAsync(workspaceId, requirementId, referenceId, cancellationToken).ConfigureAwait(false);
            return DesignerRemoved.Instance;
        });
}
