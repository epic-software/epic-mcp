using System.ComponentModel;
using System.Reflection;
using Epic.DomainDrivenDesign.Domain;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.DomainDrivenDesign;

/// <summary>
/// Keeps model editing and its permissions in the module that owns the definitions.
/// </summary>
internal sealed class DomainDrivenDesignTools(DefinitionService service, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Makes module metadata agree with the supported model operations.
    /// </summary>
    internal static IReadOnlyList<string> Names { get; } = ["domain_driven_design_model_get", "domain_driven_design_context_create", "domain_driven_design_context_update", "domain_driven_design_concept_create", "domain_driven_design_concept_update", "domain_driven_design_field_create", "domain_driven_design_field_update", "domain_driven_design_field_delete", "domain_driven_design_member_create", "domain_driven_design_relationship_save", "domain_driven_design_relationship_delete"];

    /// <summary>
    /// Attaches definition tools to the selected app without referencing its implementation.
    /// </summary>
    internal static void Register(IMcpServerBuilder server, string resourceUri) => server.WithTools(
        typeof(DomainDrivenDesignTools).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.GetCustomAttribute<McpServerToolAttribute>() is not null).Select(method =>
            {
                var tool = McpServerTool.Create(method, context => ActivatorUtilities.CreateInstance<DomainDrivenDesignTools>(context.Services!));
                McpApps.SetAppUi(tool, new() { ResourceUri = resourceUri, Visibility = [McpUiToolVisibility.App] });
                return tool;
            }));

    /// <summary>
    /// Loads the current domain model.
    /// </summary>
    [McpServerTool(Name = "domain_driven_design_model_get", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Loads the current domain model.")]
    public CallToolResult GetModel(CancellationToken cancellationToken) => Run(DomainDrivenDesignActions.Read, () =>
    {
        return Result(service.Read(cancellationToken));
    });

    /// <summary>
    /// Establishes a model boundary only after aggregate admission and persistence succeed.
    /// </summary>
    [McpServerTool(Name = "domain_driven_design_context_create", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Creates a bounded context.")]
    public CallToolResult CreateContext(ContextInput input, CancellationToken cancellationToken) => Run(DomainDrivenDesignActions.Write, () =>
    {
        ArgumentNullException.ThrowIfNull(input);
        return Result(service.SaveContext(input, null, cancellationToken));
    });

    /// <summary>
    /// Requires the retained version before replacing a bounded context's authored fields.
    /// </summary>
    [McpServerTool(Name = "domain_driven_design_context_update", ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Updates a bounded context.")]
    public CallToolResult UpdateContext(string id, ContextInput input, CancellationToken cancellationToken) => Run(DomainDrivenDesignActions.Write, () =>
    {
        ArgumentNullException.ThrowIfNull(input);
        return Result(service.SaveContext(input, id, cancellationToken));
    });

    /// <summary>
    /// Admits a new concept within the selected boundary's naming and classification rules.
    /// </summary>
    [McpServerTool(Name = "domain_driven_design_concept_create", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Creates a concept within a bounded context.")]
    public CallToolResult CreateConcept(string contextId, ConceptInput input, CancellationToken cancellationToken) => Run(DomainDrivenDesignActions.Write, () =>
    {
        ArgumentNullException.ThrowIfNull(input);
        return Result(service.SaveConcept(contextId, input, null, cancellationToken));
    });

    /// <summary>
    /// Checks ownership, version and graph validity before replacing a concept's authored fields.
    /// </summary>
    [McpServerTool(Name = "domain_driven_design_concept_update", ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Updates a concept within its bounded context.")]
    public CallToolResult UpdateConcept(string contextId, string id, ConceptInput input, CancellationToken cancellationToken) => Run(DomainDrivenDesignActions.Write, () =>
    {
        ArgumentNullException.ThrowIfNull(input);
        return Result(service.SaveConcept(contextId, input, id, cancellationToken));
    });

    /// <summary>
    /// Reserves a field name within its owning concept before persistence commits it.
    /// </summary>
    [McpServerTool(Name = "domain_driven_design_field_create", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Adds a field to a definition.")]
    public CallToolResult CreateField(string contextId, string conceptId, FieldInput input, CancellationToken cancellationToken) => Run(DomainDrivenDesignActions.Write, () =>
    {
        ArgumentNullException.ThrowIfNull(input);
        return Result(service.SaveField(contextId, conceptId, input, null, cancellationToken));
    });

    /// <summary>
    /// Requires field ownership and the retained version before committing an edit.
    /// </summary>
    [McpServerTool(Name = "domain_driven_design_field_update", ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Updates a field within its owning definition.")]
    public CallToolResult UpdateField(string contextId, string conceptId, string id, FieldInput input, CancellationToken cancellationToken) => Run(DomainDrivenDesignActions.Write, () =>
    {
        ArgumentNullException.ThrowIfNull(input);
        return Result(service.SaveField(contextId, conceptId, input, id, cancellationToken));
    });

    /// <summary>
    /// Removes a field from its owning definition.
    /// </summary>
    [McpServerTool(Name = "domain_driven_design_field_delete", ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Removes a field from its owning definition.")]
    public CallToolResult DeleteField(string contextId, string conceptId, string id, CancellationToken cancellationToken) => Run(DomainDrivenDesignActions.Write, () =>
    {
        service.RemoveField(contextId, conceptId, id, cancellationToken);
        return Result(new { removed = true });
    });

    /// <summary>
    /// Creates a concept and its containment in one transaction.
    /// </summary>
    [McpServerTool(Name = "domain_driven_design_member_create", ReadOnly = false, Destructive = false, OpenWorld = false)]
    [Description("Creates a concept and its containment in one transaction.")]
    public CallToolResult CreateMember(string contextId, string sourceId, ConceptInput input, string role, CancellationToken cancellationToken) => Run(DomainDrivenDesignActions.Write, () =>
    {
        ArgumentNullException.ThrowIfNull(input);
        return Result(service.CreateMember(contextId, sourceId, input, role, cancellationToken));
    });

    /// <summary>
    /// Creates or updates the relationship at a source role.
    /// </summary>
    [McpServerTool(Name = "domain_driven_design_relationship_save", ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Creates or updates the relationship at a source role.")]
    public CallToolResult SaveRelationship(string contextId, string sourceId, RelationshipInput input, CancellationToken cancellationToken) => Run(DomainDrivenDesignActions.Write, () =>
    {
        ArgumentNullException.ThrowIfNull(input);
        return Result(service.SaveRelationship(contextId, sourceId, input, cancellationToken));
    });

    /// <summary>
    /// Removes a relationship by its source role.
    /// </summary>
    [McpServerTool(Name = "domain_driven_design_relationship_delete", ReadOnly = false, Destructive = true, OpenWorld = false)]
    [Description("Removes a relationship by its source role.")]
    public CallToolResult DeleteRelationship(string contextId, string sourceId, string role, CancellationToken cancellationToken) => Run(DomainDrivenDesignActions.Write, () =>
    {
        service.RemoveRelationship(contextId, sourceId, role, cancellationToken);
        return Result(new { removed = true });
    });


    private CallToolResult Run(string action, Func<CallToolResult> operation) =>
        DomainDrivenDesignToolEnvelope.Instance.Run(authorization, action, operation);

    private static CallToolResult Result<T>(T value) => ToolResults.Ok(value);
}
