using Epic.Infra.Hosted.Addressing;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Mcp.Hosting;
using Epic.Modules.Designer;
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
    /// decision. Every module is composed with the settings of the host, as the program composes a connected
    /// installation, so each adds what it says when connected. With those of every other module they stay within the
    /// budget of Epic, which is below what clients keep.
    /// </summary>
    [Test]
    [EpicRequirement("designer-connected-storage")]
    public async Task Instructions_EveryModuleConnected_NameTheToolsAndStayWithinTheBudget()
    {
        // Arrange
        string instructions = await InstructionsAsync(ConnectedIndex.Settings);

        // Assert
        await Assert.That(instructions).Contains("index_fetch copies a host index to this PC");
        await Assert.That(instructions).Contains("Publishing is the person's decision: run index_publish_preview");
        await Assert.That(instructions).Contains(DesignerModule.ConnectedStorages);
        await Assert.That(instructions).DoesNotContain("Nothing copies an index");
        await Assert.That(instructions.Length).IsLessThanOrEqualTo(Budget).And.IsLessThanOrEqualTo(KeptByClients);
    }

    /// <summary>
    /// The instructions of a standalone installation, every module composed as the program composes it, stay within
    /// the budget of Epic.
    /// </summary>
    [Test]
    [EpicRequirement("designer-connected-storage")]
    public async Task Instructions_EveryModuleStandalone_StayWithinTheBudget()
    {
        // Act
        string instructions = await InstructionsAsync(null);

        // Assert
        await Assert.That(instructions.Length).IsLessThanOrEqualTo(Budget);
    }

    // Composes every module of the release, with every view enabled, as the program does for the settings of a host.
    private static async Task<string> InstructionsAsync(HostSettings? hosted)
    {
        var services = new ServiceCollection();
        IReadOnlyList<ModuleRegistration> release = ModuleCatalog.ForApp(s_views, null, NoDatabase.Path, hosted);
        foreach (IMcpModule module in ModuleComposition.Create([.. release.Select(registration => registration.Id)], release))
        {
            module.ConfigureServices(services);
        }

        await using ServiceProvider provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<McpServerOptions>>().Value.ServerInstructions!;
    }

    private static readonly string[] s_views = ["workspace", "index", "designer", "backlog", "reviews"];
}
