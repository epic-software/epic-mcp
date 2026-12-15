using Epic.Infra.Hosted.Addressing;
using Epic.Mcp.Launch;
using Epic.Modules.Index.Composition;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests.Launch;

/// <summary>
/// Verifies that only a connected installation gives the launch of the Index view an access to a host.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class IndexHostViewRegistrationTests
{
    /// <summary>
    /// A standalone installation has no host, so its Index module registers no access and its launch is as before.
    /// </summary>
    [Test]
    [EpicRequirement("index-module")]
    public async Task ConfigureMcp_StandaloneInstallation_RegistersNoHostView()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        LocalIndexModule.Create(NoDatabase.Path).ConfigureMcp(services.AddMcpServer());

        // Assert
        await Assert.That(services.Count(service => service.ServiceType == typeof(IAppHostView))).IsEqualTo(0);
    }

    /// <summary>
    /// A connected installation registers one access, for the Index view.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task ConfigureMcp_ConnectedInstallation_RegistersOneHostView()
    {
        // Arrange
        var services = new ServiceCollection();
        HostSettings settings = ConnectedIndex.Settings;

        // Act
        LocalIndexModule.Create(NoDatabase.Path, settings).ConfigureMcp(services.AddMcpServer());

        // Assert
        await Assert.That(services.Count(service => service.ServiceType == typeof(IAppHostView))).IsEqualTo(1);
    }
}
