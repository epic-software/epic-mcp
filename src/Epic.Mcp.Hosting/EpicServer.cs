using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.Mcp.Hosting;

/// <summary>
/// Configures what every Epic host serves over MCP, whichever transport carries it.
/// </summary>
public static class EpicServer
{
    /// <summary>
    /// Adds the MCP server with the host's identity, the tool and app resource boundaries and fixed primitive lists.
    /// </summary>
    /// <param name="services">Host-owned collection; the caller selects the transport on the returned builder.</param>
    /// <param name="serverInfo">The name and version the host tells its clients.</param>
    /// <returns>The SDK builder modules register their tools and resources on.</returns>
    public static IMcpServerBuilder AddEpicServer(this IServiceCollection services, Implementation serverInfo)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(serverInfo);
        return services.AddMcpServer(options => options.ServerInfo = serverInfo)
            .WithToolBoundary()
            .WithAppResourceBoundary()
            .WithFixedPrimitiveLists();
    }
}
