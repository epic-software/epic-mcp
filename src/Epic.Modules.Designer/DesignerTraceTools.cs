using System.ComponentModel;
using Epic.Designer.Contracts;
using Epic.Mcp;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Exposes Designer traces through the MCP capability boundary.
/// </summary>
[McpServerToolType]
internal sealed class DesignerTraceTools(IDesignerTraces service, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Names the tool that represents its module capability.
    /// </summary>
    internal const string ScenarioTraceName = "designer_scenario_trace";
    private const string RequirementReadName = "designer_requirement_read";

    /// <summary>
    /// Declares exactly the tools registered by this class.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } =
    [
        new("tool", ScenarioTraceName),
        new("tool", RequirementReadName)
    ];

    /// <summary>
    /// Reads the scenario's flows, active steps, linked requirements and current authorized evidence.
    /// </summary>
    [McpServerTool(Name = ScenarioTraceName, ReadOnly = true, Destructive = false, OpenWorld = true)]
    [Description("Reads the scenario's flows, active steps, linked requirements and current authorized evidence.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public Task<CallToolResult> ReadScenarioTraceAsync(Guid workspaceId, string domainId, string scenarioId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            service.ReadScenarioTraceAsync(workspaceId, domainId, scenarioId, cancellationToken));

    /// <summary>
    /// Reads a requirement and every active step that adopts it.
    /// </summary>
    [McpServerTool(Name = RequirementReadName, ReadOnly = true, Destructive = false, OpenWorld = true)]
    [Description("Reads a requirement, the steps that adopt it and their latest authorized implementation assessments.")]
    public Task<CallToolResult> ReadRequirementAsync(Guid workspaceId, string requirementId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () => service.ReadRequirementAsync(workspaceId, requirementId, cancellationToken));
}
