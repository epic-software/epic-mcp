using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Architecture.Tests;

[Collection(PublishedPackagesCollection.Name)]
[Trait("Requirement", "ddd-module")]
public sealed class DomainDrivenDesignTests
{
    [Fact]
    public async Task Definitions_EditAndRestartWithoutReviewsOrCatalogAndRejectStaleVersions()
    {
        var database = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = database };
        string contextId;
        await using (ServerProcess server = await ServerProcess.StartAsync("domain-driven-design", extra: environment))
        {
            IList<McpClientTool> tools = await server.Client.ListToolsAsync();
            Assert.DoesNotContain(tools, tool => tool.Name is "workspace_catalog" or "reviews_catalog" or "workspace_model_get");
            JsonElement entry = await Invoke(server, "workspace_open");
            Assert.True(entry.GetProperty("domainDrivenDesignAvailable").GetBoolean());
            JsonElement created = await Invoke(server, "domain_driven_design_context_create", ("input", new
            { name = "Payments", purpose = "Settle orders", reviewStatus = "Draft", expectedVersion = 0 }));
            contextId = created.GetProperty("id").GetString()!;
            JsonElement updated = await Invoke(server, "domain_driven_design_context_update", ("id", contextId), ("input", new
            { name = "Settlement", purpose = "Settle orders", reviewStatus = "Draft", expectedVersion = 0 }));
            Assert.Equal(1, updated.GetProperty("version").GetInt64());
            CallToolResult stale = await server.Client.CallToolAsync("domain_driven_design_context_update", new Dictionary<string, object?>
            {
                ["id"] = contextId,
                ["input"] = new { name = "Stale", purpose = "Settle orders", reviewStatus = "Draft", expectedVersion = 0 }
            });
            Assert.True(stale.IsError);
        }
        await using (ServerProcess workspace = await ServerProcess.StartAsync("workspace", extra: environment))
        {
            JsonElement entry = await Invoke(workspace, "workspace_open");
            Assert.False(entry.GetProperty("domainDrivenDesignAvailable").GetBoolean());
            Assert.DoesNotContain(await workspace.Client.ListToolsAsync(), tool => tool.Name.StartsWith("domain_driven_design_", StringComparison.Ordinal));
        }
        await using ServerProcess reopened = await ServerProcess.StartAsync("domain-driven-design", extra: environment);
        JsonElement model = await Invoke(reopened, "domain_driven_design_model_get");
        JsonElement retained = Assert.Single(model.GetProperty("boundedContexts").EnumerateArray(), context => context.GetProperty("id").GetString() == contextId);
        Assert.Equal("Settlement", retained.GetProperty("name").GetString());
        Assert.Equal(1, retained.GetProperty("version").GetInt64());
    }

    [Fact]
    public async Task Workspace_DoesNotInitializeUnselectedCatalogOrDomainFeatures()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("workspace");
        IList<McpClientTool> tools = await server.Client.ListToolsAsync();
        Assert.DoesNotContain(tools, tool => tool.Name == "workspace_catalog" || tool.Name.StartsWith("domain_driven_design_", StringComparison.Ordinal));
        JsonElement entry = await Invoke(server, "workspace_open");
        Assert.False(entry.GetProperty("domainDrivenDesignAvailable").GetBoolean());
        JsonElement probe = await server.ProbeAsync();
        Assert.True(probe.GetProperty("ready").GetBoolean());
        Assert.Single(probe.GetProperty("initializationCounts").EnumerateObject());
    }

    [Fact]
    public async Task Catalog_DiscoversRegisteredWorkspacesWithoutDomainAndEnforcesItsOwnReadPermission()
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
            Assert.DoesNotContain(await server.Client.ListToolsAsync(), tool => tool.Name.StartsWith("domain_driven_design_", StringComparison.Ordinal));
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
