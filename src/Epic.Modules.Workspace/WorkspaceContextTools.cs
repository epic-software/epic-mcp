using System.ComponentModel;
using System.Text.Json;
using Epic.Mcp;
using Epic.Workspace;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>
/// Gives every MCP client the same linking operations, including clients without app UI.
/// </summary>
[McpServerToolType]
internal sealed class WorkspaceContextTools(WorkspaceContextLinks links, WorkspaceLinkSettings settings, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Keeps module descriptors aligned with context tools.
    /// </summary>
    internal static IReadOnlyList<string> Names { get; } = ["workspace_context_resolve", "workspace_context_link", "workspace_context_unlink"];

    /// <summary>
    /// Reads an override or inherited default without pinning the chat.
    /// </summary>
    [McpServerTool(Name = "workspace_context_resolve", ReadOnly = true, Destructive = false)]
    [Description("Resolves a thread override, then its project default. Pass stable authority, threadId and projectId in context when the host does not supply epic/context metadata. Resolution never creates a thread exception.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public ValueTask<CallToolResult> Resolve(RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken, WorkspaceContextInput? context = null) =>
        Run("workspace.read", () => ValueTask.FromResult(links.Resolve(WorkspaceRequestContext.Read(requestContext, context), cancellationToken)));

    /// <summary>
    /// Makes chat exceptions without replacing an existing project default.
    /// </summary>
    [McpServerTool(Name = "workspace_context_link", ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Links a workspace to a thread or project. Thread scope creates an explicit link and initializes its project default only when absent. Project scope explicitly changes the default and preserves thread overrides. Automatic linking is the default. If requiresConfirmation is true, ask the user before retrying with confirmed=true. Use a provider/account authority and stable IDs; never invent an ID.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public ValueTask<CallToolResult> Link(Guid workspaceId, RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken,
        string scope = "thread", WorkspaceContextInput? context = null, bool confirmed = false) =>
        Run("workspace.write", async () =>
        {
            var current = Required(requestContext, context);
            var selection = links.Resolve(current, cancellationToken);
            if ((scope != "thread" || current.ThreadId is null) && (scope != "project" || current.ProjectId is null))
            {
                throw new WorkspaceSetupException("The selected scope requires its external identifier.");
            }
            if (!confirmed && await settings.AskBeforeLinkingAsync(cancellationToken))
            {
                return new WorkspaceContextLinkResult(selection.WorkspaceId, selection.Source, current, true, workspaceId);
            }
            selection = links.Link(workspaceId, current, scope, cancellationToken);
            return new WorkspaceContextLinkResult(selection.WorkspaceId, selection.Source, current);
        });

    /// <summary>
    /// Removes an exception or default without changing other bindings.
    /// </summary>
    [McpServerTool(Name = "workspace_context_unlink", ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Removes only the selected thread or project link. Unlinking a thread makes it inherit its project default again. Unlinking a project preserves explicit thread links.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public ValueTask<CallToolResult> Unlink(RequestContext<CallToolRequestParams> requestContext, CancellationToken cancellationToken,
        string scope = "thread", WorkspaceContextInput? context = null) =>
        Run("workspace.write", () => ValueTask.FromResult(links.Unlink(Required(requestContext, context), scope, cancellationToken)));

    private static WorkspaceContextInput Required(RequestContext<CallToolRequestParams> request, WorkspaceContextInput? context) =>
        WorkspaceRequestContext.Read(request, context)
            ?? throw new WorkspaceSetupException("The host did not supply a stable context. Pass authority and threadId or projectId.");

    private async ValueTask<CallToolResult> Run<T>(string action, Func<ValueTask<T>> operation)
    {
        try
        {
            authorization.Demand(action);
            return new() { StructuredContent = JsonSerializer.SerializeToElement(await operation(), ModuleContract.Json), Content = [] };
        }
        catch (Exception error) when (error is WorkspaceSetupException or ArgumentException or JsonException or InvalidOperationException or UnauthorizedAccessException)
        {
            return new()
            {
                IsError = true,
                Content = [new TextContentBlock { Text = error is UnauthorizedAccessException
                ? "Workspace access is not authorized." : error.Message }]
            };
        }
    }

    private sealed record WorkspaceContextLinkResult(Guid? WorkspaceId, string? Source, WorkspaceContextInput Context,
        bool RequiresConfirmation = false, Guid? RequestedWorkspaceId = null);
}
