using System.Text.Json;
using Epic.Designer.Contracts;
using Epic.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Process.Tests;

/// <summary>
/// Verifies that the published host can select and use Designer beside Index.
/// </summary>
[Collection(PreparedPackagesCollection.Name)]
public sealed class DesignerModuleTests
{
    /// <summary>
    /// Exercises the declared tools through the published MCP transport and workspace authorization.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-module-composition")]
    public async Task Designer_SelectedWithIndex_UsesItsOwnToolsAndAuthorization()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("designer,index", seedCatalog: true,
            extra: new() { ["MCP_ALLOWED_ACTIONS"] = "designer.read,designer.write,workspace.read" });
        CallToolResult launch = await server.Client.CallToolAsync("epic_open", new Dictionary<string, object?> { ["module"] = "designer" });
        Assert.False(launch.IsError == true);
        JsonElement entry = launch.StructuredContent!.Value;
        Assert.Equal("designer", entry.GetProperty("module").GetString());
        Assert.Equal(new[] { "designer", "index" }, entry.GetProperty("enabledModules").EnumerateArray().Select(id => id.GetString()));

        IList<McpClientTool> tools = await server.Client.ListToolsAsync();
        Assert.Contains(tools, tool => tool.Name == "index_catalog");
        Assert.Contains(tools, tool => tool.Name == "designer_implementation_update_record");
        Assert.Contains(tools, tool => tool.Name == "designer_scenario_trace");
        Assert.Contains(tools, tool => tool.Name == "designer_scenario_work_item_list");
        Assert.Contains(tools, tool => tool.Name == "designer_scenario_reorder");
        CallToolResult deniedWorkItem = await server.Client.CallToolAsync("designer_requirement_work_item_link", new Dictionary<string, object?>
        {
            ["workspaceId"] = CatalogSeed.Workspace,
            ["requirementId"] = "REQ-01",
            ["providerConnectionId"] = Guid.NewGuid(),
            ["locator"] = "42"
        });
        Assert.True(deniedWorkItem.IsError);
        Assert.Equal("Designer access is not authorized.", Assert.IsType<TextContentBlock>(Assert.Single(deniedWorkItem.Content)).Text);

        var input = new { name = "Orders", purpose = "Accept orders", reviewStatus = "Draft" };
        var scope = new Dictionary<string, object?> { ["workspaceId"] = CatalogSeed.Workspace };
        CallToolResult definitions = await server.Client.CallToolAsync("designer_domain_list", scope);
        Assert.False(definitions.IsError == true);
        Assert.Empty(definitions.StructuredContent!.Value.GetProperty("domains").EnumerateArray());

        CallToolResult deniedDefinition = await server.Client.CallToolAsync("designer_domain_save", new Dictionary<string, object?>
        {
            ["workspaceId"] = CatalogSeed.Workspace,
            ["input"] = input
        });
        Assert.True(deniedDefinition.IsError);
        Assert.Equal("Designer access is not authorized.", Assert.IsType<TextContentBlock>(Assert.Single(deniedDefinition.Content)).Text);
        const string domain = "unavailable";
        CallToolResult deniedReorder = await server.Client.CallToolAsync("designer_scenario_reorder", new Dictionary<string, object?>
        {
            ["request"] = new ReorderScenarios(CatalogSeed.Workspace, domain, "Quotes", [new("accept", 0)])
        });
        Assert.True(deniedReorder.IsError);
        Assert.Equal("Designer access is not authorized.", Assert.IsType<TextContentBlock>(Assert.Single(deniedReorder.Content)).Text);

        CallToolResult denied = await server.Client.CallToolAsync("designer_flow_save", new Dictionary<string, object?>
        {
            ["request"] = new { workspaceId = CatalogSeed.Workspace, domainId = domain, id = Guid.NewGuid(), name = "Orders" }
        });
        Assert.True(denied.IsError);
        Assert.Equal("Designer access is not authorized.", Assert.IsType<TextContentBlock>(Assert.Single(denied.Content)).Text);

