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
    ICapabilityAuthorization authorization, IServiceProviderIsService services, ICapabilityAvailability availability)
{
    /// <summary>
    /// Uses a stable URI so hosts can associate this View with its tools.
    /// </summary>
    internal const string Uri = WorkspaceModule.AppUri;

    /// <summary>
    /// Gives composition the exact registered tool inventory.
    /// </summary>
    internal static IReadOnlyList<string> Names { get; } = ["workspace_open", "create_workspace", WorkItemTools.ReadName, "workspace_browse_folders", "workspace_launch"];

    /// <summary>
    /// Opens setup until the catalog has a workspace, then opens Epic Workspace.
    /// </summary>
    [McpServerTool(Name = "workspace_open", ReadOnly = true, Destructive = false, Title = "Resume Epic Workspace")]
    [Description("Resumes the selected Epic workspace for the application, showing setup when the catalog is empty.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult Open(CancellationToken cancellationToken) => Run("workspace.read", () =>
    {
        var entry = registration.Entry();
        if (entry.FirstWorkspace) return EntryResult(entry, "Open the Epic view to create your first workspace.");

        cancellationToken.ThrowIfCancellationRequested();
        return EntryResult(entry, "Epic Workspace: " + entry.Workspace?.Name);
    });

    /// <summary>
    /// Opens setup for requests to open, initialize or create an Epic workspace.
    /// </summary>
    [McpServerTool(Name = "create_workspace", ReadOnly = true, Destructive = false, Title = "Open, initialize or create Epic workspace")]
    [Description("Use this when the user wants to open, init, initialize, create or start an Epic workspace, including 'I want to open an Epic workspace', 'init Epic workspace' and 'create an Epic workspace'. Opens a fresh setup draft, including when workspaces already exist. The user names the workspace, selects repository folders and launches it from the view.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    [McpMeta("openai/ui", JsonValue = """{"entrypoints":[{"type":"thread"}]}""")]
    public CallToolResult CreateWorkspace() => Run("workspace.write", () =>
        EntryResult(registration.Entry(create: true), "Name the workspace and choose its repository folders in the Epic view."));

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
        catch (Exception error) when (error is WorkspaceSetupException)
        {
            return Error(error.Message);
        }
        catch (UnauthorizedAccessException)
        {
            return Error("Workspace access is not authorized.");
        }
    }

    private static CallToolResult Error(string message) => new() { IsError = true, Content = [new TextContentBlock { Text = message }] };

    private bool ReviewsAvailable => services.IsService(typeof(IReviewQueryService)) && services.IsService(typeof(IFlagDecisionService));

    private CallToolResult EntryResult(WorkspaceEntry entry, string summary) =>
        Result(new { entry.Mode, entry.FirstWorkspace, entry.DraftId, entry.Workspace, entry.Workspaces, ReviewsAvailable, DomainDrivenDesignAvailable = availability.Exists("domain-driven-design.read") }, summary);

    private static CallToolResult Result<T>(T value, string? summary = null) => new()
    {
        StructuredContent = JsonSerializer.SerializeToElement(value, ModuleContract.Json),
        Content = summary is null ? [] : [new TextContentBlock { Text = summary }]
    };
}
