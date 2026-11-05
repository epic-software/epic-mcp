using Epic.Mcp;
using Epic.Labs.Workspace.Definitions;
using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Labs.Workspace;

/// <summary>Projects the Workspace application operations onto explicit MCP contracts.</summary>
[McpServerToolType]
internal sealed class WorkspaceTools(DefinitionService service, WorkspaceRegistration registration,
    ICapabilityAuthorization authorization)
{
    /// <summary>Uses a stable URI so hosts can associate this View with its tools.</summary>
    internal const string Uri = "ui://epic/workspace/app.html";

    /// <summary>Gives composition the exact registered tool inventory.</summary>
    internal static IReadOnlyList<string> Names { get; } = [
        "workspace_open",
        "create_workspace",
        "workspace_browse_folders",
        "workspace_launch",
        "workspace_model_get",
        "workspace_review_catalog",
        "workspace_findings_list",
        "workspace_flag_decide",
        "workspace_context_create",
        "workspace_context_update",
        "workspace_concept_create",
        "workspace_concept_update",
        "workspace_field_create",
        "workspace_field_update",
        "workspace_field_delete",
        "workspace_member_create",
        "workspace_relationship_save",
        "workspace_relationship_delete"];

    /// <summary>Opens setup until the catalog has a workspace, then opens Epic Workspace.</summary>
    [McpServerTool(Name = "workspace_open", ReadOnly = true, Destructive = false, Title = "Open Epic Workspace")]
    [Description("Opens Epic Workspace, or shows setup when no workspace has been registered yet.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    [McpMeta("openai/ui", JsonValue = """{"entrypoints":[{"type":"thread"}]}""")]
    public CallToolResult Open(CancellationToken cancellationToken) => Run("workspace.read", () =>
    {
        var entry = registration.Entry();
        if (entry.FirstWorkspace) return Result(entry, "Open the Epic view to create your first workspace.");

        var model = service.Read(cancellationToken);
        var counts = new { entry.Mode, entry.Workspace, contextCount = model.BoundedContexts.Length, conceptCount = model.Concepts.Length, relationshipCount = model.Relationships.Length };
        return Result(counts, $"Epic Workspace: {counts.contextCount} bounded contexts, {counts.conceptCount} concepts and {counts.relationshipCount} relationships.");
    });

    /// <summary>Opens a fresh draft when the user asks to create an Epic workspace.</summary>
    [McpServerTool(Name = "create_workspace", ReadOnly = true, Destructive = false, Title = "Create Epic Workspace")]
    [Description("Shows the setup screen when the user asks to create a new Epic workspace. The user names it, selects repository folders, and launches it from the view.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public CallToolResult CreateWorkspace() => Run("workspace.write", () =>
        Result(registration.Entry(create: true), "Name the workspace and choose its repository folders in the Epic view."));

    /// <summary>Provides folder navigation for the user's checkout selection.</summary>
    [McpServerTool(Name = "workspace_browse_folders", ReadOnly = true, Destructive = false)]
    [Description("Lists the immediate child folders of an absolute path on the Epic host for the setup folder picker.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult BrowseFolders(CancellationToken cancellationToken, string? path = null) => Run("workspace.write", () =>
        Result(registration.BrowseFolders(path, cancellationToken)));

    /// <summary>Registers the confirmed draft and its checkout folders as one operation.</summary>
    [McpServerTool(Name = "workspace_launch", ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Registers the workspace and selected repository folders with their names and short keys.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult LaunchWorkspace(Guid draftId, string name, WorkspaceRepositoryInput[] repositories, CancellationToken cancellationToken) => Run("workspace.write", () =>
    {
        var workspace = registration.Launch(draftId, name, repositories, cancellationToken);
        return Result(new { workspace.Id, workspace.Code, workspace.Name });
    });

    /// <summary>Loads the current domain model.</summary>
    [McpServerTool(Name = "workspace_model_get", ReadOnly = true, Destructive = false)]
    [Description("Loads the current domain model.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult GetModel(CancellationToken cancellationToken) => Run("workspace.read", () =>
    {
        return Result(service.Read(cancellationToken));
    });

    /// <summary>Reads repository review records from the selected Findings module.</summary>
    [McpServerTool(Name = "workspace_review_catalog", ReadOnly = true, Destructive = false)]
    [Description("Lists Workspace repositories, pull requests and linked Findings.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public async Task<CallToolResult> GetReviewCatalog(IEnumerable<IWorkspaceReviewCatalog> catalogs,
        CancellationToken cancellationToken)
    {
        authorization.Demand("workspace.read");
        authorization.Demand("findings.query");
        var catalog = catalogs.SingleOrDefault();
        return Result(new { repositories = catalog is null ? [] : await catalog.ReadAsync(cancellationToken) });
    }

    /// <summary>Lists persisted Findings in the review overview.</summary>
    [McpServerTool(Name = "workspace_findings_list", ReadOnly = true, Destructive = false)]
    [Description("Lists persisted Findings and their optional pull request numbers.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public async Task<CallToolResult> ListFindings(IEnumerable<IWorkspaceReviewCatalog> catalogs,
        CancellationToken cancellationToken)
    {
        authorization.Demand("workspace.read");
        authorization.Demand("findings.query");
        var catalog = catalogs.SingleOrDefault();
        return Result(new
        {
            findings = catalog is null ? [] : await catalog.ReadFindingsAsync(cancellationToken),
            flags = catalog is null ? [] : await catalog.ReadFlagsAsync(cancellationToken)
        });
    }

    /// <summary>Applies the decision selected by the Workspace user.</summary>
    [McpServerTool(Name = "workspace_flag_decide", ReadOnly = false, Destructive = false)]
    [Description("Accepts or dismisses one raised Flag in the local review.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public async Task<CallToolResult> DecideFlag(string id, bool accept, IEnumerable<IWorkspaceFlagReview> reviews,
        CancellationToken cancellationToken)
    {
        authorization.Demand("workspace.write");
        authorization.Demand("findings.register");
        var review = reviews.SingleOrDefault() ?? throw new InvalidOperationException("The Findings module is unavailable.");
        var findingId = await review.DecideAsync(id, accept, Environment.UserName, DateTimeOffset.UtcNow, cancellationToken);
        return Result(new { saved = true, findingId });
    }

    /// <summary>Creates a bounded context.</summary>
    [McpServerTool(Name = "workspace_context_create", ReadOnly = false, Destructive = false)]
    [Description("Creates a bounded context.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult CreateContext(ContextInput input, CancellationToken cancellationToken) => Run("workspace.write", () =>
    {
        return Result(service.SaveContext(input, null, cancellationToken));
    });

    /// <summary>Updates a bounded context.</summary>
    [McpServerTool(Name = "workspace_context_update", ReadOnly = false, Destructive = false)]
    [Description("Updates a bounded context.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult UpdateContext(string id, ContextInput input, CancellationToken cancellationToken) => Run("workspace.write", () =>
    {
        return Result(service.SaveContext(input, id, cancellationToken));
    });

    /// <summary>Creates a concept within a bounded context.</summary>
    [McpServerTool(Name = "workspace_concept_create", ReadOnly = false, Destructive = false)]
    [Description("Creates a concept within a bounded context.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult CreateConcept(string contextId, ConceptInput input, CancellationToken cancellationToken) => Run("workspace.write", () =>
    {
        return Result(service.SaveConcept(contextId, input, null, cancellationToken));
    });

    /// <summary>Updates a concept within its bounded context.</summary>
    [McpServerTool(Name = "workspace_concept_update", ReadOnly = false, Destructive = false)]
    [Description("Updates a concept within its bounded context.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult UpdateConcept(string contextId, string id, ConceptInput input, CancellationToken cancellationToken) => Run("workspace.write", () =>
    {
        return Result(service.SaveConcept(contextId, input, id, cancellationToken));
    });

    /// <summary>Adds a field to a definition.</summary>
    [McpServerTool(Name = "workspace_field_create", ReadOnly = false, Destructive = false)]
    [Description("Adds a field to a definition.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult CreateField(string contextId, string conceptId, FieldInput input, CancellationToken cancellationToken) => Run("workspace.write", () =>
    {
        return Result(service.SaveField(contextId, conceptId, input, null, cancellationToken));
    });

    /// <summary>Updates a field within its owning definition.</summary>
    [McpServerTool(Name = "workspace_field_update", ReadOnly = false, Destructive = false)]
    [Description("Updates a field within its owning definition.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult UpdateField(string contextId, string conceptId, string id, FieldInput input, CancellationToken cancellationToken) => Run("workspace.write", () =>
    {
        return Result(service.SaveField(contextId, conceptId, input, id, cancellationToken));
    });

    /// <summary>Removes a field from its owning definition.</summary>
    [McpServerTool(Name = "workspace_field_delete", ReadOnly = false, Destructive = true)]
    [Description("Removes a field from its owning definition.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult DeleteField(string contextId, string conceptId, string id, CancellationToken cancellationToken) => Run("workspace.write", () =>
    {
        service.RemoveField(contextId, conceptId, id, cancellationToken);
        return Result(new { removed = true });
    });

    /// <summary>Creates a concept and its containment in one transaction.</summary>
    [McpServerTool(Name = "workspace_member_create", ReadOnly = false, Destructive = false)]
    [Description("Creates a concept and its containment in one transaction.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult CreateMember(string contextId, string sourceId, ConceptInput input, string role, CancellationToken cancellationToken) => Run("workspace.write", () =>
    {
        return Result(service.CreateMember(contextId, sourceId, input, role, cancellationToken));
    });

    /// <summary>Creates or updates the relationship at a source role.</summary>
    [McpServerTool(Name = "workspace_relationship_save", ReadOnly = false, Destructive = false)]
    [Description("Creates or updates the relationship at a source role.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult SaveRelationship(string contextId, string sourceId, RelationshipInput input, CancellationToken cancellationToken) => Run("workspace.write", () =>
    {
        return Result(service.SaveRelationship(contextId, sourceId, input, cancellationToken));
    });

    /// <summary>Removes a relationship by its source role.</summary>
    [McpServerTool(Name = "workspace_relationship_delete", ReadOnly = false, Destructive = true)]
    [Description("Removes a relationship by its source role.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult DeleteRelationship(string contextId, string sourceId, string role, CancellationToken cancellationToken) => Run("workspace.write", () =>
    {
        service.RemoveRelationship(contextId, sourceId, role, cancellationToken);
        return Result(new { removed = true });
    });

    private CallToolResult Run(string action, Func<CallToolResult> operation)
    {
        try
        {
            authorization.Demand(action);
            return operation();
        }
        catch (Exception error) when (error is DefinitionEditException or WorkspaceSetupException)
        {
            return Error(error.Message);
        }
        catch (UnauthorizedAccessException)
        {
            return Error("Workspace access is not authorized.");
        }
    }

    private static CallToolResult Error(string message) => new() { IsError = true, Content = [new TextContentBlock { Text = message }] };

    private static CallToolResult Result<T>(T value, string? summary = null) => new()
    {
        StructuredContent = JsonSerializer.SerializeToElement(value, ModuleContract.Json),
        Content = summary is null ? [] : [new TextContentBlock { Text = summary }]
    };
}
