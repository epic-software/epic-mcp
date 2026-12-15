using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

/// <summary>
/// Verifies on a published host what the launch of the Index view carries for a client that displays the app.
/// </summary>
[ParallelGroup("Published hosts")]
public sealed class IndexLaunchTests
{
    private static readonly ClientCapabilities s_apps = JsonSerializer.Deserialize<ClientCapabilities>(
        """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")!;

    private static Task<ServerProcess> Sut => ServerProcess.StartAsync("index,workspace", capabilities: s_apps);

    /// <summary>
    /// A host that enables the Workspace and Index modules gives the launch of the Index view the first read of that
    /// view from the Index module: the catalog, read without a failure, with the arguments of a standalone installation.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task OpenEpic_IndexViewForAClientWithApps_CarriesTheCatalogOfTheIndexModule(CancellationToken cancellationToken)
    {
        // Arrange
        await using ServerProcess server = await Sut;
        var arguments = new Dictionary<string, object?> { ["module"] = "index" };

        // Act
        CallToolResult result = await server.Client.CallToolAsync("epic_open", arguments, cancellationToken: cancellationToken);

        // Assert
        JsonNode? first = result.Meta?["epic/launchAnswers"]?["answers"]?[0];
        await Assert.That($"{first?["tool"]} {first?["arguments"]?.ToJsonString()} failed:{first?["result"]?["isError"] is not null}")
            .IsEqualTo("index_catalog {} failed:False");
    }
}
