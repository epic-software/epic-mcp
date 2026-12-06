using System.ComponentModel;
using Epic.Mcp;
using Epic.Workspace;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>
/// Projects the Workspace application operations onto explicit MCP contracts.
/// </summary>
/// <remarks>
/// Each operation checks its capability before invoking setup. Setup, argument and JSON faults become tool
/// errors through <see cref="WorkspaceToolEnvelope"/>; cancellation and programming errors propagate to the
/// SDK. Setup creates a draft first and commits only on launch.
/// </remarks>
[McpServerToolType]
internal sealed class WorkspaceTools(WorkspaceRegistration registration,
    ICapabilityAuthorization authorization, WorkspaceContextLinks links, EpicAppModules? appModules = null, ICapabilityAvailability? capabilities = null)
{
    /// <summary>
    /// Associates tools with the view for the current Workspace contract.
    /// </summary>
    internal const string Uri = WorkspaceModule.AppUri;

    /// <summary>
    /// Gives composition the exact registered tool inventory.
    /// </summary>
    internal static IReadOnlyList<string> Names { get; } = ["epic_open", "workspace_open", "create_workspace", WorkItemTools.ReadName, "workspace_browse_folders", "workspace_launch"];

    private static ToolEnvelope Envelope => WorkspaceToolEnvelope.Instance;

    [McpServerTool(Name = "epic_open", ReadOnly = true, Destructive = false, Title = "Open Epic")]
    [Description("Opens Epic. Set module to workspace, index, or designer to request that view. Pass stable context identities when the host does not supply epic/context metadata. An optional workspaceId selects a workspace for this opening only.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    [McpMeta("openai/ui", JsonValue = """{"entrypoints":[{"type":"thread"}]}""")]
    public CallToolResult OpenEpic(RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken,
        string? module = null, WorkspaceContextInput? context = null, Guid? workspaceId = null)
    {
        string[] enabled = appModules?.Enabled ?? [WorkspaceModule.ModuleId];
        var requested = module?.Trim();
        string? selected = enabled.FirstOrDefault(id => id == requested)
            ?? enabled.FirstOrDefault(id => id == appModules?.Default)
            ?? enabled.FirstOrDefault();

        if (selected == WorkspaceModule.ModuleId)
        {
            bool canRecover = requested != WorkspaceModule.ModuleId && enabled.Length > 1
                && McpAppDisplay.IsAvailable(requestContext.Server.ClientCapabilities);
            CallToolResult workspace = Envelope.Run(authorization, WorkspaceActions.Read, () =>
                ReadWorkspace(requestContext, context, workspaceId, enabled, canRecover, cancellationToken));
            if (workspace.IsError != true || !canRecover)
            {
                return workspace;
            }

            // Permission and operation refusals must not include a catalog.
            string message = ((TextContentBlock)workspace.Content[0]).Text;
            return ToolResults.Ok(new { enabledModules = enabled, module = selected, workspaceError = message, workspaceId }, message);
        }

        if (selected is null)
        {
            return ToolResults.Ok(new { enabledModules = enabled, module = selected },
                "No Epic app modules are enabled. Set MCP_MODULES to enable workspace, index, designer, or a comma-separated combination, then restart Epic.");
        }

        bool canReadWorkspaces = authorization.Allows(WorkspaceActions.Read);
        return canReadWorkspaces
            ? Envelope.Run(authorization, WorkspaceActions.Read, () =>
                OpenView(requestContext, enabled, selected, context, workspaceId, includeCatalog: true, cancellationToken))
            : OpenView(requestContext, enabled, selected, context, workspaceId, includeCatalog: false, cancellationToken);
    }

    private CallToolResult OpenView(RequestContext<CallToolRequestParams> requestContext, string[] enabled, string selected,
        WorkspaceContextInput? context, Guid? workspaceId, bool includeCatalog, CancellationToken cancellationToken)
    {
        WorkspaceContextInput? workspaceContext = includeCatalog || enabled.Contains(WorkspaceModule.ModuleId)
            ? WorkspaceRequestContext.Read(requestContext, context)
            : null;
        WorkspaceContextSelection? selection = includeCatalog && workspaceId is null
            && workspaceContext is { ThreadId: not null } or { ProjectId: not null }
                ? links.Resolve(workspaceContext, cancellationToken)
                : null;
        WorkspaceLaunchIdentity[]? workspaces = includeCatalog ? CatalogSummaries(registration.Catalog(cancellationToken)) : null;
        bool designer = selected == "designer";
        string view = designer ? "Designer" : "Index";
        string launcher = designer ? "./epic.ps1 designer" : "./epic.ps1 index";
        return ToolResults.Ok(new
        {
            enabledModules = enabled,
            module = selected,
            workspaceContext,
            workspaces,
            ReviewsAvailable,
            workspaceId,
            linkedWorkspaceId = selection?.WorkspaceId,
            selectionSource = selection?.Source
        }, McpAppDisplay.IsAvailable(requestContext.Server.ClientCapabilities)
            ? $"Epic {view} is open."
            : McpAppDisplay.Unavailable($"Epic {view} app", launcher) + $" The {view} data tools still work in this client.");
    }

    /// <summary>
    /// Opens setup until the catalog has a workspace, then opens Epic workspace.
    /// </summary>
    [McpServerTool(Name = "workspace_open", ReadOnly = true, Destructive = false, Title = "Open Epic workspace")]
    [Description("Returns the Workspace entry and opens the thread override or project default. Use epic_open to launch Epic. Pass stable context identities when the host does not supply epic/context metadata. An explicit workspaceId selects only this opening and does not change links. Shows setup when no workspace exists.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public CallToolResult Open(RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken,
        WorkspaceContextInput? context = null, Guid? workspaceId = null) =>
        Envelope.Run(authorization, WorkspaceActions.Read, () => ReadWorkspace(requestContext, context, workspaceId, enabled: null, canRecover: false, cancellationToken));

    private CallToolResult ReadWorkspace(RequestContext<CallToolRequestParams> requestContext, WorkspaceContextInput? context,
        Guid? workspaceId, string[]? enabled, bool canRecover, CancellationToken cancellationToken)
    {
        WorkspaceContextSelection selection = links.Resolve(WorkspaceRequestContext.Read(requestContext, context), cancellationToken);
        WorkspaceEntry entry = registration.Entry(cancellationToken: cancellationToken);
        Guid? selectedId = workspaceId ?? selection.WorkspaceId;
        cancellationToken.ThrowIfCancellationRequested();
        if (selectedId is not null)
        {
            RegisteredWorkspace? workspace = entry.Workspaces.SingleOrDefault(workspace => workspace.Id == selectedId);
            if (workspace is null)
            {
                const string message = "The workspace is not registered in this installation.";
                if (!canRecover)
                {
                    throw new WorkspaceSetupException(message);
                }

                return ToolResults.Ok(new
                {
                    enabledModules = enabled,
                    module = WorkspaceModule.ModuleId,
                    workspaceError = message,
                    workspaceContext = selection.Context,
                    workspaceId,
                    workspaces = CatalogSummaries(entry.Workspaces),
                    ReviewsAvailable
                }, message);
            }

            entry = entry with { Workspace = workspace };
        }

        string summary = entry.FirstWorkspace
            ? Summary(requestContext, "Open the Epic view to create your first workspace.", "No workspace is registered yet.")
            : entry.Workspaces.Length == 0
                ? Summary(requestContext, "No workspace is available to this Epic host.", "No workspace is available to this Epic host.")
                : Summary(requestContext, "Epic workspace: " + entry.Workspace?.Name,
                    entry.Workspace is { } active ? $"Selected workspace: {active.Name}." : "No workspace is selected.");
        CallToolResult result = EntryResult(entry, summary, selection.Context, workspaceId is not null ? "explicit" : selection.Source);
        return enabled is null ? result : ToolResults.Ok(
            new { enabledModules = enabled, module = WorkspaceModule.ModuleId, workspaceEntry = result.StructuredContent }, summary);
    }

    private static WorkspaceLaunchIdentity[] CatalogSummaries(RegisteredWorkspace[] catalog) =>
        catalog.Select(workspace => new WorkspaceLaunchIdentity(workspace.Id, workspace.Code, workspace.Name)).ToArray();

    private sealed record WorkspaceLaunchIdentity(Guid Id, string Code, string Name);

    /// <summary>
    /// Opens setup for requests to open, initialize or create an Epic workspace.
    /// </summary>
    [McpServerTool(Name = "create_workspace", ReadOnly = true, Destructive = false, Title = "Create Epic workspace")]
    [Description("Creates a new Epic workspace setup draft. Use epic_open to open a linked workspace or project default. Pass stable context identities to link the new workspace when it is launched.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public CallToolResult CreateWorkspace(RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken, WorkspaceContextInput? context = null) =>
        Envelope.Run(authorization, WorkspaceActions.Write, () =>
        {
            WorkspaceContextSelection selection = links.Resolve(WorkspaceRequestContext.Read(requestContext, context), cancellationToken);
            WorkspaceEntry entry = registration.Entry(create: true, cancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return EntryResult(entry, Summary(requestContext,
                "Name the workspace and choose its repository folders in the Epic view.",
                "Workspace setup continues in the Epic workspace view."), selection.Context);
        });

    /// <summary>
    /// Provides folder navigation for the user's checkout selection.
    /// </summary>
    [McpServerTool(Name = "workspace_browse_folders", ReadOnly = true, Destructive = false)]
    [Description("Lists the immediate child folders of an absolute local path on the Epic host for the setup folder picker.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult BrowseFolders(CancellationToken cancellationToken, string? path = null) =>
        Envelope.Run(authorization, WorkspaceActions.Write, () => ToolResults.Ok(registration.BrowseFolders(path, cancellationToken)));

    /// <summary>
    /// Registers the confirmed draft and its checkout folders as one operation.
    /// </summary>
    [McpServerTool(Name = "workspace_launch", ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Registers the workspace and selected repository folders with their names and short keys.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult LaunchWorkspace(Guid draftId, string name, WorkspaceRepositoryInput[] repositories, CancellationToken cancellationToken) =>
        Envelope.Run(authorization, WorkspaceActions.Write, () => ToolResults.Ok(registration.Launch(draftId, name, repositories, cancellationToken)));

    // A client that cannot display the view gets the state and where the view is available, never a prompt to look at it.
    private static string Summary(RequestContext<CallToolRequestParams> requestContext, string prompt, string state) =>
        McpAppDisplay.IsAvailable(requestContext.Server.ClientCapabilities)
            ? prompt
            : state + " " + McpAppDisplay.Unavailable("Epic workspace view", "./epic.ps1 workspace");

    // The host capability registry describes composition without relying on the Reviews service registrations.
    private bool ReviewsAvailable => capabilities?.Exists("reviews.query") == true;

    private CallToolResult EntryResult(WorkspaceEntry entry, string summary, WorkspaceContextInput? context = null, string? selectionSource = null) =>
        ToolResults.Ok(new
        {
            entry.Mode,
            entry.FirstWorkspace,
            entry.DraftId,
            entry.Workspace,
            entry.Workspaces,
            ReviewsAvailable,
            Context = context,
            SelectionSource = selectionSource
        }, summary);
}

internal sealed record EpicAppModules(string[] Enabled, string? Default);
