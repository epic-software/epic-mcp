using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Architecture.Tests;

[Collection(PublishedPackagesCollection.Name)]
[Trait("Requirement", "workspace-catalog-contracts")]
public sealed class WorkspaceCatalogModuleTests
{
    [Fact]
    public async Task Workspace_DoesNotInitializeUnselectedCatalog()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("workspace");
        IList<McpClientTool> tools = await server.Client.ListToolsAsync();
        Assert.DoesNotContain(tools, tool => tool.Name == "workspace_catalog");
        JsonElement probe = await server.ProbeAsync();
        Assert.True(probe.GetProperty("ready").GetBoolean());
        Assert.Single(probe.GetProperty("initializationCounts").EnumerateObject());
    }

    [Fact]
    public async Task Catalog_DiscoversRegisteredWorkspacesAndEnforcesItsOwnReadPermission()
    {
        var database = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = database };
        Guid workspaceId;
        await using (ServerProcess server = await ServerProcess.StartAsync("workspace-catalog", extra: environment))
        {
            JsonElement draft = await Invoke(server, "create_workspace");
            workspaceId = draft.GetProperty("draftId").GetGuid();
            await Invoke(server, "workspace_launch", ("draftId", workspaceId), ("name", "Catalog only"), ("repositories", Array.Empty<object>()));
            JsonElement catalog = await Invoke(server, "workspace_catalog");
            JsonElement workspace = Assert.Single(catalog.GetProperty("workspaces").EnumerateArray());
            Assert.Equal(workspaceId, workspace.GetProperty("id").GetGuid());
            Assert.Equal("Catalog only", workspace.GetProperty("name").GetString());
        }
        environment["MCP_ALLOWED_ACTIONS"] = "workspace.read";
        await using ServerProcess restricted = await ServerProcess.StartAsync("workspace-catalog", extra: environment);
        CallToolResult denied = await restricted.Client.CallToolAsync("workspace_catalog");
        Assert.True(denied.IsError);
        Assert.Null(denied.StructuredContent);
    }

    private static async Task<JsonElement> Invoke(ServerProcess server, string tool, params (string Name, object Value)[] arguments)
    {
        CallToolResult result = await server.Client.CallToolAsync(tool, arguments.ToDictionary(argument => argument.Name, argument => (object?)argument.Value));
        Assert.False(result.IsError == true, string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        return result.StructuredContent!.Value;
    }
}
