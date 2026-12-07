using System.Text.Json;
using Epic.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

[Property("Requirement", "workspace-context-links")]
[ParallelGroup("Published hosts")]
public sealed class WorkspaceContextTests
{
    private static string Sut => ServerProcess.PublishRoot;

    [Test]
    public async Task PublishedWorkspace_ResolvesProjectDefaultsAndThreadExceptionsAcrossRestart()
    {
        // Arrange
        var database = Path.Combine(PreparedPackages.WorkRoot, $"workspace-context-{Guid.NewGuid():N}.db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = database };
        Guid first;

        // Act
        Guid second;

        // Assert
        await using (ServerProcess server = await ServerProcess.StartAsync("workspace", Sut, extra: environment, capabilities: ServerProcess.AppsClient))
        {
            first = await Create(server, "First");
            second = await Create(server, "Second");
            IList<McpClientTool> tools = await server.Client.ListToolsAsync();
            foreach (var name in new[] { "workspace_context_resolve", "workspace_context_link", "workspace_context_unlink" })
            {
                McpClientTool tool = await Assert.That(tools.Where(tool => tool.Name == name)).HasSingleItem();
                await Assert.That(tool.ProtocolTool.Meta!["ui"]!["visibility"]!.AsArray().Select(value => value!.GetValue<string>())).IsEquivalentTo(new[] { "model", "app" }, CollectionOrdering.Matching);
                await Assert.That(tool.ProtocolTool.Meta!["ui"]!["resourceUri"]).IsNull();
            }
            await Link(server, first, "anchor", "thread");
            await AssertOpened(await Open(server, "new"), first, "project");
            await Link(server, second, "exception", "thread");
            await AssertOpened(await Open(server, "exception"), second, "thread");
            await AssertOpened(await Open(server, "ordinary"), first, "project");
            await Link(server, second, "ordinary", "project");
            await AssertOpened(await Open(server, "ordinary"), second, "project");
            await AssertOpened(await Open(server, "anchor"), first, "thread");
            await Call(server, "workspace_context_unlink", new() { ["scope"] = "thread", ["context"] = Context("exception") });
            await AssertOpened(await Open(server, "exception"), second, "project");
            await Link(server, first, "ordinary", "project");
            JsonElement explicitOpen = await Call(server, "workspace_open", new() { ["workspaceId"] = second, ["context"] = Context("ordinary") });
            await AssertOpened(explicitOpen, second, "explicit");
            await AssertOpened(await Open(server, "ordinary"), first, "project");
            JsonElement setup = await Call(server, "workspace_create", new() { ["context"] = Context("ordinary") });
            await Assert.That(setup.GetProperty("mode").GetString()).IsEqualTo("setup");
            await Assert.That(setup.GetProperty("context").GetProperty("threadId").GetString()).IsEqualTo("ordinary");
        }
        await using ServerProcess reopened = await ServerProcess.StartAsync("workspace", Sut, extra: environment);
        await AssertOpened(await Open(reopened, "new-after-restart"), first, "project");
        await AssertOpened(await Open(reopened, "anchor"), first, "thread");
        JsonElement unlinked = await Call(reopened, "workspace_open", new());
        await Assert.That(unlinked.GetProperty("workspace").ValueKind).IsEqualTo(JsonValueKind.Null);
    }

    [Test]
    [Arguments("workspace.read", "workspace_context_link")]
    [Arguments("workspace.write", "workspace_context_resolve")]
    public async Task ContextTools_RespectExistingWorkspaceCapabilities(string allowed, string tool)
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("workspace", Sut, extra: new() { ["MCP_ALLOWED_ACTIONS"] = allowed });

        // Act
        Dictionary<string, object?> arguments = tool == "workspace_context_resolve"
            ? new() { ["context"] = Context("thread") }
            : new() { ["workspaceId"] = Guid.NewGuid(), ["scope"] = "thread", ["context"] = Context("thread") };
        CallToolResult result = await server.Client.CallToolAsync(tool, arguments);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo("Workspace access is not authorized.");
    }

