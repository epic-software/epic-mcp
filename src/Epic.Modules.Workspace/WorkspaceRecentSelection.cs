using System.ComponentModel;
using System.Data.Common;
using System.Text.Json;
using Epic.Mcp;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

internal sealed partial class WorkspaceTools
{
    private const string RememberName = "workspace_remember";
    private const string RecentSource = "recent";

    /// <summary>
    /// Saves the selected workspace for future launches in unlinked chats.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace the person just opened using the workspace picker or setup.</param>
    /// <param name="requestContext">The current request, which may supply the host context.</param>
    /// <param name="cancellationToken">Cancels the preference write.</param>
    /// <param name="context">Stable host context supplied by the app when the host does not send it.</param>
    /// <returns>The saved workspace ID.</returns>
    [McpServerTool(Name = RememberName, Title = "Remember the opened workspace", ReadOnly = false, Destructive = false,
        Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(RememberedWorkspace))]
    [Description("Remembers the workspace the person opened in the Epic app as a fallback for later launches.")]
    [McpAppUi(ResourceUri = Uri, Visibility = [McpUiToolVisibility.App])]
    public async partial ValueTask<CallToolResult> Remember(Guid workspaceId, RequestContext<CallToolRequestParams> requestContext,
        CancellationToken cancellationToken, HostContext? context = null) =>
        WorkspaceToolEnvelope.Write(await Envelope.RunAsync(authorization, [WorkspaceActions.Read, WorkspaceActions.Write], async () =>
        {
            if (preferences is null)
            {
                return ToolResults.Rejected("Workspace preferences are unavailable.");
            }
            if (catalog.FindWorkspace(workspaceId, cancellationToken)?.OrganizationId != WorkspaceCatalogScope.OrganizationId)
            {
                return ToolResults.Rejected(NotRegistered);
            }
            var value = new RememberedWorkspace(workspaceId);
            try
            {
                await preferences.SaveValuesAsync(RecentPreferenceKey(WorkspaceRequestContext.Read(requestContext, context?.ToInput())?.Authority),
                    JsonSerializer.SerializeToElement(value, ModuleContract.Json), cancellationToken);
            }
            catch (Exception error) when (error is DbException or DbUpdateException)
            {
                return ToolResults.Error("Could not save the opened workspace.", WriteOutcome.Unknown, error);
            }
            return ToolResults.Ok(value);
        }));

    private async ValueTask<Guid?> ReadRecentWorkspace(WorkspaceContextInput? context, CancellationToken cancellationToken)
    {
        if (preferences is null)
        {
            return null;
        }
        try
        {
            JsonElement? value = await preferences.GetValuesAsync(RecentPreferenceKey(context?.Authority), cancellationToken);
            return value is { ValueKind: JsonValueKind.Object } document && document.TryGetProperty("workspaceId", out JsonElement id)
                && id.ValueKind == JsonValueKind.String && id.TryGetGuid(out Guid workspaceId) ? workspaceId : null;
        }
        catch (Exception error) when (error is DbException or JsonException)
        {
            // The catalog can still open when the optional preference cannot be read.
            return null;
        }
    }

    // Use the host account namespace across chats, or the local installation when the host supplies no context.
    private static string RecentPreferenceKey(string? authority) => authority is null ? "workspace.recent" : "workspace.recent/" + authority;

    /// <summary>
    /// Identifies the workspace saved as a fallback.
    /// </summary>
    /// <param name="WorkspaceId">The opened workspace.</param>
    private sealed record RememberedWorkspace(Guid WorkspaceId);
}
