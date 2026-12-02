using System.Text.Json;
using Epic.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Process.Tests;

[Trait("Requirement", "workspace-context-links")]
[Collection(PreparedPackagesCollection.Name)]
public sealed class WorkspaceContextTests
{
    [Fact]
    public async Task PublishedWorkspace_ResolvesProjectDefaultsAndThreadExceptionsAcrossRestart()
    {
        var database = Path.Combine(PreparedPackages.WorkRoot, $"workspace-context-{Guid.NewGuid():N}.db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = database };
        Guid first;
        Guid second;
        await using (ServerProcess server = await ServerProcess.StartAsync("workspace", extra: environment))
        {
            first = await Create(server, "First");
            second = await Create(server, "Second");
            IList<McpClientTool> tools = await server.Client.ListToolsAsync();
            foreach (var name in new[] { "workspace_context_resolve", "workspace_context_link", "workspace_context_unlink" })
            {
                McpClientTool tool = Assert.Single(tools, tool => tool.Name == name);
                Assert.Equal(new[] { "model", "app" }, tool.ProtocolTool.Meta!["ui"]!["visibility"]!.AsArray().Select(value => value!.GetValue<string>()));
                Assert.Null(tool.ProtocolTool.Meta!["ui"]!["resourceUri"]);
            }
            await Link(server, first, "anchor", "thread");
            AssertOpened(await Open(server, "new"), first, "project");
            await Link(server, second, "exception", "thread");
            AssertOpened(await Open(server, "exception"), second, "thread");
            AssertOpened(await Open(server, "ordinary"), first, "project");
            await Link(server, second, "ordinary", "project");
            AssertOpened(await Open(server, "ordinary"), second, "project");
            AssertOpened(await Open(server, "anchor"), first, "thread");
            await Call(server, "workspace_context_unlink", new() { ["scope"] = "thread", ["context"] = Context("exception") });
            AssertOpened(await Open(server, "exception"), second, "project");
            await Link(server, first, "ordinary", "project");
            JsonElement explicitOpen = await Call(server, "workspace_open", new() { ["workspaceId"] = second, ["context"] = Context("ordinary") });
            AssertOpened(explicitOpen, second, "explicit");
            AssertOpened(await Open(server, "ordinary"), first, "project");
            JsonElement setup = await Call(server, "create_workspace", new() { ["context"] = Context("ordinary") });
            Assert.Equal("setup", setup.GetProperty("mode").GetString());
            Assert.Equal("ordinary", setup.GetProperty("context").GetProperty("threadId").GetString());
        }
        await using ServerProcess reopened = await ServerProcess.StartAsync("workspace", extra: environment);
        AssertOpened(await Open(reopened, "new-after-restart"), first, "project");
        AssertOpened(await Open(reopened, "anchor"), first, "thread");
        JsonElement unlinked = await Call(reopened, "workspace_open", new());
        Assert.Equal(JsonValueKind.Null, unlinked.GetProperty("workspace").ValueKind);
    }

    [Fact]
    public async Task PublishedWorkspace_AcceptsPortableMetadataAndKeepsOpenAiAccountsSeparate()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("workspace");
        Guid first = await Create(server, "First");
        await Create(server, "Second");
        System.Text.Json.Nodes.JsonObject Meta(string thread) => new()
        {
            ["epic/context"] = new System.Text.Json.Nodes.JsonObject
            {
                ["authority"] = "portable/account",
                ["threadId"] = thread,
                ["projectId"] = "project"
            }
        };
        async Task<JsonElement> MetadataCall(string name, Dictionary<string, object?> args, System.Text.Json.Nodes.JsonObject meta)
        {
            CallToolResult result = await server.Client.CallToolAsync(new CallToolRequestParams
            {
                Name = name,
                Meta = meta,
                Arguments = args.ToDictionary(pair => pair.Key, pair => JsonSerializer.SerializeToElement(pair.Value))
            });
            Assert.False(result.IsError == true, result.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text);
            return result.StructuredContent!.Value;
        }
        await MetadataCall("workspace_context_link", new() { ["workspaceId"] = first }, Meta("anchor"));
        AssertOpened(await MetadataCall("workspace_open", new(), Meta("inherited")), first, "project");
        JsonElement explicitContext = await MetadataCall("workspace_open", new()
        {
            ["context"] = new { authority = "another/account", threadId = "inherited", projectId = "project" }
        }, Meta("inherited"));
        Assert.Equal(JsonValueKind.Null, explicitContext.GetProperty("workspace").ValueKind);
        System.Text.Json.Nodes.JsonObject OpenAi(string subject) => new()
        {
            ["openai/session"] = "conversation",
            ["openai/organization"] = "organization",
            ["openai/subject"] = subject
        };
        await MetadataCall("workspace_context_link", new() { ["workspaceId"] = first }, OpenAi("first-user"));
        AssertOpened(await MetadataCall("workspace_open", new(), OpenAi("first-user")), first, "thread");
        JsonElement isolated = await MetadataCall("workspace_open", new(), OpenAi("second-user"));
        Assert.Equal(JsonValueKind.Null, isolated.GetProperty("workspace").ValueKind);
        Assert.Equal(JsonValueKind.Null, isolated.GetProperty("context").GetProperty("projectId").ValueKind);
    }

