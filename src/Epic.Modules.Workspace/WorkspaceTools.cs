using System.ComponentModel;
using Epic.Mcp;
using Epic.Reviews.Contracts;
using Epic.Workspace;
using Microsoft.Extensions.DependencyInjection;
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
/// SDK. Setup creates a draft first and commits only on launch. The class and its tool methods are
/// <c>partial</c> so the MCP SDK generator copies each <c>param</c> text into the input schema.
/// </remarks>
[McpServerToolType]
internal sealed partial class WorkspaceTools(WorkspaceRegistration registration,
    ICapabilityAuthorization authorization, IServiceProviderIsService services, WorkspaceContextLinks links, EpicAppModules? appModules = null)
{
    /// <summary>
    /// Associates tools with the view for the current Workspace contract.
    /// </summary>
    internal const string Uri = WorkspaceModule.AppUri;

    /// <summary>
    /// Gives composition the exact registered tool inventory.
    /// </summary>
    internal static IReadOnlyList<string> Names { get; } = ["epic_open", "workspace_open", "create_workspace", WorkItemTools.ReadName, "workspace_browse_folders", "workspace_launch"];

    private const string ContextText = "Stable IDs of the current chat and project. Pass them when the host does not send epic/context metadata, " +
        "and omit them otherwise. Never invent an ID.";

    private static ToolEnvelope Envelope => WorkspaceToolEnvelope.Instance;

    /// <summary>
    /// Opens the requested or default Epic view and hands it what it needs to start.
    /// </summary>
    /// <param name="requestContext">The current request; its metadata may carry the host context.</param>
    /// <param name="cancellationToken">Cancels the workspace and link reads.</param>
    /// <param name="module">View to open: workspace, index or designer. Omit it to open the host's default view; set it only when the person asked for that view.</param>
    /// <param name="context">Stable IDs of the current chat and project. Pass them when the host does not send epic/context metadata, and omit them otherwise. Never invent an ID.</param>
    /// <param name="workspaceId">ID of a workspace to open for this call only, from workspace_catalog or an earlier Workspace result. Omit it to open the workspace linked to the chat or project. No link changes.</param>
    /// <returns>The enabled views, the view that opens and its starting data.</returns>
    [McpServerTool(Name = "epic_open", Title = "Open Epic", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(EpicOpenResult))]
    [Description("Opens Epic. Set module to workspace, index, or designer to request that view. Pass stable context identities when the host does not supply epic/context metadata. An optional workspaceId selects a workspace for this opening only.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    [McpMeta("openai/ui", JsonValue = """{"entrypoints":[{"type":"thread"}]}""")]
    public partial CallToolResult OpenEpic(RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken,
        EpicView? module = null, HostContext? context = null, Guid? workspaceId = null)
    {
        string[] enabled = appModules?.Enabled ?? [WorkspaceModule.ModuleId];
        string? requested = module switch
        {
            EpicView.Workspace => WorkspaceModule.ModuleId,
            EpicView.Index => "index",
            EpicView.Designer => "designer",
            _ => null
        };
        string? selected = enabled.FirstOrDefault(id => id == requested)
            ?? enabled.FirstOrDefault(id => id == appModules?.Default)
            ?? enabled.FirstOrDefault();

        if (selected == WorkspaceModule.ModuleId)
        {
            WorkspaceEntryResult? entry = null;
            CallToolResult workspace = Envelope.Run(authorization, WorkspaceActions.Read, () =>
            {
                (entry, string summary) = ReadEntry(requestContext, context, workspaceId, cancellationToken);
                return ToolResults.Ok(entry, summary);
            });
            string message = ((TextContentBlock)workspace.Content[0]).Text;
            if (workspace.IsError != true)
            {
                return ToolResults.Ok(new EpicOpenResult(enabled, selected, entry), message);
            }

            // Only a multi-view launcher can recover. Explicit Workspace calls still report the tool failure.
            return requested != WorkspaceModule.ModuleId && enabled.Length > 1 && McpAppDisplay.IsAvailable(requestContext.Server.ClientCapabilities)
                ? ToolResults.Ok(new EpicOpenResult(enabled, selected, WorkspaceError: message, WorkspaceContext: context, WorkspaceId: workspaceId), message)
                : workspace;
        }

        if (selected is null)
        {
            return ToolResults.Ok(new EpicOpenResult(enabled, selected),
                "No Epic app modules are enabled. Set MCP_MODULES to enable workspace, index, designer, or a comma-separated combination, then restart Epic.");
        }

        // Resolve without opening Workspace or changing its links. Keep the override separate
        // so switching to Workspace still resolves the chat/project link normally.
        bool showWorkspace = enabled.Contains(WorkspaceModule.ModuleId);
        bool canResolveWorkspace = workspaceId is null && authorization.Allows(WorkspaceActions.Read);
        WorkspaceContextInput? workspaceContext = canResolveWorkspace || showWorkspace
            ? WorkspaceRequestContext.Read(requestContext, context?.ToInput())
            : null;
        Guid? linkedWorkspaceId = canResolveWorkspace && workspaceContext is { ThreadId: not null } or { ProjectId: not null }
            ? links.Resolve(workspaceContext, cancellationToken).WorkspaceId
            : null;
        bool designer = selected == "designer";
        string view = designer ? "Designer" : "Index";
        string launcher = designer ? "./epic.ps1 designer" : "./epic.ps1 index";
        return ToolResults.Ok(new EpicOpenResult(enabled, selected,
            WorkspaceContext: showWorkspace ? HostContext.From(workspaceContext) : null,
            WorkspaceId: workspaceId,
            IndexWorkspaceId: designer ? null : linkedWorkspaceId,
            LinkedWorkspaceId: designer ? linkedWorkspaceId : null), McpAppDisplay.IsAvailable(requestContext.Server.ClientCapabilities)
            ? $"Epic {view} is open."
            : McpAppDisplay.Unavailable($"Epic {view} app", launcher) + $" The {view} data tools still work in this client.");
    }

    /// <summary>
    /// Opens setup until the catalog has a workspace, then opens Epic workspace.
    /// </summary>
    /// <param name="requestContext">The current request; its metadata may carry the host context.</param>
    /// <param name="cancellationToken">Cancels the workspace and link reads.</param>
    /// <param name="context">Stable IDs of the current chat and project. Pass them when the host does not send epic/context metadata, and omit them otherwise. Never invent an ID.</param>
    /// <param name="workspaceId">ID of a workspace to open for this call only, from workspace_catalog or an earlier Workspace result. Omit it to open the workspace linked to the chat or project. No link changes.</param>
    /// <returns>The Workspace entry: setup, or the workspace that opens with what selected it.</returns>
    [McpServerTool(Name = "workspace_open", Title = "Open Epic workspace", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(WorkspaceEntryResult))]
    [Description("Returns the Workspace entry and opens the thread override or project default. Use epic_open to launch Epic. Pass stable context identities when the host does not supply epic/context metadata. An explicit workspaceId selects only this opening and does not change links. Shows setup when no workspace exists.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial CallToolResult Open(RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken,
        HostContext? context = null, Guid? workspaceId = null) => Envelope.Run(authorization, WorkspaceActions.Read, () =>
    {
        (WorkspaceEntryResult entry, string summary) = ReadEntry(requestContext, context, workspaceId, cancellationToken);
        return ToolResults.Ok(entry, summary);
    });

    /// <summary>
    /// Opens setup for requests to open, initialize or create an Epic workspace.
    /// </summary>
    /// <param name="requestContext">The current request; its metadata may carry the host context.</param>
    /// <param name="cancellationToken">Cancels the catalog read.</param>
    /// <param name="context">Stable IDs of the current chat and project, to link the new workspace when it is launched. Pass them when the host does not send epic/context metadata, and omit them otherwise. Never invent an ID.</param>
    /// <returns>A setup entry with a new draft ID; nothing is stored until the view launches the workspace.</returns>
    [McpServerTool(Name = "create_workspace", Title = "Create Epic workspace", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(WorkspaceEntryResult))]
    [Description("Creates a new Epic workspace setup draft. Use epic_open to open a linked workspace or project default. Pass stable context identities to link the new workspace when it is launched.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial CallToolResult CreateWorkspace(RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken, HostContext? context = null) =>
        Envelope.Run(authorization, WorkspaceActions.Write, () =>
        {
            WorkspaceContextSelection selection = links.Resolve(WorkspaceRequestContext.Read(requestContext, context?.ToInput()), cancellationToken);
            WorkspaceEntry entry = registration.Entry(create: true, cancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return ToolResults.Ok(WorkspaceEntryResult.From(entry, ReviewsAvailable, selection.Context, null), Summary(requestContext,
                "Name the workspace and choose its repository folders in the Epic view.",
                "Workspace setup continues in the Epic workspace view."));
        });

    /// <summary>
    /// Provides folder navigation for the user's checkout selection.
    /// </summary>
    /// <param name="cancellationToken">Cancels the folder read.</param>
    /// <param name="path">Absolute path of a folder on the Epic host, from an earlier listing. Omit it to start at the host's current folder.</param>
    /// <returns>The folder, its parent and its immediate child folders.</returns>
    [McpServerTool(Name = "workspace_browse_folders", Title = "Browse folders on the Epic host", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(FolderListingResult))]
    [Description("Lists the immediate child folders of an absolute local path on the Epic host for the setup folder picker.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public partial CallToolResult BrowseFolders(CancellationToken cancellationToken, string? path = null) =>
        Envelope.Run(authorization, WorkspaceActions.Write, () => ToolResults.Ok(FolderListingResult.From(registration.BrowseFolders(path, cancellationToken))));

    /// <summary>
    /// Registers the confirmed draft and its checkout folders as one operation.
    /// </summary>
    /// <param name="draftId">ID of the setup draft, from create_workspace or workspace_open in setup mode. Repeat it unchanged to retry the same registration.</param>
    /// <param name="name">Display name of the new workspace.</param>
    /// <param name="repositories">Repository folders to register with the workspace; an empty list registers a workspace without repositories.</param>
    /// <param name="cancellationToken">Cancels folder checks and storage before the registration commits.</param>
    /// <returns>The registered workspace with the IDs of its repositories.</returns>
    [McpServerTool(Name = "workspace_launch", Title = "Register a workspace", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(EntryWorkspace))]
    [Description("Registers the workspace and selected repository folders with their names and short keys.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public partial CallToolResult LaunchWorkspace(Guid draftId, string name, RepositoryFolderArgument[] repositories, CancellationToken cancellationToken) =>
        WorkspaceToolEnvelope.Write(Envelope.Run(authorization, WorkspaceActions.Write, () =>
        {
            WorkspaceRepositoryInput[] inputs = repositories is null
                ? throw new WorkspaceSetupException("Provide repositories as a list. An empty list registers a workspace without repositories.")
                : [.. repositories.Select(repository => repository?.ToInput() ?? throw new WorkspaceSetupException("Each repository needs a path, a name and a short key."))];
            return ToolResults.Ok(EntryWorkspace.From(registration.Launch(draftId, name, inputs, cancellationToken)));
        }));

    // Resolves the entry the Workspace view opens and the sentence that tells the reader what happened.
    private (WorkspaceEntryResult Entry, string Summary) ReadEntry(RequestContext<CallToolRequestParams> requestContext, HostContext? context,
        Guid? workspaceId, CancellationToken cancellationToken)
    {
        WorkspaceContextSelection selection = links.Resolve(WorkspaceRequestContext.Read(requestContext, context?.ToInput()), cancellationToken);
        WorkspaceEntry entry = registration.Entry(cancellationToken: cancellationToken);
        Guid? selectedId = workspaceId ?? selection.WorkspaceId;
        if (selectedId is not null)
        {
            entry = entry with
            {
                Workspace = entry.Workspaces.SingleOrDefault(workspace => workspace.Id == selectedId)
                ?? throw new WorkspaceSetupException("The workspace is not registered in this installation.")
            };
        }
        var source = workspaceId is not null ? "explicit" : selection.Source;
        cancellationToken.ThrowIfCancellationRequested();
        string summary = entry.FirstWorkspace
            ? Summary(requestContext, "Open the Epic view to create your first workspace.", "No workspace is registered yet.")
            : entry.Workspaces.Length == 0
                ? Summary(requestContext, "No workspace is available to this Epic host.", "No workspace is available to this Epic host.")
                : Summary(requestContext, "Epic workspace: " + entry.Workspace?.Name,
                    entry.Workspace is { } selected ? $"Selected workspace: {selected.Name}." : "No workspace is selected.");
        return (WorkspaceEntryResult.From(entry, ReviewsAvailable, selection.Context, source), summary);
    }

    // A client that cannot display the view gets the state and where the view is available, never a prompt to look at it.
    private static string Summary(RequestContext<CallToolRequestParams> requestContext, string prompt, string state) =>
        McpAppDisplay.IsAvailable(requestContext.Server.ClientCapabilities)
            ? prompt
            : state + " " + McpAppDisplay.Unavailable("Epic workspace view", "./epic.ps1 workspace");

    private bool ReviewsAvailable => services.IsService(typeof(IReviewQueryService)) && services.IsService(typeof(IFlagDecisionService));
}

/// <summary>
/// Carries one repository folder the setup view registers with a new workspace.
/// </summary>
/// <param name="Path">Absolute path of the checkout folder.</param>
/// <param name="Name">Display name of the repository.</param>
/// <param name="ShortKey">Short key of the repository within the workspace.</param>
internal sealed record RepositoryFolderArgument(
    [property: Description("Absolute path of an existing checkout folder on the Epic host, from workspace_browse_folders.")] string Path,
    [property: Description("Display name of the repository.")] string Name,
    [property: Description("Short key of the repository, unique within the workspace, for example api or web.")] string ShortKey)
{
    /// <summary>
    /// Converts the argument into the registration input.
    /// </summary>
    /// <returns>The same folder, name and key as a registration input.</returns>
    internal WorkspaceRepositoryInput ToInput() => new(Path, Name, ShortKey);
}

internal sealed record EpicAppModules(string[] Enabled, string? Default);
