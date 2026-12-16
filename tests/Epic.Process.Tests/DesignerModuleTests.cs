using System.Text.Json;
using Epic.Designer.Contracts;
using Epic.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

/// <summary>
/// Verifies that the published host can select and use Designer beside Index.
/// </summary>
[ParallelGroup("Published hosts")]
public sealed class DesignerModuleTests
{
    private static string Sut => ServerProcess.PublishRoot;

    /// <summary>
    /// Exercises the declared tools and prompts through the published MCP transport and workspace authorization.
    /// </summary>
    [Test]
    [EpicRequirement("designer-module-composition")]
    public async Task Designer_SelectedWithIndex_UsesItsOwnToolsAndAuthorization()
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("designer,index", Sut, seedCatalog: true,
            extra: new() { ["MCP_ALLOWED_ACTIONS"] = "designer.read,designer.write,workspace.read" });

        // Act
        CallToolResult launch = await server.Client.CallToolAsync("epic_open", new Dictionary<string, object?> { ["module"] = "designer" });

        // Assert
        await Assert.That(launch.IsError == true).IsFalse();
        JsonElement entry = launch.StructuredContent!.Value;
        await Assert.That(entry.GetProperty("module").GetString()).IsEqualTo("designer");
        await Assert.That(entry.GetProperty("enabledModules").EnumerateArray().Select(id => id.GetString()!)).IsEquivalentTo(new[] { "designer", "index" }, CollectionOrdering.Matching);

        IList<McpClientTool> tools = await server.Client.ListToolsAsync();
        await Assert.That(tools).Contains(tool => tool.Name == "index_catalog");
        await Assert.That(tools).Contains(tool => tool.Name == "designer_implementation_update_record");
        await Assert.That(tools).Contains(tool => tool.Name == "designer_scenario_trace");
        await Assert.That(tools).Contains(tool => tool.Name == "designer_scenario_work_item_list");
        await Assert.That(tools).Contains(tool => tool.Name == "designer_scenario_reorder");
        IList<McpClientPrompt> prompts = await server.Client.ListPromptsAsync();
        await Assert.That(prompts.Select(prompt => prompt.Name).Where(name => name.StartsWith("designer_", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
            .IsEquivalentTo(new[] { "designer_author_scenario", "designer_record_implementation_evidence" }, CollectionOrdering.Matching);
        await Assert.That(server.Client.ServerInstructions).Contains("designer_implementation_update_record");
        CallToolResult deniedWorkItem = await server.Client.CallToolAsync("designer_requirement_work_item_link", new Dictionary<string, object?>
        {
            ["workspaceId"] = CatalogSeed.Workspace,
            ["requirementId"] = "REQ-01",
            ["providerConnectionId"] = Guid.NewGuid(),
            ["locator"] = "42"
        });
        await Assert.That(deniedWorkItem.IsError).IsTrue();
        await Assert.That(((await Assert.That(deniedWorkItem.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo("Designer access is not authorized.");

        var input = new { name = "Orders", purpose = "Accept orders", reviewStatus = "Draft" };
        var scope = new Dictionary<string, object?> { ["workspaceId"] = CatalogSeed.Workspace };
        CallToolResult definitions = await server.Client.CallToolAsync("designer_domain_list", scope);
        await Assert.That(definitions.IsError == true).IsFalse();
        await Assert.That(definitions.StructuredContent!.Value.GetProperty("domains").EnumerateArray()).IsEmpty();

        CallToolResult deniedDefinition = await server.Client.CallToolAsync("designer_domain_save", new Dictionary<string, object?>
        {
            ["workspaceId"] = CatalogSeed.Workspace,
            ["input"] = input
        });
        await Assert.That(deniedDefinition.IsError).IsTrue();
        await Assert.That(((await Assert.That(deniedDefinition.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo("Designer access is not authorized.");
        const string domain = "unavailable";
        CallToolResult deniedReorder = await server.Client.CallToolAsync("designer_scenario_reorder", new Dictionary<string, object?>
        {
            ["request"] = new ReorderScenarios(CatalogSeed.Workspace, domain, "Quotes", [new("accept", 0)])
        });
        await Assert.That(deniedReorder.IsError).IsTrue();
        await Assert.That(((await Assert.That(deniedReorder.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo("Designer access is not authorized.");

        CallToolResult denied = await server.Client.CallToolAsync("designer_flow_save", new Dictionary<string, object?>
        {
            ["request"] = new { workspaceId = CatalogSeed.Workspace, domainId = domain, id = Guid.NewGuid(), name = "Orders" }
        });
        await Assert.That(denied.IsError).IsTrue();
        await Assert.That(((await Assert.That(denied.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo("Designer access is not authorized.");

        await using ServerProcess disabled = await ServerProcess.StartAsync("index", Sut);
        await Assert.That(await disabled.Client.ListToolsAsync()).DoesNotContain(tool => tool.Name.StartsWith("designer_", StringComparison.Ordinal));
        // A host without prompts does not offer prompts/list at all.
        IList<McpClientPrompt> disabledPrompts = disabled.Client.ServerCapabilities.Prompts is null ? [] : await disabled.Client.ListPromptsAsync();
        await Assert.That(disabledPrompts).DoesNotContain(prompt => prompt.Name.StartsWith("designer_", StringComparison.Ordinal));
    }

}
