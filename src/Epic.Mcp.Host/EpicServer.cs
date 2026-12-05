using Epic.Mcp;

namespace Epic.Mcp.Host;

/// <summary>
/// Configures what every Epic host serves over MCP, whichever transport carries it.
/// </summary>
public static class EpicServer
{
    /// <summary>
    /// Adds the MCP server with the Epic identity, the tool and app resource boundaries and fixed primitive lists.
    /// </summary>
    /// <param name="services">Host-owned collection; the caller selects the transport on the returned builder.</param>
    /// <returns>The SDK builder modules register their tools and resources on.</returns>
    public static IMcpServerBuilder AddEpicServer(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddMcpServer(options => options.ServerInfo = ServerIdentity.Create())
            .WithToolBoundary()
            .WithAppResourceBoundary()
            .WithFixedPrimitiveLists();
    }
}
