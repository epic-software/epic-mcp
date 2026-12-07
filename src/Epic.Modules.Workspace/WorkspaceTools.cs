using System.ComponentModel;
using System.Text.Json.Serialization;
using Epic.Mcp;
using Epic.Workspace;
using Epic.Workspace.Contracts;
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
    ICapabilityAuthorization authorization, WorkspaceContextLinks links, IWorkspaceCatalogQueryService catalog,
    EpicAppModules? appModules = null, ICapabilityAvailability? capabilities = null)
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
            WorkspaceContextInput? recoveryContext = null;
            CallToolResult workspace = Envelope.Run(authorization, WorkspaceActions.Read, () =>
            {
                WorkspaceContextInput? requestedContext = WorkspaceRequestContext.Read(requestContext, context);
                WorkspaceOpening opening;
                try
                {
                    opening = ReadWorkspace(requestContext, requestedContext, workspaceId, cancellationToken);
                }
                catch (WorkspaceStorageException)
                {
                    // Context validation precedes storage, so this identity is safe to reuse after recovery.
                    recoveryContext = requestedContext;
                    throw;
                }

                if (!opening.Registered && !canRecover)
                {
                    throw new WorkspaceSetupException(NotRegistered);
                }

                return opening.Registered
                    ? LaunchResult(new WorkspaceLaunch(enabled, EntryPayload(opening.Entry, opening.Context, opening.SelectionSource)), opening.Summary)
                    : LaunchResult(new RecoveredLaunch(enabled, NotRegistered, opening.Context, workspaceId, opening.SelectionSource,
                        CatalogSummaries(opening.Entry.Workspaces), null), NotRegistered);
            });
            if (workspace.IsError != true || !canRecover)
            {
                return workspace;
            }

            // Other views can still use a readable catalog even when the Workspace entry failed.
            string message = ((TextContentBlock)workspace.Content[0]).Text;
            if (!authorization.Allows(WorkspaceActions.Read))
            {
                return LaunchResult(new RefusedLaunch(enabled, message, workspaceId, ExplicitSource(workspaceId)), message);
            }
            (WorkspaceLaunchIdentity[]? workspaces, string? catalogError) = ReadLaunchCatalog(cancellationToken);
            return LaunchResult(new RecoveredLaunch(enabled, message, recoveryContext, workspaceId, ExplicitSource(workspaceId), workspaces, catalogError), message);
        }

        if (selected is null)
        {
            return LaunchResult(new NoViewLaunch(enabled),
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
        (WorkspaceLaunchIdentity[]? workspaces, string? catalogError) = includeCatalog ? ReadLaunchCatalog(cancellationToken) : (null, null);
        WorkspaceContextSelection? selection = null;
        if (includeCatalog && workspaceId is null && workspaceContext is ({ ThreadId: not null } or { ProjectId: not null }))
        {
            try
            {
                selection = links.Resolve(workspaceContext, cancellationToken);
            }
            catch (WorkspaceStorageException error)
            {
                catalogError ??= error.Message;
            }
        }
        bool designer = selected == "designer";
        string view = designer ? "Designer" : "Index";
        string launcher = designer ? "./epic.ps1 designer" : "./epic.ps1 index";
        Guid? selectedId = workspaceId ?? selection?.WorkspaceId ?? WorkspaceCatalogScope.ImplicitWorkspace(catalogError is null ? workspaces : null)?.Id;
        return LaunchResult(new ViewLaunch(enabled, selected, workspaceContext, workspaces, selectedId,
            ExplicitSource(workspaceId) ?? selection?.Source, catalogError), McpAppDisplay.IsAvailable(requestContext.Server.ClientCapabilities)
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
        Envelope.Run(authorization, WorkspaceActions.Read, () => EntryResult(ReadWorkspace(requestContext, WorkspaceRequestContext.Read(requestContext, context), workspaceId, cancellationToken)));

    private static string? ExplicitSource(Guid? workspaceId) => workspaceId.HasValue ? "explicit" : null;

    private const string NotRegistered = "The workspace is not registered in this installation.";

    private WorkspaceOpening ReadWorkspace(RequestContext<CallToolRequestParams> requestContext, WorkspaceContextInput? context,
        Guid? workspaceId, CancellationToken cancellationToken)
    {
        WorkspaceContextSelection selection = links.Resolve(context, cancellationToken);
        WorkspaceEntry entry = registration.Entry(cancellationToken: cancellationToken);
        Guid? selectedId = workspaceId ?? selection.WorkspaceId;
        cancellationToken.ThrowIfCancellationRequested();
        RegisteredWorkspace? workspace = selectedId is null ? null : entry.Workspaces.SingleOrDefault(item => item.Id == selectedId);
        if (workspace is not null)
        {
            entry = entry with { Workspace = workspace };
        }

        string summary = entry.FirstWorkspace
            ? Summary(requestContext, "Open the Epic view to create your first workspace.", "No workspace is registered yet.")
            : entry.Workspaces.Length == 0
                ? Summary(requestContext, "No workspace is available to this Epic host.", "No workspace is available to this Epic host.")
                : Summary(requestContext, "Epic workspace: " + entry.Workspace?.Name,
                    entry.Workspace is { } active ? $"Selected workspace: {active.Name}." : "No workspace is selected.");
        return new(entry, selection.Context, ExplicitSource(workspaceId) ?? selection.Source, summary,
            Registered: selectedId is null || workspace is not null);
    }

    // The workspace_open result. A selected workspace that is not registered is a setup fault.
    private CallToolResult EntryResult(WorkspaceOpening opening) => opening.Registered
        ? EntryResult(opening.Entry, opening.Summary, opening.Context, opening.SelectionSource)
        : throw new WorkspaceSetupException(NotRegistered);

    /// <summary>
    /// The Workspace entry an opening resolves to, for workspace_open and for the epic_open launch to shape.
    /// </summary>
    /// <param name="Entry">The entry with the selected workspace; the plain catalog entry when the selection is not registered.</param>
    /// <param name="Context">The stable context the selection was resolved from.</param>
    /// <param name="SelectionSource">Explicit, thread or project; null when nothing selected a workspace.</param>
    /// <param name="Summary">The text for content-only clients.</param>
    /// <param name="Registered">False when the explicit or linked workspace is not in the catalog.</param>
    private sealed record WorkspaceOpening(WorkspaceEntry Entry, WorkspaceContextInput? Context, string? SelectionSource, string Summary, bool Registered);

    private static WorkspaceLaunchIdentity[] CatalogSummaries(RegisteredWorkspace[] catalog) =>
        catalog.Select(workspace => new WorkspaceLaunchIdentity(workspace.Id, workspace.Code, workspace.Name)).ToArray();

    private (WorkspaceLaunchIdentity[]? Workspaces, string? Error) ReadLaunchCatalog(CancellationToken cancellationToken)
    {
        try
        {
            return (catalog.ListWorkspaces(WorkspaceCatalogScope.OrganizationId, cancellationToken)
                .Select(workspace => new WorkspaceLaunchIdentity(workspace.Id, workspace.Code, workspace.Name)).ToArray(), null);
        }
        catch (WorkspaceStorageException error)
        {
            return (null, error.Message);
        }
    }

    private sealed record WorkspaceLaunchIdentity(Guid Id, string Code, string Name);

    /// <summary>
    /// The epic_open result: the enabled views, the opened view and what that view starts from.
    /// </summary>
    /// <remarks>
    /// Every epic_open result is one of the launch records below, so the launch wire contract has one definition.
    /// A launch writes each of its own members, null included, and no other member. Serialization uses the runtime type.
    /// </remarks>
    private abstract record EpicLaunch([property: JsonPropertyOrder(-2)] string[] EnabledModules, [property: JsonPropertyOrder(-1)] string? Module)
    {
        public bool ReviewsAvailable { get; init; }

        public bool CanLinkWorkspaces { get; init; }
    }

    private CallToolResult LaunchResult(EpicLaunch launch, string summary) =>
        ToolResults.Ok<object>(launch with { ReviewsAvailable = ReviewsAvailable, CanLinkWorkspaces = CanLinkWorkspaces }, summary);

    // No Epic view is enabled.
    private sealed record NoViewLaunch(string[] EnabledModules) : EpicLaunch(EnabledModules, null);

    // Workspace opens with the entry workspace_open returns.
    private sealed record WorkspaceLaunch(string[] EnabledModules, WorkspaceEntryPayload WorkspaceEntry)
        : EpicLaunch(EnabledModules, WorkspaceModule.ModuleId);

    // Index or Designer opens with the linked selection and, under workspace.read, the access-filtered catalog.
    private sealed record ViewLaunch(string[] EnabledModules, string Module, WorkspaceContextInput? WorkspaceContext,
        WorkspaceLaunchIdentity[]? Workspaces, Guid? WorkspaceId, string? SelectionSource, string? CatalogError)
        : EpicLaunch(EnabledModules, Module);

    // Workspace could not open its selection or failed to read; the other views open with the access-filtered catalog.
    private sealed record RecoveredLaunch(string[] EnabledModules, string WorkspaceError, WorkspaceContextInput? WorkspaceContext,
        Guid? WorkspaceId, string? SelectionSource, WorkspaceLaunchIdentity[]? Workspaces, string? CatalogError)
        : EpicLaunch(EnabledModules, WorkspaceModule.ModuleId);

    // Workspace read is refused; the other views open without a catalog.
    private sealed record RefusedLaunch(string[] EnabledModules, string WorkspaceError, Guid? WorkspaceId, string? SelectionSource)
        : EpicLaunch(EnabledModules, WorkspaceModule.ModuleId);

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
        Envelope.Run(authorization, WorkspaceActions.Write, () => ToolResults.Ok(registration.Launch(draftId, name, repositories, cancellationToken)),
            (message, error) => error is WorkspaceStorageException storage
                ? WorkspaceToolEnvelope.WriteFailure(storage, new { draftId })
                : ToolResults.Error(message));

    // A client that cannot display the view gets the state and where the view is available, never a prompt to look at it.
    private static string Summary(RequestContext<CallToolRequestParams> requestContext, string prompt, string state) =>
        McpAppDisplay.IsAvailable(requestContext.Server.ClientCapabilities)
            ? prompt
            : state + " " + McpAppDisplay.Unavailable("Epic workspace view", "./epic.ps1 workspace");

    // The host capability registry describes composition without relying on the Reviews service registrations.
    private bool ReviewsAvailable => capabilities?.Exists("reviews.query") == true;

    private bool CanLinkWorkspaces => authorization.Allows(WorkspaceActions.Write);

    private sealed record WorkspaceEntryPayload(string Mode, bool FirstWorkspace, Guid? DraftId, RegisteredWorkspace? Workspace,
        RegisteredWorkspace[] Workspaces, WorkspaceContextInput? Context, string? SelectionSource)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? ReviewsAvailable { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? CanLinkWorkspaces { get; init; }
    }

    private static WorkspaceEntryPayload EntryPayload(WorkspaceEntry entry, WorkspaceContextInput? context, string? selectionSource) =>
        new(entry.Mode, entry.FirstWorkspace, entry.DraftId, entry.Workspace, entry.Workspaces, context, selectionSource);

    private CallToolResult EntryResult(WorkspaceEntry entry, string summary, WorkspaceContextInput? context = null, string? selectionSource = null) =>
        ToolResults.Ok(EntryPayload(entry, context, selectionSource) with { ReviewsAvailable = ReviewsAvailable, CanLinkWorkspaces = CanLinkWorkspaces }, summary);
}

internal sealed record EpicAppModules(string[] Enabled, string? Default);
