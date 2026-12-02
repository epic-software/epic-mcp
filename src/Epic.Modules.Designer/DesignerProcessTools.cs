using System.ComponentModel;
using Epic.Designer.Contracts;
using Epic.Mcp;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Exposes Designer processes through the MCP capability boundary.
/// </summary>
[McpServerToolType]
internal sealed class DesignerProcessTools(IDesignerProcesses service, ICapabilityAuthorization authorization)
{
    private const string ScenarioListName = "designer_scenario_list";
    private const string ScenarioSaveName = "designer_scenario_save";
    private const string ScenarioReorderName = "designer_scenario_reorder";
    private const string ScenarioFlowSetName = "designer_scenario_flow_set";
    private const string FlowListName = "designer_flow_list";
    private const string FlowReadName = "designer_flow_read";
    /// <summary>
    /// Names the tool that represents its module capability.
    /// </summary>
    internal const string FlowSaveName = "designer_flow_save";

    /// <summary>
    /// Declares exactly the tools registered by this class.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } =
    [
        new("tool", ScenarioListName),
        new("tool", ScenarioSaveName),
        new("tool", ScenarioReorderName),
        new("tool", ScenarioFlowSetName),
        new("tool", FlowListName),
        new("tool", FlowReadName),
        new("tool", FlowSaveName)
    ];

    /// <summary>
    /// Lists authored scenarios in the selected workspace and domain.
    /// </summary>
    [McpServerTool(Name = ScenarioListName, ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Lists authored scenarios in the selected workspace and domain.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public Task<CallToolResult> ListScenarios(Guid workspaceId, string domainId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            new { scenarios = service.ListScenarios(workspaceId, domainId, cancellationToken) });

    /// <summary>
    /// Saves a scenario using its stable ID and current version. Supply a new flow ID to create and attach its root flow in the same operation.
    /// </summary>
    [McpServerTool(Name = ScenarioSaveName, ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Saves a scenario using its stable ID and current version. Supply a new flow ID to create and attach its root flow in the same operation.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public Task<CallToolResult> SaveScenario(SaveScenario request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            service.SaveScenario(request, cancellationToken));

    /// <summary>
    /// Saves a section's complete versioned order while preserving scenario groups.
    /// </summary>
    [McpServerTool(Name = ScenarioReorderName, ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Saves the scenario order for one section. Supply each scenario ID and its current version, and keep grouped scenarios together.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.App, McpUiToolVisibility.Model])]
    public Task<CallToolResult> ReorderScenarios(ReorderScenarios request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            new { scenarios = service.ReorderScenarios(request, cancellationToken) });

    /// <summary>
    /// Assigns or clears a scenario's root flow.
    /// </summary>
    [McpServerTool(Name = ScenarioFlowSetName, ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Assigns or clears a scenario's root flow.")]
    public Task<CallToolResult> SetScenarioFlow(SetScenarioFlow request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            service.SetScenarioFlow(request, cancellationToken));

    /// <summary>
    /// Lists process flows in the selected workspace and domain.
    /// </summary>
    [McpServerTool(Name = FlowListName, ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Lists process flows in the selected workspace and domain.")]
    public Task<CallToolResult> ListFlows(Guid workspaceId, string domainId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            service.ListFlows(workspaceId, domainId, cancellationToken));

    /// <summary>
    /// Reads one process flow and its directly owned steps.
    /// </summary>
    [McpServerTool(Name = FlowReadName, ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Reads one process flow and its directly owned steps.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public Task<CallToolResult> ReadFlow(Guid workspaceId, string domainId, Guid flowId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            service.ReadFlow(workspaceId, domainId, flowId, cancellationToken));

    /// <summary>
    /// Creates or edits one flow and its supplied step changes. Supply current structure versions when editing.
    /// </summary>
    [McpServerTool(Name = FlowSaveName, ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Creates or edits one flow and its supplied step changes. Supply current structure versions when editing.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public Task<CallToolResult> SaveFlow(SaveProcessFlow request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            service.SaveFlow(request, cancellationToken));
}
