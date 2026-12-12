using Epic.Mcp.Hosting;

namespace Epic.Mcp.Host;

/// <summary>
/// Configures the MCP server of the local host, which identifies itself as the installed Epic release.
/// </summary>
public static class LocalEpicServer
{
    /// <summary>
    /// Adds the MCP server every Epic host serves, with the identity of this installation.
    /// </summary>
    /// <param name="services">Host-owned collection; the caller selects the transport on the returned builder.</param>
    /// <returns>The SDK builder modules register their tools and resources on.</returns>
    public static IMcpServerBuilder AddEpicServer(this IServiceCollection services) => services.AddEpicServer(ServerIdentity.Create());
}
