using System.ComponentModel;
using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Workspace.Contracts;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Exposes Designer definitions through the MCP capability boundary.
/// </summary>
[McpServerToolType]
internal sealed class DesignerDefinitionTools(IDesignerDefinitions service, IWorkspaceCatalogQueryService catalog,
    ICapabilityAuthorization authorization)
{
    private const string WorkspaceListName = "designer_workspace_list";
    private const string DomainListName = "designer_domain_list";
    private const string DomainReadName = "designer_domain_read";
    private const string DomainSaveName = "designer_domain_save";
    private const string ConceptSaveName = "designer_concept_save";
    private const string MemberCreateName = "designer_member_create";
    private const string FieldSaveName = "designer_field_save";
    private const string FieldRemoveName = "designer_field_remove";
    private const string RelationshipSaveName = "designer_relationship_save";
    private const string RelationshipRemoveName = "designer_relationship_remove";

    /// <summary>
    /// Declares exactly the tools registered by this class.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } =
    [
        new("tool", WorkspaceListName),
        new("tool", DomainListName),
        new("tool", DomainReadName),
        new("tool", DomainSaveName),
        new("tool", ConceptSaveName),
        new("tool", MemberCreateName),
        new("tool", FieldSaveName),
        new("tool", FieldRemoveName),
        new("tool", RelationshipSaveName),
        new("tool", RelationshipRemoveName)
    ];

    /// <summary>
    /// Offers only the workspaces the operator permits for context definitions.
    /// </summary>
    [McpServerTool(Name = WorkspaceListName, ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Lists the Epic workspaces available to Designer.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public Task<CallToolResult> ListWorkspaces(CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            new
            {
                workspaces = catalog.ListWorkspaces(WorkspaceCatalogScope.OrganizationId, cancellationToken)
                .Select(workspace => new { workspace.Id, workspace.Code, workspace.Name }).ToArray()
            });

    /// <summary>
    /// Lists authored context definitions within one Epic workspace.
    /// </summary>
    [McpServerTool(Name = DomainListName, ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Lists context definitions owned by the selected Epic workspace.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public Task<CallToolResult> ListDomains(Guid workspaceId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            new { domains = service.ListDomains(workspaceId, cancellationToken) });

    /// <summary>
    /// Reads a workspace's context definition and its concept graph.
    /// </summary>
    [McpServerTool(Name = DomainReadName, ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Reads a workspace's context definition and its concept graph.")]
    public Task<CallToolResult> ReadDomain(Guid workspaceId, string domainId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            service.ReadDomain(workspaceId, domainId, cancellationToken));

    /// <summary>
    /// Creates or edits a workspace's context definition. Supply the current version when editing.
    /// </summary>
    [McpServerTool(Name = DomainSaveName, ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Creates or edits a workspace's context definition. Supply the current version when editing.")]
    public Task<CallToolResult> SaveDomain(Guid workspaceId, DomainInput input, string? domainId = null, CancellationToken cancellationToken = default) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            service.SaveDomain(workspaceId, domainId, input, cancellationToken));

    /// <summary>
    /// Creates or edits a concept in a domain.
    /// </summary>
    [McpServerTool(Name = ConceptSaveName, ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Creates or edits a concept in a domain.")]
    public Task<CallToolResult> SaveConcept(Guid workspaceId, string domainId, ConceptInput input, string? conceptId = null, CancellationToken cancellationToken = default) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            service.SaveConcept(workspaceId, domainId, conceptId, input, cancellationToken));

    /// <summary>
    /// Creates a contained concept and its ownership together.
    /// </summary>
    [McpServerTool(Name = MemberCreateName, ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Creates a contained concept and its ownership together.")]
    public Task<CallToolResult> CreateMember(Guid workspaceId, string domainId, string sourceId, string role, ConceptInput input, CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            service.CreateMember(workspaceId, domainId, sourceId, role, input, cancellationToken));

    /// <summary>
    /// Creates or edits an owned field.
    /// </summary>
    [McpServerTool(Name = FieldSaveName, ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Creates or edits an owned field.")]
    public Task<CallToolResult> SaveField(Guid workspaceId, string domainId, string conceptId, FieldInput input, string? fieldId = null,
        CancellationToken cancellationToken = default) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            service.SaveField(workspaceId, domainId, conceptId, fieldId, input, cancellationToken));

    /// <summary>
    /// Removes an owned field.
    /// </summary>
    [McpServerTool(Name = FieldRemoveName, ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Removes an owned field. Supply the field's current version.")]
    public Task<CallToolResult> RemoveField(Guid workspaceId, string domainId, string conceptId, string fieldId, long expectedVersion,
        CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
        {
            service.RemoveField(workspaceId, domainId, conceptId, fieldId, expectedVersion, cancellationToken);
            return new { removed = true };
        });

    /// <summary>
    /// Saves the concept relationship at the source role.
    /// </summary>
    [McpServerTool(Name = RelationshipSaveName, ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Saves the concept relationship at the source role. Omit expectedVersion for a free role. Supply the relationship's current version to replace it.")]
    public Task<CallToolResult> SaveRelationship(Guid workspaceId, string domainId, string sourceId, string role, string targetId, string kind,
        long? expectedVersion = null, CancellationToken cancellationToken = default) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            service.SaveRelationship(workspaceId, domainId, sourceId, role, targetId, kind, expectedVersion, cancellationToken));

    /// <summary>
    /// Removes a role from the source concept.
    /// </summary>
    [McpServerTool(Name = RelationshipRemoveName, ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Removes a role from the source concept. Supply the relationship's current version.")]
    public Task<CallToolResult> RemoveRelationship(Guid workspaceId, string domainId, string sourceId, string role, long expectedVersion,
        CancellationToken cancellationToken) =>
        DesignerToolPolicy.Run(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
        {
            service.RemoveRelationship(workspaceId, domainId, sourceId, role, expectedVersion, cancellationToken);
            return new { removed = true };
        });
}
