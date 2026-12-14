using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Mcp.Hosting;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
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
    /// Where Claude Code cuts the server instructions, in characters, for all modules together. What comes after it
    /// never reaches the model.
    /// </summary>
    private const int KeptByClients = 4096;

    /// <summary>
    /// The most that Epic lets them grow to, in characters. Every session pays for them, and a text that is let up to
    /// the limit of the client has no room for the next module.
    /// </summary>
    private const int Budget = 3000;

    /// <summary>
    /// The instructions of a connected installation name the three tools and say that publishing is the person's
    /// decision. With those of every other module they stay within the budget of Epic, which is below what clients keep.
    /// </summary>
    [Test]
    public async Task Instructions_EveryModuleConnected_NameTheToolsAndStayWithinTheBudget()
    {
        // Arrange
        var services = new ServiceCollection();
        IReadOnlyList<ModuleRegistration> release = ModuleCatalog.Registrations(NoDatabase.Path);
        foreach (IMcpModule module in ModuleComposition.Create([.. release.Select(registration => registration.Id)], release))
        {
            IMcpModule composed = module.Id == IndexModule.ModuleId ? LocalIndexModule.Create(NoDatabase.Path, ConnectedIndex.Settings) : module;
            composed.ConfigureServices(services);
        }

        // Act
        await using ServiceProvider provider = services.BuildServiceProvider();
        string instructions = provider.GetRequiredService<IOptions<McpServerOptions>>().Value.ServerInstructions!;

        // Assert
        await Assert.That(instructions).Contains("index_fetch copies a host index to this PC");
        await Assert.That(instructions).Contains("Publishing is the person's decision: run index_publish_preview");
        await Assert.That(instructions).DoesNotContain("Nothing copies an index");
        await Assert.That(instructions.Length).IsLessThanOrEqualTo(Budget).And.IsLessThanOrEqualTo(KeptByClients);
    }
}
