using System.Text.Json;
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
        await using (var server = await ServerProcess.StartAsync("domain-driven-design", extra: environment))
        {
            var tools = await server.Client.ListToolsAsync();
            Assert.DoesNotContain(tools, tool => tool.Name is "workspace_catalog" or "reviews_catalog" or "workspace_model_get");
            var entry = await Invoke(server, "workspace_open");
            Assert.True(entry.GetProperty("domainDrivenDesignAvailable").GetBoolean());
            var created = await Invoke(server, "domain_driven_design_context_create", ("input", new
            { name = "Payments", purpose = "Settle orders", reviewStatus = "Draft", expectedVersion = 0 }));
            contextId = created.GetProperty("id").GetString()!;
            var updated = await Invoke(server, "domain_driven_design_context_update", ("id", contextId), ("input", new
            { name = "Settlement", purpose = "Settle orders", reviewStatus = "Draft", expectedVersion = 0 }));
            Assert.Equal(1, updated.GetProperty("version").GetInt64());
            var stale = await server.Client.CallToolAsync("domain_driven_design_context_update", new Dictionary<string, object?>
            {
                ["id"] = contextId,
                ["input"] = new { name = "Stale", purpose = "Settle orders", reviewStatus = "Draft", expectedVersion = 0 }
            });
            Assert.True(stale.IsError);
        }
        await using (var workspace = await ServerProcess.StartAsync("workspace", extra: environment))
        {
            var entry = await Invoke(workspace, "workspace_open");
            Assert.False(entry.GetProperty("domainDrivenDesignAvailable").GetBoolean());
            Assert.DoesNotContain(await workspace.Client.ListToolsAsync(), tool => tool.Name.StartsWith("domain_driven_design_", StringComparison.Ordinal));
        }
        await using var reopened = await ServerProcess.StartAsync("domain-driven-design", extra: environment);
        var model = await Invoke(reopened, "domain_driven_design_model_get");
        var retained = Assert.Single(model.GetProperty("boundedContexts").EnumerateArray(), context => context.GetProperty("id").GetString() == contextId);
        Assert.Equal("Settlement", retained.GetProperty("name").GetString());
        Assert.Equal(1, retained.GetProperty("version").GetInt64());
    }

    [Fact]
    public async Task Workspace_StartsWhenUnselectedCatalogAndDomainPackagesAreBroken()
    {
        var root = ServerProcess.CopyModules();
        File.Delete(Path.Combine(root, "domain-driven-design", "Epic.Modules.DomainDrivenDesign.dll"));
        File.Delete(Path.Combine(root, "workspace-catalog", "Epic.Modules.WorkspaceCatalog.dll"));
        await using var server = await ServerProcess.StartAsync("workspace", root);
        var tools = await server.Client.ListToolsAsync();
        Assert.DoesNotContain(tools, tool => tool.Name == "workspace_catalog" || tool.Name.StartsWith("domain_driven_design_", StringComparison.Ordinal));
        var entry = await Invoke(server, "workspace_open");
        Assert.False(entry.GetProperty("domainDrivenDesignAvailable").GetBoolean());
        Assert.True((await server.ProbeAsync()).GetProperty("ready").GetBoolean());
    }

    [Fact]
    public async Task Catalog_DiscoversRegisteredWorkspacesWithoutDomainAndEnforcesItsOwnReadPermission()
    {
        var database = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = database };
        Guid workspaceId;
        await using (var server = await ServerProcess.StartAsync("workspace-catalog", extra: environment))
        {
            var draft = await Invoke(server, "create_workspace");
            workspaceId = draft.GetProperty("draftId").GetGuid();
            await Invoke(server, "workspace_launch", ("draftId", workspaceId), ("name", "Catalog only"), ("repositories", Array.Empty<object>()));
            var catalog = await Invoke(server, "workspace_catalog");
            var workspace = Assert.Single(catalog.GetProperty("workspaces").EnumerateArray());
            Assert.Equal(workspaceId, workspace.GetProperty("id").GetGuid());
            Assert.Equal("Catalog only", workspace.GetProperty("name").GetString());
            Assert.DoesNotContain(await server.Client.ListToolsAsync(), tool => tool.Name.StartsWith("domain_driven_design_", StringComparison.Ordinal));
        }
        environment["MCP_ALLOWED_ACTIONS"] = "workspace.read";
        await using var restricted = await ServerProcess.StartAsync("workspace-catalog", extra: environment);
        var denied = await restricted.Client.CallToolAsync("workspace_catalog");
        Assert.True(denied.IsError);
        Assert.Null(denied.StructuredContent);
    }

    private static async Task<JsonElement> Invoke(ServerProcess server, string tool, params (string Name, object Value)[] arguments)
    {
        var result = await server.Client.CallToolAsync(tool, arguments.ToDictionary(argument => argument.Name, argument => (object?)argument.Value));
        Assert.False(result.IsError == true, string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        return result.StructuredContent!.Value;
    }
}
