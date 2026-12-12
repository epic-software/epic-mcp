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

    /// <summary>
    /// Adds the Epic server for a host whose log must hold no text that a client sent.
    /// </summary>
    /// <param name="services">The services of the host.</param>
    /// <param name="serverInfo">The name and version the server reports.</param>
    /// <param name="describeCause">Describes the cause of a failed tool call without any text a client sent.</param>
    /// <returns>The server, for the host to add its transport to.</returns>
    public static IMcpServerBuilder AddEpicServer(this IServiceCollection services, Implementation serverInfo, Func<Exception, string> describeCause)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(serverInfo);
        ArgumentNullException.ThrowIfNull(describeCause);
        return services.AddMcpServer(options => options.ServerInfo = serverInfo)
            .WithToolBoundary(describeCause)
            .WithAppResourceBoundary()
            .WithFixedPrimitiveLists();
    }
}