    [Test]
    public async Task LinkingPreference_DefaultsToAutomaticAndPersistsConfirmationWithoutChangingLinksUntilApproved()
    {
        // Arrange
        var database = Path.Combine(PreparedPackages.WorkRoot, $"workspace-link-settings-{Guid.NewGuid():N}.db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = database };
        Guid first;
        Guid second;

        // Act
        Dictionary<string, object?> Edit(object values) => new() { ["pageId"] = "workspace.context", ["values"] = values };

        // Assert
        await using (ServerProcess server = await ServerProcess.StartAsync("workspace", Sut, extra: environment, capabilities: ServerProcess.AppsClient))
        {
            first = await Create(server, "First");
            second = await Create(server, "Second");
            JsonElement pages = await Call(server, "settings_pages_list", new());
            JsonElement page = await Assert.That(pages.GetProperty("pages").EnumerateArray().Where(page => page.GetProperty("id").GetString() == "workspace.context")).HasSingleItem();
            await Assert.That((page.GetProperty("fields").EnumerateArray().Where(field => field.GetProperty("id").GetString() == "askBeforeLinking").Single()).GetProperty("editor").GetString()).IsEqualTo("toggle");
            JsonElement defaults = await Call(server, "settings_page_get", new() { ["pageId"] = "workspace.context" });
            await Assert.That(defaults.GetProperty("askBeforeLinking").GetBoolean()).IsFalse();
            await Assert.That((await Link(server, first, "anchor", "thread")).GetProperty("requiresConfirmation").GetBoolean()).IsFalse();
            await AssertOpened(await Open(server, "new"), first, "project");
            await Call(server, "settings_page_save", Edit(new { askBeforeLinking = true }));
            foreach (var invalid in new object[] { new { }, new { askBeforeLinking = "true" }, new { askBeforeLinking = 1 }, new { askBeforeLinking = (bool?)null }, Array.Empty<object>() })
            {
                await Assert.That((await server.Client.CallToolAsync("settings_page_save", Edit(invalid))).IsError).IsTrue();
            }
        }
        await using (ServerProcess server = await ServerProcess.StartAsync("workspace", Sut, extra: environment, capabilities: ServerProcess.AppsClient))
        {
            await Assert.That((await Call(server, "settings_page_get", new() { ["pageId"] = "workspace.context" })).GetProperty("askBeforeLinking").GetBoolean()).IsTrue();
            var unlinkedContext = new { authority = "unlinked/account", threadId = "first", projectId = "unlinked-project" };
            JsonElement initialPrompt = await Call(server, "workspace_context_link", new() { ["workspaceId"] = second, ["context"] = unlinkedContext });
            await Assert.That(initialPrompt.GetProperty("requiresConfirmation").GetBoolean()).IsTrue();
            await Assert.That(initialPrompt.GetProperty("workspaceId").ValueKind).IsEqualTo(JsonValueKind.Null);
            JsonElement unlinkedEntry = await Call(server, "workspace_open", new() { ["context"] = unlinkedContext });
            await Assert.That(unlinkedEntry.GetProperty("workspace").ValueKind).IsEqualTo(JsonValueKind.Null);
            await Assert.That(unlinkedEntry.GetProperty("selectionSource").ValueKind).IsEqualTo(JsonValueKind.Null);
            JsonElement pending = await Link(server, second, "exception", "thread");
            await Assert.That(pending.GetProperty("requiresConfirmation").GetBoolean()).IsTrue();
            await Assert.That(pending.GetProperty("requestedWorkspaceId").GetGuid()).IsEqualTo(second);
            await Assert.That(pending.GetProperty("workspaceId").GetGuid()).IsEqualTo(first);
            await AssertOpened(await Open(server, "exception"), first, "project");
            JsonElement pendingProject = await Link(server, second, "new", "project");
            await Assert.That(pendingProject.GetProperty("requiresConfirmation").GetBoolean()).IsTrue();
            await AssertOpened(await Open(server, "new"), first, "project");
            JsonElement confirmed = await Call(server, "workspace_context_link", new()
            {
                ["workspaceId"] = second,
                ["context"] = Context("exception"),
                ["confirmed"] = true
            });
            await Assert.That(confirmed.GetProperty("requiresConfirmation").GetBoolean()).IsFalse();
            await AssertOpened(await Open(server, "exception"), second, "thread");
            await AssertOpened(await Open(server, "new"), first, "project");
            await Call(server, "workspace_context_link", new()
            {
                ["workspaceId"] = second,
                ["context"] = Context("new"),
                ["scope"] = "project",
                ["confirmed"] = true
            });
            await AssertOpened(await Open(server, "new"), second, "project");
            await AssertOpened(await Open(server, "anchor"), first, "thread");
            await Call(server, "settings_page_save", Edit(new { askBeforeLinking = false }));
            await Assert.That((await Link(server, first, "automatic", "thread")).GetProperty("requiresConfirmation").GetBoolean()).IsFalse();
            await AssertOpened(await Open(server, "automatic"), first, "thread");
            await AssertOpened(await Open(server, "new"), second, "project");
        }
        environment["MCP_ALLOWED_ACTIONS"] = "workspace.read";
        await using ServerProcess readOnly = await ServerProcess.StartAsync("workspace", Sut, extra: environment, capabilities: ServerProcess.AppsClient);
        await Assert.That((await Call(readOnly, "settings_page_get", new() { ["pageId"] = "workspace.context" })).GetProperty("askBeforeLinking").GetBoolean()).IsFalse();
        await Assert.That((await readOnly.Client.CallToolAsync("settings_page_save", Edit(new { askBeforeLinking = true }))).IsError).IsTrue();
    }

    private static object Context(string thread) => new { authority = "test/account", threadId = thread, projectId = "project" };
    private static Task<JsonElement> Open(ServerProcess server, string thread) =>
        Call(server, "workspace_open", new() { ["context"] = Context(thread) });
    private static Task<JsonElement> Link(ServerProcess server, Guid workspace, string thread, string scope) =>
        Call(server, "workspace_context_link", new() { ["workspaceId"] = workspace, ["context"] = Context(thread), ["scope"] = scope });
    private static async Task<Guid> Create(ServerProcess server, string name)
    {
        JsonElement draft = await Call(server, "workspace_create", new());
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
        await Assert.That(result.IsError == true).IsFalse().Because(result.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text ?? "Tool failed");
        return result.StructuredContent!.Value;
    }
    private static async Task AssertOpened(JsonElement entry, Guid workspace, string source)
    {
        await Assert.That(entry.GetProperty("mode").GetString()).IsEqualTo("workspace");
        await Assert.That(entry.GetProperty("workspace").GetProperty("id").GetGuid()).IsEqualTo(workspace);
        await Assert.That(entry.GetProperty("selectionSource").GetString()).IsEqualTo(source);
    }
}
