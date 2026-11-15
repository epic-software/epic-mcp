using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Architecture.Tests;

/// <summary>
/// Verifies what the view-opening tools tell clients that can and cannot display an MCP App.
/// </summary>
[Trait("Requirement", "mcp-app-display")]
[Collection(PublishedPackagesCollection.Name)]
public sealed class AppDisplayTests
{
    private const string CannotDisplayWorkspace = "This client cannot display the Epic workspace view.";
    private static readonly ClientCapabilities s_apps = JsonSerializer.Deserialize<ClientCapabilities>(
        """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")!;

    /// <summary>
    /// Tells a client without MCP Apps that no view was opened, while keeping the launch data it can use.
    /// </summary>
    [Fact]
    public async Task PublishedHost_ClientWithoutApps_IsToldTheViewsCannotBeDisplayed()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("index,workspace");

        CallToolResult index = await server.Client.CallToolAsync("index_open");
        Assert.NotEqual(true, index.IsError);
        Assert.False(index.StructuredContent!.Value.GetProperty("opened").GetBoolean());
        Assert.Equal(new[] { "opened" }, index.StructuredContent.Value.EnumerateObject().Select(property => property.Name));
        Assert.StartsWith("This client cannot display the Epic Index app.", Text(index), StringComparison.Ordinal);
        Assert.Contains("./epic.ps1 index", Text(index), StringComparison.Ordinal);

        CallToolResult first = await server.Client.CallToolAsync("workspace_open");
        Assert.NotEqual(true, first.IsError);
        Assert.StartsWith("No workspace is registered yet. " + CannotDisplayWorkspace, Text(first), StringComparison.Ordinal);
        Assert.Equal("setup", first.StructuredContent!.Value.GetProperty("mode").GetString());

        CallToolResult draft = await server.Client.CallToolAsync("create_workspace");
        Assert.NotEqual(true, draft.IsError);
        Assert.StartsWith("Workspace setup continues in the Epic workspace view. " + CannotDisplayWorkspace, Text(draft), StringComparison.Ordinal);

        CallToolResult launched = await server.Client.CallToolAsync("workspace_launch", new Dictionary<string, object?>
        {
            ["draftId"] = draft.StructuredContent!.Value.GetProperty("draftId").GetGuid(),
            ["name"] = "Team",
            ["repositories"] = Array.Empty<object>()
        });
        Assert.False(launched.IsError == true, launched.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text);
        Guid workspace = launched.StructuredContent!.Value.GetProperty("id").GetGuid();

        CallToolResult selected = await server.Client.CallToolAsync("workspace_open",
            new Dictionary<string, object?> { ["workspaceId"] = workspace });
        Assert.False(selected.IsError == true, selected.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text);
        Assert.StartsWith("Selected workspace: Team. " + CannotDisplayWorkspace, Text(selected), StringComparison.Ordinal);
        Assert.Contains("./epic.ps1 workspace", Text(selected), StringComparison.Ordinal);
        Assert.Equal(workspace, selected.StructuredContent!.Value.GetProperty("workspace").GetProperty("id").GetGuid());
    }

    /// <summary>
    /// Leaves the results for a client that advertised MCP Apps exactly as its views expect them.
    /// </summary>
    [Fact]
    public async Task PublishedHost_ClientWithApps_ReceivesTheViewResultsUnchanged()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("index,workspace", capabilities: s_apps);

        CallToolResult index = await server.Client.CallToolAsync("index_open");
        Assert.True(index.StructuredContent!.Value.GetProperty("opened").GetBoolean());
        Assert.Equal("{\"opened\":true}", Text(index));

        Assert.Equal("Open the Epic view to create your first workspace.", Text(await server.Client.CallToolAsync("workspace_open")));
        Assert.Equal("Name the workspace and choose its repository folders in the Epic view.",
            Text(await server.Client.CallToolAsync("create_workspace")));
    }

    private static string Text(CallToolResult result) => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
}
