using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Process.Tests;

[Trait("Requirement", "open-epic")]
[Collection(PreparedPackagesCollection.Name)]
public sealed class EpicAppTests
{
    private static readonly ClientCapabilities s_apps = JsonSerializer.Deserialize<ClientCapabilities>(
        """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")!;

    [Theory]
    [InlineData("index", "workspace", "workspace", "index", "index")]
    [InlineData("workspace,index", null, null, "workspace", "workspace,index")]
    [InlineData("workspace,index", "index", "workspace", "index", "workspace,index")]
    [InlineData("workspace,index", "reviews", "index", "index", "workspace,index")]
    [InlineData("index,workspace", "reviews", "reviews", "index", "index,workspace")]
    [InlineData("reviews,index,workspace-catalog", null, null, "workspace", "workspace,index")]
    [InlineData("workspace-catalog", "index", "index", null, "")]
    [InlineData("", null, null, null, "")]
    [InlineData(null, null, null, "workspace", "workspace")]
    public async Task OpenEpic_UsesVisibleModulesAndAdvertisesOneThreadLauncher(
        string? selection, string? requested, string? defaultModule, string? expectedModule, string enabled)
    {
        await using ServerProcess server = await ServerProcess.StartAsync(selection, capabilities: s_apps,
            extra: new() { ["MCP_DEFAULT_MODULE"] = defaultModule });
        IList<McpClientTool> tools = await server.Client.ListToolsAsync();
        McpClientTool launcher = Assert.Single(tools, tool => tool.ProtocolTool.Meta?["openai/ui"]?["entrypoints"] is not null);
        Assert.Equal("epic_open", launcher.Name);
        Assert.Equal("Open Epic", launcher.ProtocolTool.Title);

        CallToolResult result = await server.Client.CallToolAsync(launcher.Name,
            requested is null ? null : new Dictionary<string, object?> { ["module"] = requested });
        Assert.False(result.IsError == true);
        JsonElement entry = result.StructuredContent!.Value;
        Assert.Equal(enabled.Split(',', StringSplitOptions.RemoveEmptyEntries),
            entry.GetProperty("enabledModules").EnumerateArray().Select(id => id.GetString()));
        Assert.Equal(expectedModule, entry.TryGetProperty("module", out JsonElement module) ? module.GetString() : null);

        if (expectedModule == "workspace")
        {
            Assert.Equal("setup", entry.GetProperty("workspaceEntry").GetProperty("mode").GetString());
        }
        else
        {
            Assert.False(entry.TryGetProperty("workspaceEntry", out _));
        }
        if (expectedModule is null)
        {
            Assert.Contains("Set MCP_MODULES", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, StringComparison.Ordinal);
        }
        if (selection == "index")
        {
            JsonElement initialized = (await server.ProbeAsync()).GetProperty("initializationCounts");
            Assert.Equal(1, initialized.GetProperty("workspace").GetInt32());
            Assert.Equal(1, initialized.GetProperty("index").GetInt32());
        }
    }
}
