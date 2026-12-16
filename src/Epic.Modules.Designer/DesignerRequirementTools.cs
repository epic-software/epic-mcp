using System.ComponentModel;
using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Workspace.Contracts;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Exposes Designer requirements through the MCP capability boundary.
/// </summary>
/// <remarks>
/// The class and its tool methods are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text into
/// the input schema, where a model reads it.
/// </remarks>
[McpServerToolType]
internal sealed partial class DesignerRequirementTools(IDesignerRequirements service, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Names the shared requirement catalogue used by the authoring prompt.
    /// </summary>
    internal const string RequirementListName = "designer_requirement_list";

    /// <summary>
    /// Names the tool that links a requirement to a step, for the prompts that guide a workflow.
    /// </summary>
    internal const string RequirementLinkName = "designer_requirement_link";

    private const string RequirementUnlinkName = "designer_requirement_unlink";
    private const string RequirementEditName = "designer_requirement_edit";

    /// <summary>
    /// Declares exactly the tools registered by this class.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } =
    [
        new("tool", RequirementListName),
        new("tool", RequirementLinkName),
        new("tool", RequirementUnlinkName),
        new("tool", RequirementEditName)
    ];

    /// <summary>
    /// Lists shared requirement IDs, descriptions and wording versions.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The requirements, or an error result.</returns>
    [McpServerTool(Name = RequirementListName, Title = "List shared requirements", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(RequirementList))]
    [Description("Lists the shared requirements of a workspace with their IDs, wording and wording versions. A requirement can apply to steps in any context of the workspace.")]
    public partial Task<CallToolResult> ListRequirements(Guid workspaceId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Read, DesignerActions.Read], async () =>
            new RequirementList(await service.ListRequirementsAsync(workspaceId, cancellationToken).ConfigureAwait(false)));

    /// <summary>
    /// Applies a shared requirement to one step or reactivates an existing link.
    /// </summary>
    /// <param name="request">The step, the requirement ID and, for a new requirement, its wording.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>The link with the requirement's current wording, or an error result.</returns>
    [McpServerTool(Name = RequirementLinkName, Title = "Link a requirement to a step", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(StepRequirementLinkReceipt))]
    [Description("Applies a shared requirement to one active step, or reactivates an earlier link. A new requirement ID with a description creates the requirement in the same step.")]
    public partial Task<CallToolResult> LinkRequirement(LinkStepRequirement request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], () =>
            service.LinkRequirementAsync(request, cancellationToken));

    /// <summary>
    /// Unlinks a requirement from one step while retaining its implementation history.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="stepId">ID of the step, from designer_scenario_trace or designer_flow_read.</param>
    /// <param name="requirementId">ID of the requirement, from designer_requirement_list.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>A confirmation, or an error result.</returns>
    [McpServerTool(Name = RequirementUnlinkName, Title = "Unlink a requirement from a step", ReadOnly = false, Destructive = true, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DesignerSaved))]
    [Description("Unlinks a requirement from one step while retaining its implementation history. Unlinking a link that is not active changes nothing.")]
    public partial Task<CallToolResult> UnlinkRequirement(Guid workspaceId, Guid stepId, string requirementId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], async () =>
        {
            await service.UnlinkRequirementAsync(workspaceId, stepId, requirementId, cancellationToken).ConfigureAwait(false);
            return DesignerSaved.Instance;
        });

    /// <summary>
    /// Edits shared requirement wording using the current wording version.
    /// </summary>
    /// <param name="request">The requirement, its new wording and the wording version as read.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>The requirement with its new wording, or an error result.</returns>
    [McpServerTool(Name = RequirementEditName, Title = "Edit a requirement's wording", ReadOnly = false, Destructive = true, Idempotent = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(RequirementDetail))]
    [Description("Edits shared requirement wording using the current wording version. The change applies to every step that uses the requirement; earlier assessments are then marked as made against earlier wording.")]
    public partial Task<CallToolResult> EditRequirement(EditRequirement request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], () =>
            service.EditRequirementAsync(request, cancellationToken));
}
