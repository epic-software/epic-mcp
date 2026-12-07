using Epic.Mcp;
using Epic.Modules.WorkspaceCatalog;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;

namespace Epic.UnitTests;

/// <summary>
/// Verifies that every module adds its own paragraph to the server instructions, in the order the host configures them.
/// </summary>
[Property("Requirement", "mcp-server-instructions")]
public sealed class ServerInstructionsTests
{
    private static string? Sut(Action<IServiceCollection> configure)
    {
        var services = new ServiceCollection();
        configure(services);
        using ServiceProvider provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<McpServerOptions>>().Value.ServerInstructions;
    }

    /// <summary>
    /// Paragraphs follow the order in which the modules were configured, one blank line apart.
    /// </summary>
    [Test]
    public async Task AddServerInstructions_SeveralModules_ComposesTheirParagraphsInConfigurationOrder()
    {
        // Arrange
        string[] paragraphs = ["Workspace guidance.", "Reviews guidance.", "Index guidance."];

        // Act
        string? actual = Sut(services =>
        {
            foreach (string paragraph in paragraphs)
            {
                services.AddServerInstructions(paragraph);
            }
        });

        // Assert
        await Assert.That(actual).IsEqualTo("Workspace guidance.\n\nReviews guidance.\n\nIndex guidance.");
    }

    /// <summary>
    /// Instructions the host set before the modules stay first.
    /// </summary>
    [Test]
    public async Task AddServerInstructions_InstructionsAlreadySet_AppendsAfterThem()
    {
        // Arrange
        const string host = "Host guidance.";

        // Act
        string? actual = Sut(services =>
        {
            services.Configure<McpServerOptions>(options => options.ServerInstructions = host);
            services.AddServerInstructions("  Module guidance.\n");
        });

        // Assert
        await Assert.That(actual).IsEqualTo("Host guidance.\n\nModule guidance.");
    }

    /// <summary>
    /// A selection without contributions sends no instructions.
    /// </summary>
    [Test]
    public async Task AddServerInstructions_NoContribution_LeavesTheInstructionsUnset()
    {
        // Arrange

        // Act
        string? actual = Sut(services => services.AddOptions<McpServerOptions>());

        // Assert
        await Assert.That(actual).IsNull();
    }

    /// <summary>
    /// A blank paragraph says nothing, so it is refused when the module registers it.
    /// </summary>
    /// <param name="paragraph">A paragraph without text.</param>
    [Test]
    [Arguments("")]
    [Arguments(" \n")]
    public async Task AddServerInstructions_BlankParagraph_IsRefused(string paragraph)
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        Func<IServiceCollection> act = () => services.AddServerInstructions(paragraph);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
    }

    /// <summary>
    /// The catalog module tells a model where the identifiers other tools ask for come from, after the modules before it.
    /// </summary>
    [Test]
    public async Task ConfigureServices_WorkspaceCatalogAfterAnotherModule_AppendsItsOwnParagraph()
    {
        // Arrange
        var module = new WorkspaceCatalogModule();

        // Act
        string? actual = Sut(services =>
        {
            services.AddServerInstructions("Earlier module guidance.");
            module.ConfigureServices(services);
        });

        // Assert
        await Assert.That(actual).IsEqualTo("Earlier module guidance.\n\nTo find a workspace ID, a repository ID or a repository short key " +
            "that another tool asks for, call workspace_catalog. Never invent an ID.");
    }
}
