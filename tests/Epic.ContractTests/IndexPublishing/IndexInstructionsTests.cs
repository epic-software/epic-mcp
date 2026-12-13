using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Mcp.Hosting;
using Epic.Modules.Index;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;

namespace Epic.ContractTests.IndexPublishing;

/// <summary>
/// Verifies what the server instructions of a connected installation say about the copy of a host index on this PC.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class IndexInstructionsTests
{
    /// <summary>
    /// What clients keep of the server instructions, in characters, for all modules together.
    /// </summary>
    private const int KeptByClients = 4096;

    /// <summary>
    /// The instructions of a connected installation name the three tools and say that publishing is the person's
    /// decision. With those of every other module they fit in what clients keep.
    /// </summary>
    [Test]
    public async Task Instructions_EveryModuleConnected_NameTheToolsAndFitInWhatClientsKeep()
    {
        // Arrange
        var services = new ServiceCollection();
        IReadOnlyList<ModuleRegistration> release = ModuleCatalog.Registrations(NoDatabase.Path);
        foreach (IMcpModule module in ModuleComposition.Create([.. release.Select(registration => registration.Id)], release))
        {
            IMcpModule composed = module.Id == IndexModule.ModuleId ? new IndexModule(NoDatabase.Path, ConnectedIndex.Settings) : module;
            composed.ConfigureServices(services);
        }

        // Act
        await using ServiceProvider provider = services.BuildServiceProvider();
        string instructions = provider.GetRequiredService<IOptions<McpServerOptions>>().Value.ServerInstructions!;

        // Assert
        await Assert.That(instructions).Contains("index_fetch copies a host index to this PC");
        await Assert.That(instructions).Contains("Publishing is the person's decision: run index_publish_preview");
        await Assert.That(instructions).DoesNotContain("Nothing copies an index");
        await Assert.That(instructions.Length).IsLessThanOrEqualTo(KeptByClients);
    }
}
