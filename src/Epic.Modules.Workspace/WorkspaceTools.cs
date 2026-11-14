using Epic.Workspace;
using Epic.Reviews.Contracts;
using Epic.Mcp;
using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>
/// Projects the Workspace application operations onto explicit MCP contracts.
/// </summary>
/// <remarks>
/// Each operation checks its capability before invoking setup.
/// become tool errors; cancellation propagates. Setup creates a draft first and commits only on launch.
/// </remarks>
[McpServerToolType]
internal sealed class WorkspaceTools(WorkspaceRegistration registration,
    ICapabilityAuthorization authorization, IServiceProviderIsService services, ICapabilityAvailability availability, WorkspaceContextLinks links)
{
    /// <summary>
    /// Associates tools with the view for the current Workspace contract.
    /// </summary>
    internal const string Uri = WorkspaceModule.AppUri;

    /// <summary>
    /// Gives composition the exact registered tool inventory.
    /// </summary>
    internal static IReadOnlyList<string> Names { get; } = ["workspace_open", "create_workspace", WorkItemTools.ReadName, "workspace_browse_folders", "workspace_launch"];

    /// <summary>
    /// Opens setup until the catalog has a workspace, then opens Epic workspace.
    /// </summary>
    [McpServerTool(Name = "workspace_open", ReadOnly = true, Destructive = false, Title = "Open Epic workspace")]
    [Description("Opens Epic in the thread override or project default. Pass stable context identities when the host does not supply epic/context metadata. An explicit workspaceId selects only this opening and does not change links. Shows setup when no workspace exists.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    [McpMeta("openai/ui", JsonValue = """{"entrypoints":[{"type":"thread"}]}""")]
    public CallToolResult Open(RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken,
        WorkspaceContextInput? context = null, Guid? workspaceId = null) => Run("workspace.read", () =>
    {
        var selection = links.Resolve(WorkspaceRequestContext.Read(requestContext, context), cancellationToken);
        var entry = registration.Entry();
        var selectedId = workspaceId ?? selection.WorkspaceId;
        if (selectedId is not null)
        {
            entry = entry with { Workspace = entry.Workspaces.SingleOrDefault(workspace => workspace.Id == selectedId)
                ?? throw new WorkspaceSetupException("The workspace is not registered in this installation.") };
        }
        var source = workspaceId is not null ? "explicit" : selection.Source;
        if (entry.FirstWorkspace)
        {
            return EntryResult(entry, Summary(requestContext, "Open the Epic view to create your first workspace.",
                "No workspace is registered yet."), selection.Context, source);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return EntryResult(entry, Summary(requestContext, "Epic workspace: " + entry.Workspace?.Name,
            entry.Workspace is { } selected ? $"Selected workspace: {selected.Name}." : "No workspace is selected."),
            selection.Context, source);
    });

    /// <summary>
    /// Opens setup for requests to open, initialize or create an Epic workspace.
    /// </summary>
    [McpServerTool(Name = "create_workspace", ReadOnly = true, Destructive = false, Title = "Create Epic workspace")]
    [Description("Creates a new Epic workspace setup draft. Use workspace_open to open a linked workspace or project default. Pass stable context identities to link the new workspace when it is launched.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    [McpMeta("openai/ui", JsonValue = """{"entrypoints":[{"type":"thread"}]}""")]
    public CallToolResult CreateWorkspace(RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken, WorkspaceContextInput? context = null) => Run("workspace.write", () =>
        EntryResult(registration.Entry(create: true), Summary(requestContext,
                "Name the workspace and choose its repository folders in the Epic view.",
                "Workspace setup continues in the Epic workspace view."),
            links.Resolve(WorkspaceRequestContext.Read(requestContext, context), cancellationToken).Context));

    /// <summary>
    /// Provides folder navigation for the user's checkout selection.
    /// </summary>
    [McpServerTool(Name = "workspace_browse_folders", ReadOnly = true, Destructive = false)]
    [Description("Lists the immediate child folders of an absolute path on the Epic host for the setup folder picker.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult BrowseFolders(CancellationToken cancellationToken, string? path = null) => Run("workspace.write", () =>
        Result(registration.BrowseFolders(path, cancellationToken)));

    /// <summary>
    /// Registers the confirmed draft and its checkout folders as one operation.
    /// </summary>
    [McpServerTool(Name = "workspace_launch", ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Registers the workspace and selected repository folders with their names and short keys.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult LaunchWorkspace(Guid draftId, string name, WorkspaceRepositoryInput[] repositories, CancellationToken cancellationToken) => Run("workspace.write", () =>
        Result(registration.Launch(draftId, name, repositories, cancellationToken)));

    private CallToolResult Run(string action, Func<CallToolResult> operation)
    {
        try
        {
            authorization.Demand(action);
            return operation();
        }
        catch (Exception error) when (error is WorkspaceSetupException or ArgumentException or JsonException or InvalidOperationException)
        {
            return Error(error.Message);
        }
        catch (UnauthorizedAccessException)
        {
            return Error("Workspace access is not authorized.");
        }
    }

    private static CallToolResult Error(string message) => new() { IsError = true, Content = [new TextContentBlock { Text = message }] };

    // A client that cannot display the view gets the state and where the view is available, never a prompt to look at it.
    private static string Summary(RequestContext<CallToolRequestParams> requestContext, string prompt, string state) =>
        McpAppDisplay.IsAvailable(requestContext.Server.ClientCapabilities)
            ? prompt
            : state + " " + McpAppDisplay.Unavailable("Epic workspace view", "./epic.ps1 workspace");

    private bool ReviewsAvailable => services.IsService(typeof(IReviewQueryService)) && services.IsService(typeof(IFlagDecisionService));

    private CallToolResult EntryResult(WorkspaceEntry entry, string summary, WorkspaceContextInput? context = null, string? selectionSource = null) =>
        Result(new { entry.Mode, entry.FirstWorkspace, entry.DraftId, entry.Workspace, entry.Workspaces, ReviewsAvailable,
            DomainDrivenDesignAvailable = availability.Exists("domain-driven-design.read"), Context = context, SelectionSource = selectionSource }, summary);

    private static CallToolResult Result<T>(T value, string? summary = null) => new()
    {
        StructuredContent = JsonSerializer.SerializeToElement(value, ModuleContract.Json),
        Content = summary is null ? [] : [new TextContentBlock { Text = summary }]
    };
}
