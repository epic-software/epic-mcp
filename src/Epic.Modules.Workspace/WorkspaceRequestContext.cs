using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Mcp;
using Epic.Workspace;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>
/// Keeps host metadata conventions outside Workspace policy and persistence.
/// </summary>
internal static class WorkspaceRequestContext
{
    /// <summary>
    /// Prefers explicit portable context, then the host's namespaced context envelope.
    /// </summary>
    /// <param name="request">The current MCP request, never an MCP connection identity.</param>
    /// <param name="context">An explicit context supplied by a client adapter.</param>
    /// <returns>A stable host reference when supplied; null when the host supplies none.</returns>
    internal static WorkspaceContextInput? Read(RequestContext<CallToolRequestParams> request, WorkspaceContextInput? context)
    {
        if (context is not null)
        {
            return context;
        }
        JsonObject? meta = request.Params?.Meta;
        if (meta?["epic/context"] is { } value)
        {
            try
            {
                return value.Deserialize<WorkspaceContextInput>(ModuleContract.Json)
                    ?? throw new WorkspaceSetupException("The host supplied an empty Epic context.");
            }
            catch (JsonException)
            {
                throw new WorkspaceSetupException("The host supplied an invalid Epic context.");
            }
        }
        if (meta?["openai/session"]?.GetValue<string>() is not { Length: > 0 } session)
        {
            return null;
        }
        var account = JsonSerializer.Serialize(new[] {
            meta["openai/organization"]?.GetValue<string>(),
            meta["openai/subject"]?.GetValue<string>()
        });
        var authority = "openai/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(account)));
        return new(authority, session);
    }
}