        await using ServerProcess disabled = await ServerProcess.StartAsync("index");
        Assert.DoesNotContain(await disabled.Client.ListToolsAsync(), tool => tool.Name.StartsWith("designer_", StringComparison.Ordinal));
    }

    /// <summary>
    /// Exercises a committed scenario, flow, and linked requirement through the published MCP tools.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-process-workflow")]
    public async Task Designer_ScopedToolsCreateAndReadARequirementTrace()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("designer,index", seedCatalog: true,
            extra: new() { ["MCP_ALLOWED_ACTIONS"] = "designer.read,designer.write,workspace.read,workspace.write" });
        CallToolResult saved = await server.Client.CallToolAsync("designer_domain_save", new Dictionary<string, object?>
        {
            ["workspaceId"] = CatalogSeed.Workspace,
            ["input"] = new DomainInput("Orders", "Accept orders", null, null, null, "Draft")
        });
        Assert.False(saved.IsError == true);
        string domain = saved.StructuredContent!.Value.GetProperty("id").GetString()!;
        Guid workspace = CatalogSeed.Workspace;
        Assert.Equal(workspace, saved.StructuredContent.Value.GetProperty("workspaceId").GetGuid());
        CallToolResult workspaces = await server.Client.CallToolAsync("designer_workspace_list");
        Assert.Contains(workspaces.StructuredContent!.Value.GetProperty("workspaces").EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == workspace);
        CallToolResult definitions = await server.Client.CallToolAsync("designer_domain_list",
            new Dictionary<string, object?> { ["workspaceId"] = workspace });
        JsonElement definition = Assert.Single(definitions.StructuredContent!.Value.GetProperty("domains").EnumerateArray());
        Assert.Equal(domain, definition.GetProperty("id").GetString());
        var flow = Guid.NewGuid();
        var step = Guid.NewGuid();

        var narrative = new ScenarioNarrative("Accept orders", new([], []), new("Sales", "Order arrives", [], []),
            [], [], [], "Order dossier", new("Opportunity creation", "Intake", 0, 0, IsGroupOverview: true),
            "flowchart TD\n    Check{Valid?} -->|No| Stop[Stop processing]");
        await SaveAsync(server, "designer_scenario_save", new SaveScenario(workspace, domain, "accept", "Accept", narrative,
            NewProcessFlowId: flow));
        CallToolResult savedScenarios = await server.Client.CallToolAsync("designer_scenario_list", new Dictionary<string, object?>
        {
            ["workspaceId"] = workspace,
            ["domainId"] = domain
        });
        JsonElement savedScenario = Assert.Single(savedScenarios.StructuredContent!.Value.GetProperty("scenarios").EnumerateArray());
        Assert.Equal(flow, savedScenario.GetProperty("processFlowId").GetGuid());
        JsonElement placement = savedScenario.GetProperty("narrative").GetProperty("placement");
        Assert.Equal("Intake", placement.GetProperty("group").GetString());
        Assert.True(placement.GetProperty("isGroupOverview").GetBoolean());
        Assert.Equal(narrative.ProcessDiagram, savedScenario.GetProperty("narrative").GetProperty("processDiagram").GetString());
        await SaveAsync(server, "designer_scenario_save", new SaveScenario(workspace, domain, "decline", "Decline",
            narrative with { Placement = new("Opportunity creation", "Intake", 0, 1) }));
        CallToolResult ordered = await server.Client.CallToolAsync("designer_scenario_reorder", new Dictionary<string, object?>
        {
            ["request"] = new ReorderScenarios(workspace, domain, "Opportunity creation", [new("decline", 0), new("accept", 0)])
        });
        Assert.False(ordered.IsError == true);
        Assert.Equal(new[] { "decline", "accept" }, ordered.StructuredContent!.Value.GetProperty("scenarios").EnumerateArray()
            .Select(item => item.GetProperty("id").GetString()));

        await SaveAsync(server, "designer_flow_save", new SaveProcessFlow(workspace, domain, flow, "Accept", null, null,
            ExpectedVersion: 0, Steps: [new(step, "Quote", "Confirm quote", 0)]));
        JsonElement receipt = await SaveAsync(server, "designer_requirement_link",
            new LinkStepRequirement(workspace, step, "REQ-01", "Preserve quoted price."));
        Assert.Equal(step, receipt.GetProperty("stepId").GetGuid());
        Assert.Equal("REQ-01", receipt.GetProperty("requirement").GetProperty("id").GetString());
        Assert.False(receipt.TryGetProperty("latestUpdates", out _));

        CallToolResult result = await server.Client.CallToolAsync("designer_scenario_trace", new Dictionary<string, object?>
        {
            ["workspaceId"] = workspace,
            ["domainId"] = domain,
            ["scenarioId"] = "accept"
        });
        Assert.False(result.IsError == true);
        JsonElement trace = result.StructuredContent!.Value;
        Assert.False(trace.GetProperty("evidenceUnavailable").GetBoolean());
        JsonElement link = Assert.Single(trace.GetProperty("requirements").EnumerateArray());
        Assert.Equal(step, link.GetProperty("stepId").GetGuid());
        Assert.Equal("REQ-01", link.GetProperty("requirement").GetProperty("id").GetString());
        Assert.Empty(trace.GetProperty("requirementWorkItems").EnumerateObject());
        CallToolResult workItems = await server.Client.CallToolAsync("designer_scenario_work_item_list", new Dictionary<string, object?>
        {
            ["workspaceId"] = workspace,
            ["domainId"] = domain,
            ["scenarioId"] = "accept"
        });
        Assert.False(workItems.IsError == true);
        Assert.Empty(workItems.StructuredContent!.Value.GetProperty("references").EnumerateArray());
    }

    private static async Task<JsonElement> SaveAsync(ServerProcess server, string tool, object request)
    {
        CallToolResult result = await server.Client.CallToolAsync(tool, new Dictionary<string, object?> { ["request"] = request });
        Assert.False(result.IsError == true, string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        return result.StructuredContent!.Value;
    }
}
