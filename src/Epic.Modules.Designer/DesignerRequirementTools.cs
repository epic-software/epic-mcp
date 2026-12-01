using System.ComponentModel;
using Epic.Designer.Contracts;
using Epic.Mcp;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Exposes Designer requirements through the MCP capability boundary.
/// </summary>
[McpServerToolType]
internal sealed class DesignerRequirementTools(IDesignerRequirements service, ICapabilityAuthorization authorization)
{
    private const string RequirementListName = "designer_requirement_list";
    private const string RequirementLinkName = "designer_requirement_link";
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
    [McpServerTool(Name = RequirementListName, ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Lists shared requirement IDs, descriptions and wording versions.")]
    public Task<CallToolResult> ListRequirements(Guid workspaceId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            new { requirements = service.ListRequirements(workspaceId, cancellationToken) });

    /// <summary>
    /// Applies a shared requirement to one step or reactivates an existing link.
    /// </summary>
    [McpServerTool(Name = RequirementLinkName, ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Applies a shared requirement to one step or reactivates an existing link.")]
    public Task<CallToolResult> LinkRequirement(LinkStepRequirement request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            service.LinkRequirement(request, cancellationToken));

    /// <summary>
    /// Unlinks a requirement from one step while retaining its implementation history.
    /// </summary>
    [McpServerTool(Name = RequirementUnlinkName, ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Unlinks a requirement from one step while retaining its implementation history.")]
    public Task<CallToolResult> UnlinkRequirement(Guid workspaceId, Guid stepId, string requirementId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () => { service.UnlinkRequirement(workspaceId, stepId, requirementId, cancellationToken); return new { saved = true }; });

    /// <summary>
    /// Edits shared requirement wording using the current wording version.
    /// </summary>
    [McpServerTool(Name = RequirementEditName, ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Edits shared requirement wording using the current wording version.")]
    public Task<CallToolResult> EditRequirement(EditRequirement request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            service.EditRequirement(request, cancellationToken));
}
