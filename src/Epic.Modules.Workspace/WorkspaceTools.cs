using System.ComponentModel;
using System.Text.Json.Serialization;
using Epic.Mcp;
using Epic.Mcp.Launch;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.Logging;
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
    ICapabilityAuthorization authorization, WorkspaceContextLinks links, Epic.Workspace.WorkspaceLaunch launches, IWorkspaceCatalogQueryService catalog,
    ILogger<WorkspaceTools> logger, EpicAppModules? appModules = null, ICapabilityAvailability? capabilities = null,
    IEnumerable<IAppLaunchAnswers>? launchAnswers = null, TimeProvider? clock = null, IEnumerable<IAppHostView>? hostViews = null)
{
    // After this long the launch cancels the answers of the opening view and its access to a host. The access is not
    // waited for any longer, also when its source ignores the cancellation. The answers end only when their source observes
    // it, as the source of the Index module does; the launch then opens with what it has.
    private static readonly TimeSpan s_launchAnswerBudget = TimeSpan.FromSeconds(5);

    private const string RememberName = "workspace_remember";

    /// <summary>
    /// Tells a client what each selection source means, in every result that carries one.
    /// </summary>
    internal const string SelectionSourceDescription = "What selected the workspace: explicit for the workspaceId argument, thread for the chat link, "
        + "project for the project default, recent for the workspace selected last on this host account. A recent workspace is a fallback: "
        + "this chat is not linked to it and the person did not choose it here. Null when nothing selected one or the only workspace opened.";

    /// <summary>
    /// Associates tools with the view for the current Workspace contract.
    /// </summary>
    internal const string Uri = WorkspaceModule.AppUri;

    /// <summary>
    /// Gives composition the exact registered tool inventory.
    /// </summary>
    internal static IReadOnlyList<string> Names { get; } = ["epic_open", "workspace_open", RememberName, "workspace_create", WorkItemTools.ReadName, "workspace_browse_folders", "workspace_launch"];

    private static ToolEnvelope Envelope => WorkspaceToolEnvelope.Instance;

    /// <summary>
    /// Opens the requested or default Epic view and hands it what it needs to start.
    /// </summary>
    /// <param name="requestContext">The current request; its metadata may carry the host context.</param>
    /// <param name="cancellationToken">Cancels the workspace and link reads.</param>
    /// <param name="module">View to open: workspace, index, designer or backlog. Omit it to open the host's default view; set it only when the person asked for that view.</param>
    /// <param name="context">Stable IDs of the current chat and project. Pass them when the host does not send epic/context metadata, and omit them otherwise. Never invent an ID.</param>
    /// <param name="workspaceId">ID of a workspace to open for this call only, from workspace_catalog or an earlier Workspace result. Omit it to use the chat link, project default, or last selected workspace. No link changes.</param>
    /// <remarks>
    /// A view other than Workspace reads its first data with tools of its own module. A client can display the app
    /// and refuse those calls, so the result carries the answers to them in <c>_meta</c>, see
    /// <see cref="AppLaunchAnswers"/>. In connected mode it also carries the origin of the host and a short-lived,
    /// read-only ticket with which the app reads from the host itself, see <see cref="AppHostView"/>. The Workspace view
    /// starts from the entry in the result itself.
    /// </remarks>
    /// <returns>The enabled views, the view that opens and its starting data.</returns>
    [McpServerTool(Name = "epic_open", Title = "Open Epic", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(EpicOpenResult))]
    [Description("Opens Epic. Set module to workspace, index, designer or backlog to request that view. Pass stable context identities when the host does not supply epic/context metadata. An optional workspaceId selects a workspace for this opening only.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    [McpMeta("openai/ui", JsonValue = """{"entrypoints":[{"type":"thread"}]}""")]
    public async partial ValueTask<CallToolResult> OpenEpic(RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken,
        EpicView? module = null, HostContext? context = null, Guid? workspaceId = null)
    {
        string[] enabled = appModules?.Enabled ?? [WorkspaceModule.ModuleId];
        string? requested = module switch
        {
            EpicView.Workspace => WorkspaceModule.ModuleId,
            EpicView.Index => "index",
            EpicView.Designer => "designer",
            EpicView.Backlog => "backlog",
            _ => null
        };
        string? selected = enabled.FirstOrDefault(id => id == requested)
            ?? enabled.FirstOrDefault(id => id == appModules?.Default)
            ?? enabled.FirstOrDefault();

        if (selected == WorkspaceModule.ModuleId)
        {
            bool canRecover = requested != WorkspaceModule.ModuleId && enabled.Length > 1
                && McpAppDisplay.IsAvailable(requestContext.Server.ClientCapabilities);
            WorkspaceContextInput? recoveryContext = null;
            CallToolResult workspace = Envelope.Run(authorization, [WorkspaceActions.Read], writes: false, () =>
            {
                WorkspaceContextInput? requestedContext = WorkspaceRequestContext.Read(requestContext, context?.ToInput());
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
                    : LaunchResult(new RecoveredLaunch(enabled, NotRegistered, opening.Context, opening.RequestedWorkspaceId, opening.SelectionSource,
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
                "No Epic app modules are enabled. Set MCP_MODULES to enable workspace, index, designer, backlog or a comma-separated combination, then restart Epic.");
        }

        bool canReadWorkspaces = authorization.Allows(WorkspaceActions.Read);
        Guid? opened = null;
        CallToolResult view = canReadWorkspaces
            ? Envelope.Run(authorization, [WorkspaceActions.Read], writes: false, () =>
                OpenView(requestContext, enabled, selected, context?.ToInput(), workspaceId, includeCatalog: true, out opened, cancellationToken))
            : OpenView(requestContext, enabled, selected, context?.ToInput(), workspaceId, includeCatalog: false, out opened, cancellationToken);
        // Only an app reads the answers, so a launch that failed or that no app displays carries none.
        if (view.IsError != true && McpAppDisplay.IsAvailable(requestContext.Server.ClientCapabilities))
        {
            TimeProvider time = clock ?? TimeProvider.System;
            DateTimeOffset readAt = time.GetUtcNow();
            // The answers and the access to the host are asked for at the same time, and both are cancelled when the one
            // budget runs out. Only the wait for the access is bounded by the budget itself, as OpenHostViewAsync says.
            using var budget = new CancellationTokenSource(s_launchAnswerBudget, time);
            using var reading = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
            Task<IReadOnlyList<AppLaunchAnswer>> answers = ReadLaunchAnswersAsync(selected, opened, reading.Token, cancellationToken);
            Task<AppHostAccess?> hostView = OpenHostViewAsync(selected, reading.Token, cancellationToken);
            await Task.WhenAll(answers, hostView);
            AppLaunchAnswers.Attach(view, await answers, readAt);
            if (await hostView is { } access)
            {
                AppHostView.Attach(view, access);
            }
        }

        return view;
    }

    // The answers are an addition to a launch that already succeeded. A source that fails or takes too long costs
    // its remaining answers and never the launch. Only the caller's own cancellation ends the call.
    private async Task<IReadOnlyList<AppLaunchAnswer>> ReadLaunchAnswersAsync(string view, Guid? workspaceId, CancellationToken reading,
        CancellationToken cancellationToken)
    {
        List<AppLaunchAnswer> answers = [];
        try
        {
            foreach (IAppLaunchAnswers source in (launchAnswers ?? []).Where(source => source.View == view))
            {
                await foreach (AppLaunchAnswer answer in source.ReadAsync(workspaceId, reading))
                {
                    answers.Add(answer);
                    if (answer.Result.IsError == true)
                    {
                        // The message of a failure can hold the words of a host or a caller, so only its code is logged.
                        LaunchAnswerIsAFailure(logger, answer.Tool, answer.Result.Meta?[ToolResults.FailureKey]?["code"]?.ToString());
                    }
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LaunchAnswersCutShort(logger, view, answers.Count);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            LaunchAnswersFailed(logger, view, answers.Count, failure.GetType().Name);
        }

        return answers;
    }

    // The access to the host is an addition too, under the same rules. A source that has none to give answers null,
    // and one that fails or takes too long gives none. The log names the view and the kind of a failure, never its
    // message, which could quote a host, and never a ticket.
    private async Task<AppHostAccess?> OpenHostViewAsync(string view, CancellationToken reading, CancellationToken cancellationToken)
    {
        if ((hostViews ?? []).FirstOrDefault(source => source.View == view) is not { } source)
        {
            return null;
        }

        try
        {
            // A source that does not observe the cancellation still costs no more than the budget.
            return await source.OpenAsync(reading).AsTask().WaitAsync(reading);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            HostViewCutShort(logger, view);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            HostViewFailed(logger, view, failure.GetType().Name);
        }

        return null;
    }

    private CallToolResult OpenView(RequestContext<CallToolRequestParams> requestContext, string[] enabled, string selected,
        WorkspaceContextInput? context, Guid? workspaceId, bool includeCatalog, out Guid? selectedId, CancellationToken cancellationToken)
    {
        WorkspaceContextInput? workspaceContext = includeCatalog || enabled.Contains(WorkspaceModule.ModuleId)
            ? WorkspaceRequestContext.Read(requestContext, context)
            : null;
        (WorkspaceLaunchIdentity[]? workspaces, string? catalogError) = includeCatalog ? ReadLaunchCatalog(cancellationToken) : (null, null);
        WorkspaceContextInput? selectionContext = includeCatalog && workspaceContext is ({ ThreadId: not null } or { ProjectId: not null })
            ? workspaceContext : null;
        WorkspaceLaunchSelection selection;
        try
        {
            selection = launches.Resolve(workspaceId, selectionContext, workspaces?.Select(workspace => workspace.Id).ToArray(), cancellationToken);
        }
        catch (WorkspaceStorageException error)
        {
            catalogError ??= error.Message;
            selection = new WorkspaceLaunchSelection.Unselected();
        }
        (selectedId, string? source) = ProjectSelection(selection);
        string view = selected switch { "designer" => "Designer", "backlog" => "Backlog", _ => "Index" };
        string launcher = "./epic.ps1 " + selected;
        return LaunchResult(new ViewLaunch(enabled, selected, workspaceContext, workspaces, selectedId,
            source, catalogError), McpAppDisplay.IsAvailable(requestContext.Server.ClientCapabilities)
            ? $"Epic {view} is open."
            : McpAppDisplay.Unavailable($"Epic {view} app", launcher) + $" The {view} data tools still work in this client.");
    }

    /// <summary>
    /// Opens setup until the catalog has a workspace, then opens Epic workspace.
    /// </summary>
    /// <param name="requestContext">The current request; its metadata may carry the host context.</param>
    /// <param name="cancellationToken">Cancels the workspace and link reads.</param>
    /// <param name="context">Stable IDs of the current chat and project. Pass them when the host does not send epic/context metadata, and omit them otherwise. Never invent an ID.</param>
    /// <param name="workspaceId">ID of a workspace to open for this call only, from workspace_catalog or an earlier Workspace result. Omit it to use the chat link, project default, or last selected workspace. No link changes.</param>
    /// <returns>The Workspace entry: setup, or the workspace that opens with what selected it.</returns>
    [McpServerTool(Name = "workspace_open", Title = "Open Epic workspace", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(WorkspaceEntryPayload))]
    [Description("Returns the Workspace entry and opens the thread override or project default, or else the last selected workspace as an unlinked fallback. Use epic_open to launch Epic. Pass stable context identities when the host does not supply epic/context metadata. An explicit workspaceId selects only this opening and does not change links. Shows setup when no workspace exists.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial CallToolResult Open(RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken,
        HostContext? context = null, Guid? workspaceId = null) =>
        Envelope.Run(authorization, [WorkspaceActions.Read], writes: false, () => EntryResult(ReadWorkspace(requestContext, WorkspaceRequestContext.Read(requestContext, context?.ToInput()), workspaceId, cancellationToken)));

    /// <summary>
    /// Saves the selected workspace for future launches in unlinked chats.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace the person just opened using the workspace picker or setup.</param>
    /// <param name="requestContext">The current request, which may supply the host context.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <param name="context">Stable host context supplied by the app when the host does not send it.</param>
    /// <returns>The saved workspace ID.</returns>
    [McpServerTool(Name = RememberName, Title = "Remember the opened workspace", ReadOnly = false, Destructive = false,
        Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(RememberedWorkspace))]
    [Description("Remembers the workspace the person opened in the Epic app as a fallback for later launches.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public partial CallToolResult Remember(Guid workspaceId, RequestContext<CallToolRequestParams> requestContext,
        CancellationToken cancellationToken, HostContext? context = null) =>
        Envelope.Run(authorization, [WorkspaceActions.Read, WorkspaceActions.Write], writes: true, () =>
        {
            try
            {
                links.Remember(workspaceId, WorkspaceRequestContext.Read(requestContext, context?.ToInput()), cancellationToken);
                return ToolResults.Ok(new RememberedWorkspace(workspaceId));
            }
            catch (WorkspaceStorageException error)
            {
                return WorkspaceToolEnvelope.WriteFailure(error, new { workspaceId });
            }
        });

    /// <summary>
    /// Identifies the workspace saved as a fallback.
    /// </summary>
    /// <param name="WorkspaceId">The opened workspace.</param>
    private sealed record RememberedWorkspace(Guid WorkspaceId);

    private static string? ExplicitSource(Guid? workspaceId) => workspaceId.HasValue ? WireSource(WorkspaceLaunchSource.Explicit) : null;

    private const string NotRegistered = "The workspace is not registered in this installation.";

    private (Guid? Id, string? Source) ProjectSelection(WorkspaceLaunchSelection selection)
    {
        if (selection is WorkspaceLaunchSelection.Unselected { RecentReadFailure: { } error })
        {
            RecentSelectionUnavailable(logger, error);
        }
        return selection switch
        {
            WorkspaceLaunchSelection.Selected(var id, var source) => (id, WireSource(source)),
            WorkspaceLaunchSelection.Unavailable(var id, var source) => (id, WireSource(source)),
            WorkspaceLaunchSelection.Unselected => (null, null)
        };
    }

    private static string? WireSource(WorkspaceLaunchSource source) => source switch
    {
        WorkspaceLaunchSource.Explicit => "explicit",
        WorkspaceLaunchSource.Thread => "thread",
        WorkspaceLaunchSource.Project => "project",
        WorkspaceLaunchSource.Recent => "recent",
        WorkspaceLaunchSource.Sole => null,
        _ => throw new ArgumentOutOfRangeException(nameof(source))
    };

    [LoggerMessage(EventId = 3102, Level = LogLevel.Warning, Message = "The last selected workspace could not be read. The launch opens without it.")]
    private static partial void RecentSelectionUnavailable(ILogger logger, Exception cause);

    [LoggerMessage(EventId = 3105, Level = LogLevel.Warning, Message = "The launch answer of {Tool} is a failure with code {Code}.")]
    private static partial void LaunchAnswerIsAFailure(ILogger logger, string tool, string? code);

    [LoggerMessage(EventId = 3106, Level = LogLevel.Warning, Message = "The answers of the {View} view took too long. The launch opens with the {Count} it has.")]
    private static partial void LaunchAnswersCutShort(ILogger logger, string view, int count);

    [LoggerMessage(EventId = 3107, Level = LogLevel.Warning, Message = "The answers of the {View} view could not be read ({Failure}). The launch opens with the {Count} it has.")]
    private static partial void LaunchAnswersFailed(ILogger logger, string view, int count, string failure);

    [LoggerMessage(EventId = 3108, Level = LogLevel.Warning, Message = "The access of the {View} view to the host took too long. The launch opens without it.")]
    private static partial void HostViewCutShort(ILogger logger, string view);

    [LoggerMessage(EventId = 3109, Level = LogLevel.Warning, Message = "The access of the {View} view to the host could not be opened ({Failure}). The launch opens without it.")]
    private static partial void HostViewFailed(ILogger logger, string view, string failure);

    private WorkspaceOpening ReadWorkspace(RequestContext<CallToolRequestParams> requestContext, WorkspaceContextInput? context,
        Guid? workspaceId, CancellationToken cancellationToken)
    {
        (WorkspaceEntry entry, WorkspaceLaunchSelection selection) = launches.ReadEntry(workspaceId, context, cancellationToken);
        (Guid? selectedId, string? source) = ProjectSelection(selection);
        cancellationToken.ThrowIfCancellationRequested();

        string summary = entry.FirstWorkspace
            ? Summary(requestContext, "Open the Epic view to create your first workspace.", "No workspace is registered yet.")
            : entry.Workspaces.Length == 0
                ? Summary(requestContext, "No workspace is available to this Epic host.", "No workspace is available to this Epic host.")
                : selection is WorkspaceLaunchSelection.Selected(_, WorkspaceLaunchSource.Recent) && entry.Workspace is { } restored
                    // The person did not choose this workspace in this chat, so the text must not read as a selection.
                    ? Summary(requestContext, $"Epic workspace: {restored.Name}. It is the last selected workspace; this chat is not linked to it.",
                        $"Last selected workspace: {restored.Name}. This chat is not linked to it.")
                    : Summary(requestContext, "Epic workspace: " + entry.Workspace?.Name,
                        entry.Workspace is { } active ? $"Selected workspace: {active.Name}." : "No workspace is selected.");
        return new(entry, context, selectedId, source, summary, Registered: selection is not WorkspaceLaunchSelection.Unavailable);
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
    /// <param name="RequestedWorkspaceId">The workspace the user or a binding requested, including an unavailable workspace.</param>
    /// <param name="SelectionSource">Explicit, thread, project or recent; null for an unlinked implicit opening.</param>
    /// <param name="Summary">The text for content-only clients.</param>
    /// <param name="Registered">False when the explicit or linked workspace is not in the catalog.</param>
    private sealed record WorkspaceOpening(WorkspaceEntry Entry, WorkspaceContextInput? Context, Guid? RequestedWorkspaceId,
        string? SelectionSource, string Summary, bool Registered);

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

    /// <summary>
    /// Describes a workspace a launch can show before reading its repositories.
    /// </summary>
    internal sealed record WorkspaceLaunchIdentity(Guid Id, string Code, string Name);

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

        public bool IndexConnected { get; init; }

        public bool IndexSummariesAvailable { get; init; }
    }

    private CallToolResult LaunchResult(EpicLaunch launch, string summary) => ToolResults.Ok<object>(
        launch with
        {
            ReviewsAvailable = ReviewsAvailable,
            CanLinkWorkspaces = CanLinkWorkspaces,
            IndexConnected = appModules?.IndexConnected == true,
            IndexSummariesAvailable = capabilities?.Offers(new("tool", "index_document_summary_request")) == true
        },
        summary);

    // No Epic view is enabled.
    private sealed record NoViewLaunch(string[] EnabledModules) : EpicLaunch(EnabledModules, null);

    // Workspace opens with the entry workspace_open returns.
    private sealed record WorkspaceLaunch(string[] EnabledModules, WorkspaceEntryPayload WorkspaceEntry)
        : EpicLaunch(EnabledModules, WorkspaceModule.ModuleId);

    // Index, Designer or Backlog opens with the linked selection and, under workspace.read, the access-filtered catalog.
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
    /// <param name="requestContext">The current request; its metadata may carry the host context.</param>
    /// <param name="cancellationToken">Cancels the catalog read.</param>
    /// <param name="context">Stable IDs of the current chat and project, to link the new workspace when it is launched. Pass them when the host does not send epic/context metadata, and omit them otherwise. Never invent an ID.</param>
    /// <returns>A setup entry with a new draft ID; nothing is stored until the view launches the workspace.</returns>
    [McpServerTool(Name = "workspace_create", Title = "Create Epic workspace", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(WorkspaceEntryPayload))]
    [Description("Creates a new Epic workspace setup draft. Use epic_open to open a linked workspace or project default. Pass stable context identities to link the new workspace when it is launched.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial CallToolResult CreateWorkspace(RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken, HostContext? context = null) =>
        Envelope.Run(authorization, [WorkspaceActions.Write], writes: false, () =>
        {
            WorkspaceContextSelection selection = links.Resolve(WorkspaceRequestContext.Read(requestContext, context?.ToInput()), cancellationToken);
            WorkspaceEntry entry = registration.Entry(create: true, cancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return EntryResult(entry, Summary(requestContext,
                "Name the workspace and choose its repository folders in the Epic view.",
                "Workspace setup continues in the Epic workspace view."), selection.Context);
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
        Envelope.Run(authorization, [WorkspaceActions.Write], writes: false, () => ToolResults.Ok(FolderListingResult.From(registration.BrowseFolders(path, cancellationToken))));

    /// <summary>
    /// Registers the confirmed draft and its checkout folders as one operation.
    /// </summary>
    /// <param name="draftId">ID of the setup draft, from workspace_create or workspace_open in setup mode. Repeat it unchanged to retry the same registration.</param>
    /// <param name="name">Display name of the new workspace.</param>
    /// <param name="repositories">Repository folders to register with the workspace; an empty list registers a workspace without repositories.</param>
    /// <param name="cancellationToken">Cancels folder checks and storage before the registration commits.</param>
    /// <returns>The registered workspace with the IDs of its repositories.</returns>
    [McpServerTool(Name = "workspace_launch", Title = "Register a workspace", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(EntryWorkspace))]
    [Description("Registers the workspace and selected repository folders with their names and short keys.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public partial CallToolResult LaunchWorkspace(Guid draftId, string name, RepositoryFolderArgument[] repositories, CancellationToken cancellationToken) =>
        Envelope.Run(authorization, [WorkspaceActions.Write], writes: true, () =>
        {
            WorkspaceRepositoryInput[] inputs = repositories is null
                ? throw new WorkspaceSetupException("Provide repositories as a list. An empty list registers a workspace without repositories.")
                : [.. repositories.Select(repository => repository?.ToInput() ?? throw new WorkspaceSetupException("Each repository needs a path, a name and a short key."))];
            try
            {
                return ToolResults.Ok(EntryWorkspace.From(registration.Launch(draftId, name, inputs, cancellationToken)));
            }
            catch (WorkspaceStorageException error)
            {
                return WorkspaceToolEnvelope.WriteFailure(error, new { draftId });
            }
        });

    // A client that cannot display the view gets the state and where the view is available, never a prompt to look at it.
    private static string Summary(RequestContext<CallToolRequestParams> requestContext, string prompt, string state) =>
        McpAppDisplay.IsAvailable(requestContext.Server.ClientCapabilities)
            ? prompt
            : state + " " + McpAppDisplay.Unavailable("Epic workspace view", "./epic.ps1 workspace");

    // The host capability registry describes composition without relying on the Reviews service registrations.
    private bool ReviewsAvailable => capabilities?.Exists("reviews.query") == true;

    private bool CanLinkWorkspaces => authorization.Allows(WorkspaceActions.Write);

    /// <summary>
    /// Gives setup and the shared shell the same Workspace entry shape.
    /// </summary>
    internal sealed record WorkspaceEntryPayload(string Mode, bool FirstWorkspace, Guid? DraftId, RegisteredWorkspace? Workspace,
        RegisteredWorkspace[] Workspaces, WorkspaceContextInput? Context,
        [property: Description(SelectionSourceDescription)] string? SelectionSource)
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

internal sealed record EpicAppModules(string[] Enabled, string? Default, bool IndexConnected = false);
