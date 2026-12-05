using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

[ParallelGroup("Published hosts")]
[Property("Requirement", "workspace-catalog-contracts")]
public sealed class WorkspaceCatalogModuleTests
{
    private static string Sut => ServerProcess.PublishRoot;

    [Test]
    public async Task Workspace_DoesNotInitializeUnselectedCatalog()
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("workspace", Sut);

        // Act
        IList<McpClientTool> tools = await server.Client.ListToolsAsync();

        // Assert
        await Assert.That(tools).DoesNotContain(tool => tool.Name == "workspace_catalog");
        JsonElement probe = await server.ProbeAsync();
        await Assert.That(probe.GetProperty("ready").GetBoolean()).IsTrue();
        await Assert.That(probe.GetProperty("initializationCounts").EnumerateObject()).HasSingleItem();
    }

    [Test]
    public async Task Catalog_DiscoversRegisteredWorkspacesAndEnforcesItsOwnReadPermission()
    {
        // Arrange
        var database = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = database };

        // Act
        Guid workspaceId;

        // Assert
        await using (ServerProcess server = await ServerProcess.StartAsync("workspace-catalog", Sut, extra: environment, capabilities: ServerProcess.AppsClient))
        {
            JsonElement draft = await Invoke(server, "workspace_create");
            workspaceId = draft.GetProperty("draftId").GetGuid();
            await Invoke(server, "workspace_launch", ("draftId", workspaceId), ("name", "Catalog only"), ("repositories", Array.Empty<object>()));
            JsonElement catalog = await Invoke(server, "workspace_catalog");
            JsonElement workspace = await Assert.That(catalog.GetProperty("workspaces").EnumerateArray()).HasSingleItem();
            await Assert.That(workspace.GetProperty("id").GetGuid()).IsEqualTo(workspaceId);
            await Assert.That(workspace.GetProperty("name").GetString()).IsEqualTo("Catalog only");
        }
        environment["MCP_ALLOWED_ACTIONS"] = "workspace.read";
        await using ServerProcess restricted = await ServerProcess.StartAsync("workspace-catalog", Sut, extra: environment);
        CallToolResult denied = await restricted.Client.CallToolAsync("workspace_catalog");
        await Assert.That(denied.IsError).IsTrue();
        await Assert.That(denied.StructuredContent).IsNull();
    }

    private static async Task<JsonElement> Invoke(ServerProcess server, string tool, params (string Name, object Value)[] arguments)
    {
        CallToolResult result = await server.Client.CallToolAsync(tool, arguments.ToDictionary(argument => argument.Name, argument => (object?)argument.Value));
        await Assert.That(result.IsError == true).IsFalse().Because(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        return result.StructuredContent!.Value;
    }
}
