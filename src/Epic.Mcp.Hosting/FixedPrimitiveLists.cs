using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.Mcp.Hosting;

/// <summary>
/// Tells clients that the tools, resources and prompts of this host do not change while it runs.
/// </summary>
/// <remarks>
/// Every module registers its primitives before the transport starts and none is added or removed afterwards.
/// A client therefore has no change notification to wait for and may keep a list it has read.
/// </remarks>
public static class FixedPrimitiveLists
{
    /// <summary>
    /// How long a client may keep a list of tools, resources or prompts before it asks again.
    /// </summary>
    /// <remarks>
    /// The lists cannot change within one host process, so the time only bounds how long a client that keeps its
    /// cache across a restart, for example after an upgrade, shows the lists of the previous version. Five
    /// minutes keeps that short and still spares a client the list on every request.
    /// </remarks>
    public static readonly TimeSpan TimeToLive = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Who may reuse a list a client has read.
    /// </summary>
    /// <remarks>
    /// Private, because the lists depend on the capabilities the requesting client declared: a client without
    /// MCP Apps support is not offered what only an app view can use. A cache shared between clients could hand
    /// one client the list of another.
    /// </remarks>
    public const CacheScope Scope = CacheScope.Private;

    private static readonly string[] s_listedPrimitives = ["tools", "resources", "prompts"];

    /// <summary>
    /// Withdraws the change notifications from the advertised capabilities and adds cache hints to the list results.
    /// </summary>
    /// <param name="server">Host-owned SDK builder; modules may register their primitives before or after this call.</param>
    /// <returns>The builder provided in <paramref name="server"/>.</returns>
    public static IMcpServerBuilder WithFixedPrimitiveLists(this IMcpServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        return server
            .WithMessageFilters(filters => filters.AddOutgoingFilter(next => (context, cancellationToken) =>
            {
                if (context.JsonRpcMessage is JsonRpcResponse { Result: JsonObject result })
                {
                    WithdrawChangeNotifications(result);
                }

                return next(context, cancellationToken);
            }))
            .WithRequestFilters(filters =>
            {
                filters.AddListToolsFilter(next => async (context, cancellationToken) =>
                    Cacheable(await next(context, cancellationToken).ConfigureAwait(false)));
                filters.AddListResourcesFilter(next => async (context, cancellationToken) =>
                    Cacheable(await next(context, cancellationToken).ConfigureAwait(false)));
                filters.AddListResourceTemplatesFilter(next => async (context, cancellationToken) =>
                    Cacheable(await next(context, cancellationToken).ConfigureAwait(false)));
                filters.AddListPromptsFilter(next => async (context, cancellationToken) =>
                    Cacheable(await next(context, cancellationToken).ConfigureAwait(false)));
            });
    }

    /// <summary>
    /// Sets <c>listChanged</c> to false in the capabilities of a handshake result and leaves every other result alone.
    /// </summary>
    /// <remarks>
    /// The SDK advertises change notifications whenever primitives are registered through its collections and
    /// has no option to say that a collection is final, so the answer is corrected on its way out. Only the
    /// results of <c>initialize</c> and <c>server/discover</c> carry capabilities next to a protocol version.
    /// </remarks>
    /// <param name="result">The result object of one outgoing JSON-RPC response.</param>
    public static void WithdrawChangeNotifications(JsonObject result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result["capabilities"] is not JsonObject capabilities
            || !(result.ContainsKey("protocolVersion") || result.ContainsKey("supportedVersions")))
        {
            return;
        }

        foreach (string primitive in s_listedPrimitives)
        {
            if (capabilities[primitive] is JsonObject declared)
            {
                declared["listChanged"] = false;
            }
        }
    }

    private static T Cacheable<T>(T result) where T : ICacheableResult
    {
        result.TimeToLive = TimeToLive;
        result.CacheScope = Scope;
        return result;
    }
}
