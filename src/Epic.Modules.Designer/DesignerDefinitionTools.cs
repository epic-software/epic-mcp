using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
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
/// <remarks>
/// The class and its tool methods are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text into
/// the input schema, where a model reads it. The description attribute on a method stays the text a model reads
/// for the tool itself.
/// </remarks>
[McpServerToolType]
internal sealed partial class DesignerDefinitionTools(IDesignerDefinitions service, DesignerModelStorages storages,
    ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Names the tool that lists workspaces, for the prompts that guide a workflow.
    /// </summary>
    internal const string WorkspaceListName = "designer_workspace_list";

    /// <summary>
    /// Names the tool that lists context definitions, for the prompts that guide a workflow.
    /// </summary>
    internal const string DomainListName = "designer_domain_list";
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
    /// <param name="storage">The storage whose workspaces are listed. Omit it to list those of this PC.</param>
    /// <param name="cancellationToken">Cancels the catalog read.</param>
    /// <returns>The workspaces, or an error result when the caller lacks the capability.</returns>
    [McpServerTool(Name = WorkspaceListName, Title = "List Designer workspaces", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DesignerWorkspaceList))]
    [Description("Lists the Epic workspaces available to Designer. Start here: every other Designer tool needs a workspaceId from this list.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> ListWorkspaces(
        [Description(DesignerModelStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, storage, async models =>
            new DesignerWorkspaceList([.. (await models.Workspaces.ListWorkspacesAsync(cancellationToken).ConfigureAwait(false)).Workspaces
                .Select(workspace => new DesignerWorkspace(workspace.Id, workspace.Code, workspace.Name))]));

    /// <summary>
    /// Lists authored context definitions within one Epic workspace.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="storage">The storage that keeps the models. Omit it to read this PC.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The context definitions, or an error result.</returns>
    [McpServerTool(Name = DomainListName, Title = "List context definitions", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DomainList))]
    [Description("Lists the context definitions (domains) of one workspace, without their concepts. Use an ID from it as domainId.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> ListDomains(Guid workspaceId,
        [Description(DesignerModelStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, storage, async models =>
            new DomainList(await models.Definitions.ListDomainsAsync(workspaceId, cancellationToken).ConfigureAwait(false)));

    /// <summary>
    /// Reads a workspace's context definition and its concept graph.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="domainId">ID of the context, from designer_domain_list.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The context with its concepts, fields and relationships, or an error result.</returns>
    [McpServerTool(Name = DomainReadName, Title = "Read a context definition", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DomainModel))]
    [Description("Reads one context definition with all its concepts, fields and relationships, and the version of each for edits.")]
    public partial Task<CallToolResult> ReadDomain(Guid workspaceId, string domainId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Read, DesignerActions.Read], () =>
            service.ReadDomainAsync(workspaceId, domainId, cancellationToken));

    /// <summary>
    /// Creates or edits a workspace's context definition. Supply the current version when editing.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="input">The authored details of the context.</param>
    /// <param name="domainId">ID of the context to edit, from designer_domain_list. Omit to create a new context.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>The saved context, or an error result.</returns>
    [McpServerTool(Name = DomainSaveName, Title = "Save a context definition", ReadOnly = false, Destructive = true, Idempotent = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DomainDetail))]
    [Description("Creates or edits a workspace's context definition. Supply the current version when editing.")]
    public partial Task<CallToolResult> SaveDomain(Guid workspaceId, DomainInput input, string? domainId = null, CancellationToken cancellationToken = default) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], () =>
            service.SaveDomainAsync(workspaceId, domainId, input, cancellationToken));

    /// <summary>
    /// Creates or edits a concept in a domain.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="domainId">ID of the context that owns the concept, from designer_domain_list.</param>
    /// <param name="input">The authored details of the concept.</param>
    /// <param name="conceptId">ID of the concept to edit, from designer_domain_read. Omit to create a new concept.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>The saved concept, or an error result.</returns>
    [McpServerTool(Name = ConceptSaveName, Title = "Save a concept", ReadOnly = false, Destructive = true, Idempotent = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(ConceptDetail))]
    [Description("Creates or edits a concept in a context definition. Supply the concept's current version when editing. To create a concept owned by another, use designer_member_create.")]
    public partial Task<CallToolResult> SaveConcept(Guid workspaceId, string domainId, ConceptInput input, string? conceptId = null, CancellationToken cancellationToken = default) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], () =>
            service.SaveConceptAsync(workspaceId, domainId, conceptId, input, cancellationToken));

    /// <summary>
    /// Creates a contained concept and its ownership together.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="domainId">ID of the context, from designer_domain_list.</param>
    /// <param name="sourceId">ID of the classified concept that will contain the new one, from designer_domain_read.</param>
    /// <param name="role">Name of the containing role on the source concept, such as lines; at most 120 characters and not yet used on that concept.</param>
    /// <param name="input">The authored details of the new concept. Its kind must be Entity or ValueObject.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>The new concept, or an error result.</returns>
    [McpServerTool(Name = MemberCreateName, Title = "Create a contained concept", ReadOnly = false, Destructive = false, Idempotent = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(ConceptDetail))]
    [Description("Creates a new concept and a Contains relationship from an existing concept to it, in one step.")]
    public partial Task<CallToolResult> CreateMember(Guid workspaceId, string domainId, string sourceId, string role, ConceptInput input, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], () =>
            service.CreateMemberAsync(workspaceId, domainId, sourceId, role, input, cancellationToken));

    /// <summary>
    /// Creates or edits an owned field.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="domainId">ID of the context, from designer_domain_list.</param>
    /// <param name="conceptId">ID of the concept that owns the field, from designer_domain_read.</param>
    /// <param name="input">The authored details of the field.</param>
    /// <param name="fieldId">ID of the field to edit, from designer_domain_read. Omit to create a new field.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>The saved field, or an error result.</returns>
    [McpServerTool(Name = FieldSaveName, Title = "Save a field", ReadOnly = false, Destructive = true, Idempotent = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(FieldDetail))]
    [Description("Creates or edits a field of a concept. Supply the field's current version when editing.")]
    public partial Task<CallToolResult> SaveField(Guid workspaceId, string domainId, string conceptId, FieldInput input, string? fieldId = null,
        CancellationToken cancellationToken = default) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], () =>
            service.SaveFieldAsync(workspaceId, domainId, conceptId, fieldId, input, cancellationToken));

    /// <summary>
    /// Removes an owned field.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="domainId">ID of the context, from designer_domain_list.</param>
    /// <param name="conceptId">ID of the concept that owns the field, from designer_domain_read.</param>
    /// <param name="fieldId">ID of the field to remove, from designer_domain_read.</param>
    /// <param name="expectedVersion">Current version of the field, from designer_domain_read. A different version is refused as a stale edit.</param>
    /// <param name="cancellationToken">Cancels the removal before it commits.</param>
    /// <returns>A confirmation, or an error result.</returns>
    [McpServerTool(Name = FieldRemoveName, Title = "Remove a field", ReadOnly = false, Destructive = true, Idempotent = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DesignerRemoved))]
    [Description("Removes an owned field. Supply the field's current version.")]
    public partial Task<CallToolResult> RemoveField(Guid workspaceId, string domainId, string conceptId, string fieldId, long expectedVersion,
        CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], async () =>
        {
            await service.RemoveFieldAsync(workspaceId, domainId, conceptId, fieldId, expectedVersion, cancellationToken).ConfigureAwait(false);
            return DesignerRemoved.Instance;
        });

    /// <summary>
    /// Saves the concept relationship at the source role.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="domainId">ID of the context that owns both concepts, from designer_domain_list.</param>
    /// <param name="sourceId">ID of the concept that holds the role, from designer_domain_read.</param>
    /// <param name="role">Name of the role on the source concept, at most 120 characters. With sourceId it identifies the relationship.</param>
    /// <param name="targetId">ID of the concept the role points to, from designer_domain_read.</param>
    /// <param name="kind">Contains when the source owns the target (both classified, target an Entity or ValueObject), References when it only points to it.</param>
    /// <param name="expectedVersion">Current version of the relationship at this role, from designer_domain_read. Omit when the role is free.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>The saved relationship, or an error result.</returns>
    [McpServerTool(Name = RelationshipSaveName, Title = "Save a relationship", ReadOnly = false, Destructive = true, Idempotent = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(RelationshipDetail))]
    [Description("Saves the concept relationship at the source role. Omit expectedVersion for a free role. Supply the relationship's current version to replace it.")]
    public partial Task<CallToolResult> SaveRelationship(Guid workspaceId, string domainId, string sourceId, string role, string targetId,
        [AllowedValues("Contains", "References")] string kind, long? expectedVersion = null, CancellationToken cancellationToken = default) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], () =>
            service.SaveRelationshipAsync(workspaceId, domainId, sourceId, role, targetId, kind, expectedVersion, cancellationToken));

    /// <summary>
    /// Removes a role from the source concept.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="domainId">ID of the context, from designer_domain_list.</param>
    /// <param name="sourceId">ID of the concept that holds the role, from designer_domain_read.</param>
    /// <param name="role">Name of the role to remove from the source concept.</param>
    /// <param name="expectedVersion">Current version of the relationship, from designer_domain_read. A different version is refused as a stale edit.</param>
    /// <param name="cancellationToken">Cancels the removal before it commits.</param>
    /// <returns>A confirmation, or an error result.</returns>
    [McpServerTool(Name = RelationshipRemoveName, Title = "Remove a relationship", ReadOnly = false, Destructive = true, Idempotent = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DesignerRemoved))]
    [Description("Removes a role from the source concept. Both concepts stay. Supply the relationship's current version.")]
    public partial Task<CallToolResult> RemoveRelationship(Guid workspaceId, string domainId, string sourceId, string role, long expectedVersion,
        CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [WorkspaceActions.Write, DesignerActions.Write], async () =>
        {
            await service.RemoveRelationshipAsync(workspaceId, domainId, sourceId, role, expectedVersion, cancellationToken).ConfigureAwait(false);
            return DesignerRemoved.Instance;
        });
}
