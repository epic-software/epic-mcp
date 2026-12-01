using System.Text.Json;
using Epic.Testing;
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
    [InlineData("workspace,index,designer", "designer", "index", "designer", "workspace,index,designer")]
    [InlineData("workspace,index,designer", null, "designer", "designer", "workspace,index,designer")]
    [InlineData("designer", null, null, "designer", "designer")]
    [InlineData("workspace,index", "designer", "index", "index", "workspace,index")]
    [InlineData("workspace-catalog", "index", "index", null, "")]
    [InlineData("", null, null, null, "")]
    [InlineData(null, null, null, "workspace", "workspace")]
    [EpicRequirement("designer-module-selection")]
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
        if (expectedModule == "designer")
        {
            Assert.Equal("Epic Designer is open.", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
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

    [Fact]
    [EpicRequirement("designer-tool-only-launcher")]
    public async Task OpenEpic_ToolOnlyDesignerAdvertisesItsBrowserLauncher()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("designer", capabilities: new ClientCapabilities());

        CallToolResult result = await server.Client.CallToolAsync("epic_open",
            new Dictionary<string, object?> { ["module"] = "designer" });

        Assert.False(result.IsError == true);
        Assert.Contains("./epic.ps1 designer", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenEpic_WhenDefaultWorkspaceIsDenied_ReturnsSwitcherAndIndexRemainsUsable()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("workspace,index", capabilities: s_apps,
            extra: new() { ["MCP_ALLOWED_ACTIONS"] = "index.read" });

        CallToolResult result = await server.Client.CallToolAsync("epic_open");

        Assert.False(result.IsError == true);
        JsonElement entry = result.StructuredContent!.Value;
        Assert.Equal(new[] { "workspace", "index" }, entry.GetProperty("enabledModules").EnumerateArray().Select(id => id.GetString()));
        Assert.Equal("workspace", entry.GetProperty("module").GetString());
        Assert.Equal("Workspace access is not authorized.", entry.GetProperty("workspaceError").GetString());
        Assert.False(entry.TryGetProperty("workspaceEntry", out _));
        Assert.False((await server.Client.CallToolAsync("index_catalog")).IsError == true);
        Assert.True((await server.Client.CallToolAsync("workspace_open")).IsError == true);
        Assert.True((await server.Client.CallToolAsync("epic_open", new Dictionary<string, object?> { ["module"] = "workspace" })).IsError == true);
    }
}