    [Theory]
    [InlineData("workspace.read", "workspace_context_link")]
    [InlineData("workspace.write", "workspace_context_resolve")]
    public async Task ContextTools_RespectExistingWorkspaceCapabilities(string allowed, string tool)
    {
        await using ServerProcess server = await ServerProcess.StartAsync("workspace", extra: new() { ["MCP_ALLOWED_ACTIONS"] = allowed });
        CallToolResult result = await server.Client.CallToolAsync(tool, new Dictionary<string, object?>
        {
            ["workspaceId"] = Guid.NewGuid(),
            ["scope"] = "thread",
            ["context"] = Context("thread")
        });
        Assert.True(result.IsError);
        Assert.Equal("Workspace access is not authorized.", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Fact]
    public async Task LinkingPreference_DefaultsToAutomaticAndPersistsConfirmationWithoutChangingLinksUntilApproved()
    {
        var database = Path.Combine(PreparedPackages.WorkRoot, $"workspace-link-settings-{Guid.NewGuid():N}.db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = database };
        Guid first;
        Guid second;
        Dictionary<string, object?> Edit(object values) => new() { ["pageId"] = "workspace.context", ["values"] = values };
        await using (ServerProcess server = await ServerProcess.StartAsync("workspace", extra: environment))
        {
            first = await Create(server, "First");
            second = await Create(server, "Second");
            JsonElement pages = await Call(server, "settings_pages_list", new());
            JsonElement page = Assert.Single(pages.GetProperty("pages").EnumerateArray(), page => page.GetProperty("id").GetString() == "workspace.context");
            Assert.Equal("toggle", Assert.Single(page.GetProperty("fields").EnumerateArray(),
                field => field.GetProperty("id").GetString() == "askBeforeLinking").GetProperty("editor").GetString());
            JsonElement defaults = await Call(server, "settings_page_get", new() { ["pageId"] = "workspace.context" });
            Assert.False(defaults.GetProperty("askBeforeLinking").GetBoolean());
            Assert.False((await Link(server, first, "anchor", "thread")).GetProperty("requiresConfirmation").GetBoolean());
            AssertOpened(await Open(server, "new"), first, "project");
            await Call(server, "settings_page_save", Edit(new { askBeforeLinking = true }));
            foreach (var invalid in new object[] { new { }, new { askBeforeLinking = "true" }, new { askBeforeLinking = 1 }, new { askBeforeLinking = (bool?)null }, Array.Empty<object>() })
            {
                Assert.True((await server.Client.CallToolAsync("settings_page_save", Edit(invalid))).IsError);
            }
        }
        await using (ServerProcess server = await ServerProcess.StartAsync("workspace", extra: environment))
        {
            Assert.True((await Call(server, "settings_page_get", new() { ["pageId"] = "workspace.context" })).GetProperty("askBeforeLinking").GetBoolean());
            var unlinkedContext = new { authority = "unlinked/account", threadId = "first", projectId = "unlinked-project" };
            JsonElement initialPrompt = await Call(server, "workspace_context_link", new() { ["workspaceId"] = second, ["context"] = unlinkedContext });
            Assert.True(initialPrompt.GetProperty("requiresConfirmation").GetBoolean());
            Assert.Equal(JsonValueKind.Null, initialPrompt.GetProperty("workspaceId").ValueKind);
            JsonElement unlinkedEntry = await Call(server, "workspace_open", new() { ["context"] = unlinkedContext });
            Assert.Equal(JsonValueKind.Null, unlinkedEntry.GetProperty("workspace").ValueKind);
            Assert.Equal(JsonValueKind.Null, unlinkedEntry.GetProperty("selectionSource").ValueKind);
            JsonElement pending = await Link(server, second, "exception", "thread");
            Assert.True(pending.GetProperty("requiresConfirmation").GetBoolean());
            Assert.Equal(second, pending.GetProperty("requestedWorkspaceId").GetGuid());
            Assert.Equal(first, pending.GetProperty("workspaceId").GetGuid());
            AssertOpened(await Open(server, "exception"), first, "project");
            JsonElement pendingProject = await Link(server, second, "new", "project");
            Assert.True(pendingProject.GetProperty("requiresConfirmation").GetBoolean());
            AssertOpened(await Open(server, "new"), first, "project");
            JsonElement confirmed = await Call(server, "workspace_context_link", new()
            {
                ["workspaceId"] = second,
                ["context"] = Context("exception"),
                ["confirmed"] = true
            });
            Assert.False(confirmed.GetProperty("requiresConfirmation").GetBoolean());
            AssertOpened(await Open(server, "exception"), second, "thread");
            AssertOpened(await Open(server, "new"), first, "project");
            await Call(server, "workspace_context_link", new()
            {
                ["workspaceId"] = second,
                ["context"] = Context("new"),
                ["scope"] = "project",
                ["confirmed"] = true
            });
            AssertOpened(await Open(server, "new"), second, "project");
            AssertOpened(await Open(server, "anchor"), first, "thread");
            await Call(server, "settings_page_save", Edit(new { askBeforeLinking = false }));
            Assert.False((await Link(server, first, "automatic", "thread")).GetProperty("requiresConfirmation").GetBoolean());
            AssertOpened(await Open(server, "automatic"), first, "thread");
            AssertOpened(await Open(server, "new"), second, "project");
        }
        environment["MCP_ALLOWED_ACTIONS"] = "workspace.read";
        await using ServerProcess readOnly = await ServerProcess.StartAsync("workspace", extra: environment);
        Assert.False((await Call(readOnly, "settings_page_get", new() { ["pageId"] = "workspace.context" })).GetProperty("askBeforeLinking").GetBoolean());
        Assert.True((await readOnly.Client.CallToolAsync("settings_page_save", Edit(new { askBeforeLinking = true }))).IsError);
    }

    [Theory]
    [InlineData("workspace,index")]
    [InlineData("index")]
    public async Task OpenEpic_IndexUsesLinkedWorkspaceWhenCreatingAnIndex(string modules)
    {
        var database = Path.Combine(PreparedPackages.WorkRoot, $"index-launch-context-{Guid.NewGuid():N}.db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = database };
        Guid alpha;
        Guid zulu;
        await using (ServerProcess setup = await ServerProcess.StartAsync("workspace,index", extra: environment))
        {
            alpha = await Create(setup, "Alpha");
            zulu = await Create(setup, "Zulu");
            await Link(setup, alpha, "default", "project");
            await Link(setup, zulu, "current-chat", "thread");
        }

        await using ServerProcess server = await ServerProcess.StartAsync(modules, extra: environment);

        JsonElement opened = await Call(server, "epic_open", new()
        {
            ["module"] = "index",
            ["context"] = Context("current-chat")
        });
        JsonElement explicitOpen = await Call(server, "epic_open", new()
        {
            ["module"] = "index",
            ["context"] = Context("current-chat"),
            ["workspaceId"] = alpha
        });
        await Call(server, "index_create", new()
        {
            ["workspaceId"] = opened.GetProperty("indexWorkspaceId").GetGuid(),
            ["shortKey"] = "chat-index",
            ["title"] = "Chat index",
            ["description"] = ""
        });

        Assert.Equal("index", opened.GetProperty("module").GetString());
        Assert.Equal(alpha, explicitOpen.GetProperty("workspaceId").GetGuid());
        JsonElement catalog = await Call(server, "index_catalog", new());
        JsonElement saved = Assert.Single(catalog.GetProperty("indexes").EnumerateArray());
        Assert.Equal(zulu, saved.GetProperty("workspaceId").GetGuid());
    }

    [Fact]
    [EpicRequirement("designer-linked-workspace")]
    public async Task OpenEpic_DesignerReceivesTheLinkedWorkspace()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("designer");
        Guid workspace = await Create(server, "Design");
        await Link(server, workspace, "design-chat", "thread");

        JsonElement opened = await Call(server, "epic_open", new()
        {
            ["module"] = "designer",
            ["context"] = Context("design-chat")
        });

        Assert.Equal("designer", opened.GetProperty("module").GetString());
        Assert.Equal(workspace, opened.GetProperty("linkedWorkspaceId").GetGuid());
        Assert.False(opened.TryGetProperty("workspaceEntry", out _));
    }

    private static object Context(string thread) => new { authority = "test/account", threadId = thread, projectId = "project" };
    private static Task<JsonElement> Open(ServerProcess server, string thread) =>
        Call(server, "workspace_open", new() { ["context"] = Context(thread) });
    private static Task<JsonElement> Link(ServerProcess server, Guid workspace, string thread, string scope) =>
        Call(server, "workspace_context_link", new() { ["workspaceId"] = workspace, ["context"] = Context(thread), ["scope"] = scope });
    private static async Task<Guid> Create(ServerProcess server, string name)
    {
        JsonElement draft = await Call(server, "create_workspace", new());
        JsonElement workspace = await Call(server, "workspace_launch", new()
        {
            ["draftId"] = draft.GetProperty("draftId").GetGuid(),
            ["name"] = name,
            ["repositories"] = Array.Empty<object>()
        });
        return workspace.GetProperty("id").GetGuid();
    }
    private static async Task<JsonElement> Call(ServerProcess server, string name, Dictionary<string, object?> arguments)
    {
        CallToolResult result = await server.Client.CallToolAsync(name, arguments);
        Assert.False(result.IsError == true, result.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text);
        return result.StructuredContent!.Value;
    }
    private static void AssertOpened(JsonElement entry, Guid workspace, string source)
    {
        Assert.Equal("workspace", entry.GetProperty("mode").GetString());
        Assert.Equal(workspace, entry.GetProperty("workspace").GetProperty("id").GetGuid());
        Assert.Equal(source, entry.GetProperty("selectionSource").GetString());
    }
}
