using System.ComponentModel;
using Epic.Designer.Contracts;
using Epic.Mcp;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Carries work-item operations across the Designer capability boundary.
/// </summary>
[McpServerToolType]
internal sealed class DesignerWorkItemTools(IDesignerWorkItems service, ICapabilityAuthorization authorization)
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
    [McpServerTool(Name = ProvidersName, ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Lists existing workspace provider connections that support work-item links.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public Task<CallToolResult> ListProviders(Guid workspaceId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            new { connections = service.ListProviders(workspaceId, cancellationToken) });

    /// <summary>
    /// Reads the scenario's direct references through their providers.
    /// </summary>
    [McpServerTool(Name = ScenarioReadName, ReadOnly = true, Destructive = false, OpenWorld = true)]
    [Description("Lists a scenario's direct work-item references with currently authorized metadata.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public Task<CallToolResult> ListScenarioAsync(Guid workspaceId, string domainId, string scenarioId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            service.ReadScenarioAsync(workspaceId, domainId, scenarioId, cancellationToken));

    /// <summary>
    /// Links the resolved item to the scenario.
    /// </summary>
    [McpServerTool(Name = ScenarioLinkName, ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("Links an item by provider ID or URL to a scenario using its existing provider connection.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public Task<CallToolResult> LinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, Guid providerConnectionId,
        string locator, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            service.LinkScenarioAsync(workspaceId, domainId, scenarioId, providerConnectionId, locator, cancellationToken));

    /// <summary>
    /// Removes the selected scenario association locally.
    /// </summary>
    [McpServerTool(Name = ScenarioUnlinkName, ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Removes a scenario's local work-item association by its reference ID.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public Task<CallToolResult> UnlinkScenario(Guid workspaceId, string domainId, string scenarioId, Guid referenceId,
        CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
        {
            service.UnlinkScenario(workspaceId, domainId, scenarioId, referenceId, cancellationToken);
            return new { removed = true };
        });

    /// <summary>
    /// Links the resolved item to the workspace requirement.
    /// </summary>
    [McpServerTool(Name = RequirementLinkName, ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = true)]
    [Description("Links an item by provider ID or URL to a workspace requirement, across all its step uses.")]
    public Task<CallToolResult> LinkRequirementAsync(Guid workspaceId, string requirementId, Guid providerConnectionId, string locator,
        CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            service.LinkRequirementAsync(workspaceId, requirementId, providerConnectionId, locator, cancellationToken));

    /// <summary>
    /// Removes the selected requirement association locally.
    /// </summary>
    [McpServerTool(Name = RequirementUnlinkName, ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Removes a requirement's local work-item association by its reference ID.")]
    public Task<CallToolResult> UnlinkRequirement(Guid workspaceId, string requirementId, Guid referenceId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
        {
            service.UnlinkRequirement(workspaceId, requirementId, referenceId, cancellationToken);
            return new { removed = true };
        });
}
