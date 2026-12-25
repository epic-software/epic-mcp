using System.ComponentModel;
using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Workspace.Contracts;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Exposes Designer traces through the MCP capability boundary.
/// </summary>
/// <remarks>
/// The class and its tool methods are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text into
/// the input schema, where a model reads it. Both traces carry work item titles read from a provider, so their
/// results are framed as third-party text.
/// </remarks>
[McpServerToolType]
internal sealed partial class DesignerTraceTools(DesignerEvidenceStorages storages, ICapabilityAuthorization authorization)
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
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="domainId">ID of the context, from designer_domain_list.</param>
    /// <param name="scenarioId">ID of the scenario, from designer_scenario_list.</param>
    /// <param name="storage">The storage that keeps the record. Omit it to work on this PC.</param>
    /// <param name="cancellationToken">Cancels the provider checks and the read.</param>
    /// <returns>The trace, or an error result.</returns>
    [McpServerTool(Name = ScenarioTraceName, Title = "Trace a scenario", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(ScenarioTraceResult))]
    [Description("Reads a scenario with its flows, active steps, the requirements linked to those steps, the latest assessment per Git source and branch, and linked work items. Start here to record implementation evidence. " + ThirdPartyText.ToolDescription)]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> ReadScenarioTraceAsync(Guid workspaceId, string domainId, string scenarioId,
        [Description(DesignerEvidenceStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, writes: false, storage, async services =>
            ScenarioTraceResult.From(await services.Traces.ReadScenarioTraceAsync(workspaceId, domainId, scenarioId, cancellationToken).ConfigureAwait(false)));

    /// <summary>
    /// Reads a requirement and every active step that adopts it.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="requirementId">ID of the requirement, from designer_requirement_list.</param>
    /// <param name="storage">The storage that keeps the record. Omit it to work on this PC.</param>
    /// <param name="cancellationToken">Cancels the provider checks and the read.</param>
    /// <returns>The requirement trace, or an error result.</returns>
    [McpServerTool(Name = RequirementReadName, Title = "Read a requirement and its uses", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(RequirementTraceResult))]
    [Description("Reads a requirement, the steps that adopt it and their latest authorized implementation assessments. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> ReadRequirementAsync(Guid workspaceId, string requirementId,
        [Description(DesignerEvidenceStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, writes: false, storage, async services =>
            RequirementTraceResult.From(await services.Traces.ReadRequirementAsync(workspaceId, requirementId, cancellationToken).ConfigureAwait(false)));
}
