using System.ComponentModel;
using Epic.Mcp;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>
/// Gives every MCP client the same linking operations, including clients without app UI.
/// </summary>
/// <remarks>
/// <para>
/// When the installation asks before linking, consent must come from the person. The model-facing link asks the
/// person through elicitation when the client can, and then ignores its <c>confirmed</c> argument, because a model
/// can set that argument itself. A client without elicitation keeps the argument as the fallback.
/// </para>
/// <para>
/// The Epic view asks the person with its own dialog and links through an app-only variant that honors
/// <c>confirmed</c>. An MCP Apps host never offers an app-only tool to the model, and the tool boundary refuses it
/// to clients without MCP Apps support, so the person is not asked twice and a model cannot reach that variant.
/// </para>
/// </remarks>
[McpServerToolType]
internal sealed partial class WorkspaceContextTools(WorkspaceContextLinks links, WorkspaceLinkSettings settings,
    IWorkspaceCatalogQueryService catalog, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Names the app-only link the Epic view calls after the person confirmed in the view.
    /// </summary>
    internal const string LinkFromViewName = "workspace_context_link_app";

    /// <summary>
    /// Keeps module descriptors aligned with context tools.
    /// </summary>
    internal static IReadOnlyList<string> Names { get; } = ["workspace_context_resolve", "workspace_context_link", LinkFromViewName, "workspace_context_unlink"];

    private static ToolEnvelope Envelope => WorkspaceToolEnvelope.Instance;

    /// <summary>
    /// Reads an override or inherited default without pinning the chat.
    /// </summary>
    /// <param name="requestContext">The current request; its metadata may carry the host context.</param>
    /// <param name="cancellationToken">Cancels the link read.</param>
    /// <param name="context">Stable IDs of the current chat and project. Pass them when the host does not send epic/context metadata, and omit them otherwise. Never invent an ID.</param>
    /// <returns>The workspace the context opens and which link selected it.</returns>
    [McpServerTool(Name = "workspace_context_resolve", Title = "Resolve the linked workspace", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(WorkspaceContextSelectionResult))]
    [Description("Resolves a thread override, then its project default. Pass stable authority, threadId and projectId in context when the host does not supply epic/context metadata. Resolution never creates a thread exception.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial ValueTask<CallToolResult> Resolve(RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken, HostContext? context = null) =>
        ValueTask.FromResult(Envelope.Run(authorization, WorkspaceActions.Read, () =>
            ToolResults.Ok(WorkspaceContextSelectionResult.From(links.Resolve(WorkspaceRequestContext.Read(requestContext, context?.ToInput()), cancellationToken)))));

    /// <summary>
    /// Makes chat exceptions without replacing an existing project default, with the person's consent when the installation asks for it.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace to link, from workspace_catalog or a Workspace result.</param>
    /// <param name="requestContext">The current request; its metadata may carry the host context, and its client may ask the person.</param>
    /// <param name="cancellationToken">Cancels the reads, the question to the person and the link before it commits.</param>
    /// <param name="scope">Link to change: thread links the current chat and sets the project default only when the project has none; project changes the project default and keeps chats with their own link.</param>
    /// <param name="context">Stable IDs of the current chat and project. Pass them when the host does not send epic/context metadata, and omit them otherwise. Never invent an ID.</param>
    /// <param name="confirmed">Used only when this client cannot ask the person itself: pass true after an earlier result had requiresConfirmation true and the person agreed in the conversation. When the client can ask, Epic asks the person and ignores this value.</param>
    /// <returns>The workspace the context opens after the call, or the unchanged selection while the link waits for consent.</returns>
    [McpServerTool(Name = "workspace_context_link", Title = "Link a workspace to this chat or project", ReadOnly = false, Destructive = false,
        Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(WorkspaceContextLinkResult))]
    [Description("Links a workspace to a thread or project. Thread scope creates an explicit link and initializes its project default only when absent. Project scope explicitly changes the default and preserves thread overrides. Automatic linking is the default. " +
        "When the installation asks before linking, Epic asks the person through the client and links only if they agree; if they decline, nothing is linked. " +
        "A client that cannot ask gets requiresConfirmation true instead: then ask the user and call again with confirmed=true only if they agree. Use a provider/account authority and stable IDs; never invent an ID.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial ValueTask<CallToolResult> Link(Guid workspaceId, RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken,
        ContextScope scope = ContextScope.Thread, HostContext? context = null, bool confirmed = false) =>
        Write(Envelope.RunAsync(authorization, WorkspaceActions.Write, async () =>
        {
            (WorkspaceContextInput current, string target) = Target(requestContext, context, scope);
            try
            {
                if (!await settings.AskBeforeLinkingAsync(cancellationToken))
                {
                    return Commit(workspaceId, current, target, cancellationToken);
                }

                string question = Question(Workspace(workspaceId, cancellationToken), current, target);
                return await PersonConfirmation.AskAsync(requestContext, question, cancellationToken) switch
                {
                    PersonAnswer.Yes => Commit(workspaceId, current, target, cancellationToken),
                    PersonAnswer.No => ToolResults.Rejected("The person declined the link. Nothing was linked. Do not link this workspace again unless the person asks for it."),
                    _ when confirmed => Commit(workspaceId, current, target, cancellationToken),
                    _ => Pending(workspaceId, current, cancellationToken)
                };
            }
            catch (WorkspaceStorageException error)
            {
                return WorkspaceToolEnvelope.WriteFailure(error, new { context = current, scope = target, workspaceId }, readBeforeWrite: true);
            }
        }));

    /// <summary>
    /// Links the workspace the person chose in the Epic view, after the view asked them with its own dialog.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace the person chose in the view.</param>
    /// <param name="requestContext">The current request; its metadata may carry the host context.</param>
    /// <param name="cancellationToken">Cancels the reads and the link before it commits.</param>
    /// <param name="scope">Link to change: thread links the current chat and sets the project default only when the project has none; project changes the project default and keeps chats with their own link.</param>
    /// <param name="context">Stable IDs of the current chat and project, as the view received them.</param>
    /// <param name="confirmed">True after the person clicked Link workspace in the view's confirmation dialog.</param>
    /// <returns>The workspace the context opens after the call, or the unchanged selection while the link waits for the person's click.</returns>
    [McpServerTool(Name = LinkFromViewName, Title = "Link a workspace from the Epic view", ReadOnly = false, Destructive = false,
        Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(WorkspaceContextLinkResult))]
    [Description("Links a workspace to a thread or project for the Epic view. When the installation asks before linking, returns requiresConfirmation true until the view calls again with confirmed=true after the person clicked Link workspace in its dialog.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public partial ValueTask<CallToolResult> LinkFromView(Guid workspaceId, RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken,
        ContextScope scope = ContextScope.Thread, HostContext? context = null, bool confirmed = false) =>
        Write(Envelope.RunAsync(authorization, WorkspaceActions.Write, async () =>
        {
            (WorkspaceContextInput current, string target) = Target(requestContext, context, scope);
            try
            {
                return !confirmed && await settings.AskBeforeLinkingAsync(cancellationToken)
                    ? Pending(workspaceId, current, cancellationToken)
                    : Commit(workspaceId, current, target, cancellationToken);
            }
            catch (WorkspaceStorageException error)
            {
                return WorkspaceToolEnvelope.WriteFailure(error, new { context = current, scope = target, workspaceId }, readBeforeWrite: true);
            }
        }));

    /// <summary>
    /// Removes an exception or default without changing other bindings.
    /// </summary>
    /// <param name="requestContext">The current request; its metadata may carry the host context.</param>
    /// <param name="cancellationToken">Cancels the unlink before it commits.</param>
    /// <param name="scope">Link to remove: thread removes the current chat's own link so it inherits the project default again; project removes the project default and keeps chats with their own link.</param>
    /// <param name="context">Stable IDs of the current chat and project. Pass them when the host does not send epic/context metadata, and omit them otherwise. Never invent an ID.</param>
    /// <returns>The workspace the context opens after the link is removed.</returns>
    [McpServerTool(Name = "workspace_context_unlink", Title = "Unlink a workspace from this chat or project", ReadOnly = false, Destructive = false,
        Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(WorkspaceContextSelectionResult))]
    [Description("Removes only the selected thread or project link. Unlinking a thread makes it inherit its project default again. Unlinking a project preserves explicit thread links.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial ValueTask<CallToolResult> Unlink(RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken,
        ContextScope scope = ContextScope.Thread, HostContext? context = null) =>
        ValueTask.FromResult(WorkspaceToolEnvelope.Write(Envelope.Run(authorization, WorkspaceActions.Write, () =>
        {
            (WorkspaceContextInput current, string target) = Target(requestContext, context, scope);
            try
            {
                return ToolResults.Ok(WorkspaceContextSelectionResult.From(links.Unlink(current, target, cancellationToken)));
            }
            catch (WorkspaceStorageException error)
            {
                return WorkspaceToolEnvelope.WriteFailure(error, new { context = current, scope = target });
            }
        })));

    private static async ValueTask<CallToolResult> Write(ValueTask<CallToolResult> result) => WorkspaceToolEnvelope.Write(await result);

    private CallToolResult Commit(Guid workspaceId, WorkspaceContextInput context, string scope, CancellationToken cancellationToken)
    {
        try
        {
            return ToolResults.Ok(WorkspaceContextLinkResult.From(links.Link(workspaceId, context, scope, cancellationToken), context));
        }
        catch (WorkspaceStorageException error)
        {
            return WorkspaceToolEnvelope.WriteFailure(error, new { context, scope, workspaceId });
        }
    }

    private CallToolResult Pending(Guid workspaceId, WorkspaceContextInput context, CancellationToken cancellationToken) =>
        ToolResults.Ok(WorkspaceContextLinkResult.From(links.Resolve(context, cancellationToken), context, workspaceId));

    // The question names the workspace by the name the person gave it, and says what a yes changes.
    private static string Question(WorkspaceSummary workspace, WorkspaceContextInput context, string scope) => scope == "project"
        ? $"Make the Epic workspace \"{workspace.Name}\" the default for this project? Chats with their own link keep it."
        : context.ProjectId is null
            ? $"Link the Epic workspace \"{workspace.Name}\" to this chat?"
            : $"Link the Epic workspace \"{workspace.Name}\" to this chat? It also becomes the project default if the project has none.";

    // The person is only asked about a workspace that exists here.
    private WorkspaceSummary Workspace(Guid workspaceId, CancellationToken cancellationToken) =>
        catalog.FindWorkspace(workspaceId, cancellationToken) is { } workspace && workspace.OrganizationId == WorkspaceCatalogScope.OrganizationId
            ? workspace
            : throw new WorkspaceSetupException("The workspace is not registered in this installation.");

    private static (WorkspaceContextInput Context, string Scope) Target(RequestContext<CallToolRequestParams> request, HostContext? context, ContextScope scope)
    {
        WorkspaceContextInput current = Required(request, context);
        string name = ScopeName(scope);
        if ((name != "thread" || current.ThreadId is null) && (name != "project" || current.ProjectId is null))
        {
            throw new WorkspaceSetupException("The selected scope requires its external identifier.");
        }

        return (current, name);
    }

    private static string ScopeName(ContextScope scope) => scope switch
    {
        ContextScope.Thread => "thread",
        ContextScope.Project => "project",
        _ => throw new WorkspaceSetupException("Choose thread or project as the scope.")
    };

    private static WorkspaceContextInput Required(RequestContext<CallToolRequestParams> request, HostContext? context) =>
        WorkspaceRequestContext.Read(request, context?.ToInput())
            ?? throw new WorkspaceSetupException("The host did not supply a stable context. Pass authority and threadId or projectId.");
}
