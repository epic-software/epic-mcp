using System.ComponentModel;
using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Workspace.Contracts;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Exposes Designer processes through the MCP capability boundary.
/// </summary>
/// <remarks>
/// The class and its tool methods are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text into
/// the input schema, where a model reads it.
/// </remarks>
[McpServerToolType]
internal sealed partial class DesignerProcessTools(IDesignerProcesses service, DesignerModelStorages storages, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Names the tool that lists scenarios, for the prompts that guide a workflow.
    /// </summary>
    internal const string ScenarioListName = "designer_scenario_list";

    /// <summary>
    /// Names the tool that saves a scenario, for the prompts that guide a workflow.
    /// </summary>
    internal const string ScenarioSaveName = "designer_scenario_save";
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
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="domainId">ID of the context, from designer_domain_list.</param>
    /// <param name="storage">The storage that keeps the models. Omit it to read this PC.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The scenarios, or an error result.</returns>
    [McpServerTool(Name = ScenarioListName, Title = "List scenarios", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(ScenarioList))]
    [Description("Lists the scenarios of one context definition with their full narrative, catalogue placement, root flow and version.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> ListScenarios(Guid workspaceId, string domainId,
        [Description(DesignerModelStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, storage, async models =>
            new ScenarioList(await models.Processes.ListScenariosAsync(workspaceId, domainId, cancellationToken).ConfigureAwait(false)));

    /// <summary>
    /// Saves a scenario using its stable ID and current version. Supply a new flow ID to create and attach its root flow in the same operation.
    /// </summary>
    /// <param name="request">The scenario to create or edit.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>The saved scenario, or an error result.</returns>
    [McpServerTool(Name = ScenarioSaveName, Title = "Save a scenario", ReadOnly = false, Destructive = true, Idempotent = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(ScenarioDetail))]
    [Description("Saves the title and narrative of one catalogue scenario. Supply the current version for an existing scenario. For a new scenario with steps and requirement links, use designer_scenario_create. Supply an unused flow ID here to create and attach an empty root.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> SaveScenario(SaveScenario request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], () =>
            service.SaveScenarioAsync(request, cancellationToken));

    /// <summary>
    /// Saves a section's complete versioned order while preserving scenario groups.
    /// </summary>
    /// <param name="request">The section and its complete new order.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>The scenarios of the section in their new order, or an error result.</returns>
    [McpServerTool(Name = ScenarioReorderName, Title = "Reorder scenarios", ReadOnly = false, Destructive = false, Idempotent = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(ScenarioList))]
    [Description("Saves the scenario order for one section. Supply each scenario ID and its current version, and keep grouped scenarios together.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.App, McpUiToolVisibility.Model])]
    public partial Task<CallToolResult> ReorderScenarios(ReorderScenarios request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], async () =>
            new ScenarioList(await service.ReorderScenariosAsync(request, cancellationToken).ConfigureAwait(false)));

    /// <summary>
    /// Assigns or clears a scenario's root flow.
    /// </summary>
    /// <param name="request">The scenario, the root flow to assign or null, and the scenario's version.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>The scenario with its new flow reference, or an error result.</returns>
    [McpServerTool(Name = ScenarioFlowSetName, Title = "Set a scenario's root flow", ReadOnly = false, Destructive = false, Idempotent = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(ScenarioDetail))]
    [Description("Assigns an existing parentless root in the same context to one scenario, or clears the root reference. Use designer_flow_save to reparent a flow.")]
    public partial Task<CallToolResult> SetScenarioFlow(SetScenarioFlow request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], () =>
            service.SetScenarioFlowAsync(request, cancellationToken));

    /// <summary>
    /// Lists process flows in the selected workspace and domain.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="domainId">ID of the context, from designer_domain_list.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The flows, or an error result.</returns>
    [McpServerTool(Name = FlowListName, Title = "List process flows", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(FlowList))]
    [Description("Lists every process flow of one context definition, without steps. Use it to find a root flow or a parent flow by ID.")]
    public partial Task<CallToolResult> ListFlows(Guid workspaceId, string domainId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Read, DesignerActions.Read], async () =>
            new FlowList(await service.ListFlowsAsync(workspaceId, domainId, cancellationToken).ConfigureAwait(false)));

    /// <summary>
    /// Reads one process flow and its directly owned steps.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="domainId">ID of the context, from designer_domain_list.</param>
    /// <param name="flowId">ID of the flow, from designer_flow_list or a scenario's processFlowId.</param>
    /// <param name="storage">The storage that keeps the models. Omit it to read this PC.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The flow with its steps, or an error result.</returns>
    [McpServerTool(Name = FlowReadName, Title = "Read a process flow", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(ProcessFlowResult))]
    [Description("Reads one process flow, its own steps (retired ones included) and the positions its child flows take.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> ReadFlow(Guid workspaceId, string domainId, Guid flowId,
        [Description(DesignerModelStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, storage, models => models.Processes.ReadFlowAsync(workspaceId, domainId, flowId, cancellationToken));

    /// <summary>
    /// Creates or edits one flow and its supplied step changes. Supply current structure versions when editing.
    /// </summary>
    /// <param name="request">The flow, its placement and the step and child changes.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>The saved flow with its steps, or an error result.</returns>
    [McpServerTool(Name = FlowSaveName, Title = "Save a process flow", ReadOnly = false, Destructive = true, Idempotent = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(ProcessFlowResult))]
    [Description("Saves one existing or new flow and its supplied step and child-position edits. Omitted steps stay as they are. Active steps and direct child flows share the same positions. Supply the latest structure versions for the flow and affected parents. This operation creates no catalogue scenario.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> SaveFlow(SaveProcessFlow request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], () =>
            service.SaveFlowAsync(request, cancellationToken));
}
