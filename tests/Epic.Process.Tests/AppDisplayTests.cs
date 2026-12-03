using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

/// <summary>
/// Verifies what the view-opening tools tell clients that can and cannot display an MCP App.
/// </summary>
[Property("Requirement", "mcp-app-display")]
[ParallelGroup("Published hosts")]
public sealed class AppDisplayTests
{
    private static Task<ServerProcess> Sut => ServerProcess.StartAsync("designer");

    [Test]
    [Epic.Testing.EpicRequirement("designer-tool-only-launcher")]
    public async Task OpenEpic_ToolOnlyClient_ReceivesTheDesignerLauncher(CancellationToken cancellationToken)
    {
        // Arrange
        await using ServerProcess server = await Sut;
        var arguments = new Dictionary<string, object?> { ["module"] = "designer" };

        // Act
        CallToolResult result = await server.Client.CallToolAsync("epic_open", arguments, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(result.Content.OfType<TextContentBlock>().Select(block => block.Text))
            .Contains(text => text.Contains("./epic.ps1 designer", StringComparison.Ordinal));
    }
}
