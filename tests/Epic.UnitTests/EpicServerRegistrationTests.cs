using Epic.Mcp.Hosting;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.UnitTests;

/// <summary>
/// Verifies that a host that registers the shared MCP server is known to clients by the identity it gave.
/// </summary>
public sealed class EpicServerRegistrationTests
{
    /// <summary>
    /// The identity a host passes is the one the server options carry, unchanged.
    /// </summary>
    [Test]
    [EpicRequirement("mcp-server-identity")]
    public async Task AddEpicServer_HostGivesAnIdentity_ConfiguresTheServerWithThatIdentity()
    {
        // Arrange
        var identity = new Implementation { Name = "host-one", Title = "Host One", Version = "1.2.3" };
        var services = new ServiceCollection();

        // Act
        services.AddEpicServer(identity);

        // Assert
        await using ServiceProvider provider = services.BuildServiceProvider();
        McpServerOptions options = provider.GetRequiredService<IOptions<McpServerOptions>>().Value;
        await Assert.That(options.ServerInfo).IsSameReferenceAs(identity);
    }
}
