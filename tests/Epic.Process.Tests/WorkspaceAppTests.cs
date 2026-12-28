using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Epic.Testing;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

[Property("Requirement", "workspace-mcp-app")]
[ParallelGroup("Published hosts")]
public sealed class WorkspaceAppTests
{
    private static string Sut => ServerProcess.PublishRoot;

    private const string Uri = Epic.Modules.Workspace.WorkspaceModule.AppUri;
    private static readonly ClientCapabilities s_apps = JsonSerializer.Deserialize<ClientCapabilities>(
        """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")!;

    [Test]
    public async Task HttpUi_UsesOnlyTheValidatedListener(CancellationToken cancellationToken)
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("workspace", Sut, extra: new()
        {
            ["Kestrel__Endpoints__Other__Url"] = "http://127.0.0.2:0",
            ["ASPNETCORE_URLS"] = "http://127.0.0.3:0",
            ["ASPNETCORE_PREFERHOSTINGURLS"] = "true"
        }, cancellationToken: cancellationToken);

        // Act
        using HttpResponseMessage response = await server.Http.GetAsync("/", cancellationToken);

        // Assert
        await Assert.That(response.IsSuccessStatusCode).IsTrue();
        await Assert.That(server.Http.BaseAddress!.Host).IsEqualTo("127.0.0.1");
        await Assert.That(server.Errors.Where(line => line.Contains("Now listening on:", StringComparison.Ordinal))).HasSingleItem();
    }

    [Test]
    [Arguments("index")]
    [Arguments("designer")]
    [Arguments("workspace")]
    public async Task OpenEpic_OptionalWorkspaceCatalogCanRecover(string module, CancellationToken cancellationToken)
    {
        await using ServerProcess server = await ServerProcess.StartAsync("workspace,index,designer", seedCatalog: true, capabilities: s_apps, cancellationToken: cancellationToken);
        string database = Path.ChangeExtension(server.ShutdownPath, ".db");
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        await connection.OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "ALTER TABLE Workspaces RENAME TO UnavailableWorkspaces";
        await command.ExecuteNonQueryAsync(cancellationToken);

        Dictionary<string, object?> arguments = module == "workspace" ? new() : new() { ["module"] = module };
        CallToolResult unavailable = await server.Client.CallToolAsync("epic_open", arguments, cancellationToken: cancellationToken);
        await Assert.That(unavailable.IsError == true).IsFalse();
        await Assert.That(unavailable.StructuredContent!.Value.GetProperty("module").GetString()).IsEqualTo(module);
        await Assert.That(unavailable.StructuredContent!.Value.GetProperty("workspaces").ValueKind).IsEqualTo(JsonValueKind.Null);

        await Assert.That(unavailable.StructuredContent!.Value.GetProperty("catalogError").GetString()).IsNotNull();

        command.CommandText = "ALTER TABLE UnavailableWorkspaces RENAME TO Workspaces";
        await command.ExecuteNonQueryAsync(cancellationToken);
        CallToolResult recovered = await server.Client.CallToolAsync("epic_open", arguments, cancellationToken: cancellationToken);
        JsonElement launch = recovered.StructuredContent!.Value;
        JsonElement catalog = module == "workspace" ? launch.GetProperty("workspaceEntry") : launch;
        await Assert.That(catalog.GetProperty("workspaces")[0].GetProperty("id").GetGuid())
            .IsEqualTo(CatalogSeed.Workspace);
    }

    [Test]
    public async Task OpenEpic_UnreadableContextBindings_PreservesTheChatContext(CancellationToken cancellationToken)
    {
        await using ServerProcess server = await ServerProcess.StartAsync("workspace,index", seedCatalog: true, capabilities: s_apps, cancellationToken: cancellationToken);
        string database = Path.ChangeExtension(server.ShutdownPath, ".db");
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        await connection.OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "ALTER TABLE WorkspaceContextBindings RENAME TO UnavailableBindings";
        await command.ExecuteNonQueryAsync(cancellationToken);

        var arguments = new Dictionary<string, object?>
        {
            ["context"] = new { authority = "wire-tests", threadId = "thread-17" },
        };
        CallToolResult recovered = await server.Client.CallToolAsync("epic_open", arguments, cancellationToken: cancellationToken);
        CallToolResult unavailable = await server.Client.CallToolAsync("workspace_open", arguments, cancellationToken: cancellationToken);

        await Assert.That(recovered.IsError).IsNotEqualTo(true);
        JsonElement launch = recovered.StructuredContent!.Value;
        await Assert.That(launch.GetProperty("workspaceContext").GetProperty("threadId").GetString()).IsEqualTo("thread-17");
        await Assert.That(launch.GetProperty("workspaces").GetArrayLength()).IsEqualTo(1);
        await Assert.That(unavailable.IsError).IsTrue();
        await Assert.That(unavailable.Content.OfType<TextContentBlock>().Single().Text)
            .IsEqualTo(launch.GetProperty("workspaceError").GetString());
    }

    [Test]
    public async Task OpenEpic_DefaultWorkspaceIsDenied_KeepsIndexAccessible(CancellationToken cancellationToken)
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("workspace,index", Sut,
            extra: new() { ["MCP_ALLOWED_ACTIONS"] = "index.read" }, capabilities: s_apps, seedCatalog: true, cancellationToken: cancellationToken);

        // Act
        CallToolResult opened = await server.Client.CallToolAsync("epic_open", cancellationToken: cancellationToken);
        CallToolResult index = await server.Client.CallToolAsync("index_catalog", cancellationToken: cancellationToken);
        CallToolResult workspace = await server.Client.CallToolAsync("workspace_open", cancellationToken: cancellationToken);

        // Assert
        await WebPayload.MatchAsync("epic_open", "recovered-access-denied", opened, cancellationToken);
        JsonElement entry = opened.StructuredContent!.Value;
        await Assert.That(entry.GetProperty("workspaceError").GetString()).IsEqualTo("Workspace access is not authorized.");
        await Assert.That(entry.TryGetProperty("workspaceEntry", out _)).IsFalse();
        await Assert.That(entry.TryGetProperty("workspaces", out _)).IsFalse();
        await Assert.That(index.IsError).IsNotEqualTo(true);
        await Assert.That(workspace.IsError).IsTrue();
    }

    [Test]
    public async Task OpenEpic_AuthorityOnlyContextOnDefaultView_ReturnsAuthorizedCatalog(CancellationToken cancellationToken)
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("workspace,index,designer", Sut,
            capabilities: s_apps, seedCatalog: true, cancellationToken: cancellationToken);
        Dictionary<string, object?> arguments = new() { ["context"] = new { authority = "wire-tests" } };

        // Act
        CallToolResult opened = await server.Client.CallToolAsync("epic_open", arguments, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(opened.IsError == true).IsFalse();
        JsonElement launch = opened.StructuredContent!.Value;
        await Assert.That(launch.GetProperty("module").GetString()).IsEqualTo("workspace");
        await WebPayload.MatchAsync("epic_open", "recovered-context-error", opened, cancellationToken);
        await Assert.That(launch.GetProperty("workspaceError").GetString()).IsEqualTo("Provide a stable thread or project identifier.");
        await Assert.That(launch.GetProperty("workspaces")[0].GetProperty("id").GetGuid()).IsEqualTo(CatalogSeed.Workspace);
    }

    [Test]
    public async Task OpenEpic_StaleExplicitWorkspaceOnDefaultView_ReturnsAuthorizedCatalog(CancellationToken cancellationToken)
    {
        await using ServerProcess server = await ServerProcess.StartAsync("workspace,index,reviews,workspace-catalog", Sut,
            capabilities: s_apps, seedCatalog: true, cancellationToken: cancellationToken);
        Dictionary<string, object?> arguments = new() { ["workspaceId"] = new Guid("10000000-0000-0000-0000-000000000042") };

        CallToolResult opened = await server.Client.CallToolAsync("epic_open", arguments, cancellationToken: cancellationToken);
        await Assert.That(opened.IsError == true).IsFalse();
        JsonElement launch = opened.StructuredContent!.Value;
        await Assert.That(launch.GetProperty("module").GetString()).IsEqualTo("workspace");
        await WebPayload.MatchAsync("epic_open", "recovered-stale-workspace", opened, cancellationToken);
        await Assert.That(launch.GetProperty("workspaceError").GetString()).Contains("not registered");
        await Assert.That(launch.GetProperty("workspaces")[0].GetProperty("id").GetGuid()).IsEqualTo(CatalogSeed.Workspace);
        await Assert.That(launch.GetProperty("reviewsAvailable").GetBoolean()).IsTrue();

        arguments.Add("module", "workspace");
        CallToolResult explicitOpen = await server.Client.CallToolAsync("epic_open", arguments, cancellationToken: cancellationToken);
        await Assert.That(explicitOpen.IsError).IsTrue();
    }

    [Test]
    [Arguments("index")]
    [Arguments("designer")]
    public async Task OpenEpic_AuthorityWithoutStableIdentities_LaunchesUnlinked(string module, CancellationToken cancellationToken)
    {
        await using ServerProcess server = await ServerProcess.StartAsync("index,designer", Sut, capabilities: s_apps, seedCatalog: true, cancellationToken: cancellationToken);
        CallToolResult opened = await server.Client.CallToolAsync("epic_open", new Dictionary<string, object?>
        {
            ["module"] = module,
            ["context"] = new { authority = "fixture" }
        }, cancellationToken: cancellationToken);

        await Assert.That(opened.IsError == true).IsFalse();
        JsonElement launch = opened.StructuredContent!.Value;
        await Assert.That(launch.GetProperty("module").GetString()).IsEqualTo(module);
        await Assert.That(launch.GetProperty("selectionSource").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(launch.GetProperty("workspaces")[0].GetProperty("id").GetGuid()).IsEqualTo(CatalogSeed.Workspace);
    }

    /// <summary>
    /// Pins the published model tool inventory and verifies that app-only tools refuse calls from plain clients.
    /// </summary>
    [Test]
    public async Task PublishedModule_AdvertisesViewAndReturnsTextToClientsWithoutApps()
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("workspace", Sut);
        IList<McpClientTool> tools = await server.Client.ListToolsAsync();

        // Act
        IEnumerable<McpClientTool> actual = tools.Where(tool => tool.Name == "epic_open");

        // Assert
        McpClientTool open = await Assert.That(actual).HasSingleItem();
        await Assert.That(open.ProtocolTool.Title).IsEqualTo("Open Epic");
        JsonNode ui = open.ProtocolTool.Meta!["ui"]!;
        await Assert.That(ui["resourceUri"]!.GetValue<string>()).IsEqualTo(Uri);
        await Assert.That(ui["visibility"]!.AsArray().Select(value => value!.GetValue<string>())).IsEquivalentTo(new[] { "model", "app" }, CollectionOrdering.Matching);
        JsonNode? entrypoint = await Assert.That(open.ProtocolTool.Meta!["openai/ui"]!["entrypoints"]!.AsArray()).HasSingleItem();
        await Assert.That(entrypoint!["type"]!.GetValue<string>()).IsEqualTo("thread");
        McpClientTool create = await Assert.That(tools.Where(tool => tool.Name == "workspace_create")).HasSingleItem();
        await Assert.That(create.ProtocolTool.Meta?["openai/ui"]).IsNull();
        JsonNode createUi = create.ProtocolTool.Meta!["ui"]!;
        await Assert.That(createUi["resourceUri"]!.GetValue<string>()).IsEqualTo(Uri);
        await Assert.That(createUi["visibility"]!.AsArray().Select(value => value!.GetValue<string>())).Contains("model");
        await Assert.That(createUi["visibility"]!.AsArray().Select(value => value!.GetValue<string>())).Contains("app");
        await Assert.That(server.Client.ServerInstructions!).Contains("workspace_create");
        await Assert.That(server.Client.ServerInstructions!).Contains("workspace_work_item_read");
        foreach (var reviewTool in new[] { "reviews_findings_list", "reviews_flag_decide", "reviews_finding_detail", "reviews_flag_detail", "reviews_finding_comment_post",
            "reviews_finding_issue_target", "reviews_finding_issue_open" })
        {
            await Assert.That(tools).DoesNotContain(tool => tool.Name == reviewTool);
            McpProtocolException error = (await Assert.That(() => server.Client.CallToolAsync(reviewTool).AsTask()).ThrowsExactly<McpProtocolException>())!;
            await Assert.That(error.ErrorCode).IsEqualTo(McpErrorCode.InvalidParams);
            await Assert.That(error.Message).Contains($"Unknown tool: '{reviewTool}'", StringComparison.Ordinal);
        }
        McpClientTool workItem = await Assert.That(tools.Where(tool => tool.Name == "workspace_work_item_read")).HasSingleItem();
        await Assert.That(workItem.ProtocolTool.Meta?["ui"]).IsNull();
        // A client without MCP Apps hands every listed tool to the model, so the app-only tools are neither listed nor callable.
        await Assert.That(tools.Select(tool => tool.Name).Order(StringComparer.Ordinal)).IsEquivalentTo(new[]
        {
            "epic_open", "repository_clone", "repository_worktree_create", "repository_worktrees_list",
            "workspace_context_link", "workspace_context_resolve", "workspace_context_unlink", "workspace_create", "workspace_open",
            "workspace_repositories_list", "workspace_repositories_sync", "workspace_repository_link_abandon", "workspace_work_item_read"
        }, CollectionOrdering.Matching);
        foreach (var appTool in new[]
        {
            "settings_pages_list", "settings_page_save", "workspace_browse_folders", "workspace_launch", "workspace_remember", "repository_changes_list",
            "repository_worktree_remove", "workspace_repository_candidates_list", "workspace_repository_link", "workspace_repository_adopt", "workspace_repository_adoption_preview",
            "workspace_repository_delete"
        })
        {
            CallToolResult refused = await server.Client.CallToolAsync(appTool);
            await Assert.That(refused.IsError).IsTrue();
            await Assert.That(((await Assert.That(refused.Content.Single()).IsTypeOf<TextContentBlock>())!).Text)
                .IsEqualTo($"'{appTool}' is available only inside the Epic app view. This client did not declare MCP Apps support, so the tool is not offered here.");
        }

        CallToolResult launch = await server.Client.CallToolAsync("workspace_open");
        await Assert.That(((await Assert.That(launch.Content[0]).IsTypeOf<TextContentBlock>())!).Text).StartsWith("No workspace is registered yet. This client cannot display the Epic workspace view.", StringComparison.Ordinal);
        await Assert.That(launch.StructuredContent!.Value.GetProperty("mode").GetString()).IsEqualTo("setup");
        await Assert.That(launch.StructuredContent.Value.GetProperty("firstWorkspace").GetBoolean()).IsTrue();
        await Assert.That(launch.StructuredContent.Value.GetProperty("reviewsAvailable").GetBoolean()).IsFalse();
        CallToolResult draft = await server.Client.CallToolAsync("workspace_create");
        await Assert.That(draft.StructuredContent!.Value.GetProperty("reviewsAvailable").GetBoolean()).IsFalse();

        McpClientResource resource = await Assert.That((await server.Client.ListResourcesAsync()).Where(item => item.Uri == Uri)).HasSingleItem();
        await Assert.That(resource.Uri).IsEqualTo(Uri);
        await Assert.That(resource.Title).IsEqualTo("Epic");
        await Assert.That(Uri).Matches(new Regex(@"^ui://epic/workspace/[0-9a-f]{16}/app\.html$"));
        await Assert.That(Uri).DoesNotContain("0000000000000000");
        ReadResourceResult view = await server.Client.ReadResourceAsync(Uri);
        await Assert.That(view.TimeToLive).IsEqualTo(TimeSpan.FromDays(7));
        await Assert.That(view.CacheScope).IsEqualTo(CacheScope.Public);
        TextResourceContents contents = (await Assert.That(view.Contents.Single()).IsTypeOf<TextResourceContents>())!;
        await Assert.That(contents.Uri).IsEqualTo(Uri);
        await Assert.That(contents.MimeType).IsEqualTo("text/html;profile=mcp-app");
        await Assert.That(string.IsNullOrWhiteSpace(contents.Text)).IsFalse();
        await Assert.That(contents.Text).DoesNotMatch(new Regex(@"\bworkspace_(?:model_get|context_(?:create|update)|concept_(?:create|update)|field_(?:create|update|delete)|member_create|relationship_(?:save|delete))\b"));
        await Assert.That(contents.Text[..contents.Text.IndexOf("<script", StringComparison.Ordinal)] +
            contents.Text[contents.Text.LastIndexOf("</script>", StringComparison.Ordinal)..]).DoesNotMatch(new Regex("<(?:script|link)\\b[^>]*(?:src|href)=", RegexOptions.IgnoreCase));
        await Assert.That(contents.Meta?["ui"]?["csp"]).IsNotNull();
        JsonNode display = contents.Meta!["openai/ui"]!;
        await Assert.That(display["preferredDisplayMode"]!.GetValue<string>()).IsEqualTo("fullscreen");
        await Assert.That(display["availableDisplayModes"]!.AsArray().Select(mode => mode!.GetValue<string>())).IsEquivalentTo(new[] { "inline", "fullscreen" }, CollectionOrdering.Matching);

        const string rendererUri = "epic://workspace/mermaid.js";
        McpProtocolException renderer = (await Assert.That(() => server.Client.ReadResourceAsync(rendererUri).AsTask()).ThrowsExactly<McpProtocolException>())!;
        await Assert.That(renderer.ErrorCode).IsEqualTo(McpErrorCode.InvalidParams);
        await Assert.That(renderer.Message).Contains("This client did not declare MCP Apps support, so the resource is not offered here.", StringComparison.Ordinal);
    }

    [Test]
    [Arguments("workspace")]
    [Arguments("reviews,workspace-catalog")]
    [Property("Requirement", "project-boundaries")]
    public async Task PublishedModule_SharesProviderServicesAndCatalogContracts(string selection)
    {
        // Arrange

        // Act
        await using ServerProcess server = await ServerProcess.StartAsync(selection, Sut, capabilities: s_apps);

        // Assert
        if (selection == "workspace")
        {
            CallToolResult result = await server.Client.CallToolAsync("workspace_work_item_read", new Dictionary<string, object?> { ["workItemId"] = 42 });
            await Assert.That(result.IsError).IsTrue();
            await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).Contains("organization in Settings");
        }

        CallToolResult settings = await server.Client.CallToolAsync("settings_pages_list");
        await Assert.That(settings.IsError == true).IsFalse();
        await Assert.That(settings.StructuredContent!.Value.GetProperty("pages").EnumerateArray().Select(page => page.GetProperty("id").GetString()!)).IsEquivalentTo(new[] { "connector.ado", "workspace.folder", "workspace.context" }, CollectionOrdering.Matching);
        JsonElement initialized = (await server.ProbeAsync()).GetProperty("initializationCounts");
        await Assert.That(initialized.GetProperty("workspace").GetInt32()).IsEqualTo(1);
        await Assert.That(initialized.TryGetProperty("reviews", out _)).IsEqualTo(selection != "workspace");
    }

    [Test]
    [Property("Requirement", "workspace-setup")]
    public async Task Setup_OpensOnFirstLaunchAndOnRequestAndPersistsSelectedFoldersAtomically()
    {
        // Arrange
        var root = Path.Combine(PreparedPackages.WorkRoot, $"workspace-setup-{Guid.NewGuid():N}");
        var folders = new[] { "web", "api", "data" }.Select(name => Directory.CreateDirectory(Path.Combine(root, name)).FullName).ToArray();
        var repositories = folders.Select((path, index) => new
        {
            path,
            name = index == 0 ? "Web client" : Path.GetFileName(path),
            shortKey = Path.GetFileName(path).ToUpperInvariant()
        }).ToArray();
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = Path.Combine(root, "epic.db") };

        // Act
        string savedCode;

        // Assert
        await using (ServerProcess server = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog", Sut, extra: environment, capabilities: s_apps))
        {
            JsonElement listing = await Call(server, "browse_folders", ("path", root));
            await Assert.That(listing.GetProperty("path").GetString()).IsEqualTo(root);
            await Assert.That(listing.GetProperty("parent").GetString()).IsEqualTo(Path.GetDirectoryName(root));
            await Assert.That(listing.GetProperty("folders").EnumerateArray()
                .Select(folder => folder.GetProperty("path").GetString()!).Order()).IsEquivalentTo(folders.Order(), CollectionOrdering.Matching);
            await Error(server, "browse_folders", "absolute folder path", ("path", "relative-folder"));
            await Error(server, "browse_folders", "could not open", ("path", Path.Combine(root, "missing")));

            CallToolResult draft = await server.Client.CallToolAsync("workspace_create");
            await Assert.That(draft.StructuredContent!.Value.GetProperty("firstWorkspace").GetBoolean()).IsTrue();
            Guid draftId = draft.StructuredContent.Value.GetProperty("draftId").GetGuid();

            await Error(server, "launch", "no longer available", ("draftId", draftId), ("name", "Epic Development"),
                ("repositories", new[] { repositories[0], repositories[1] with { path = Path.Combine(root, "missing") } }));
            await Error(server, "launch", "only be added once", ("draftId", draftId), ("name", "Epic Development"),
                ("repositories", new[] { repositories[0], repositories[0] }));
            await Error(server, "launch", "repository name is required", ("draftId", draftId), ("name", "Epic Development"),
                ("repositories", new[] { repositories[0] with { name = " " } }));
            await Error(server, "launch", "short key is required", ("draftId", draftId), ("name", "Epic Development"),
                ("repositories", new[] { repositories[0] with { shortKey = " " } }));
            await Error(server, "launch", "already in use", ("draftId", draftId), ("name", "Epic Development"),
                ("repositories", new[] { repositories[0], repositories[1] with { name = "WEB CLIENT" } }));
            await Assert.That((await Call(server, "open")).GetProperty("firstWorkspace").GetBoolean()).IsTrue();
            await Assert.That(await server.Client.ListToolsAsync()).DoesNotContain(tool => tool.Name == "workspace_review_catalog");

            JsonElement first = await Launch(" Epic Development ");
            await Assert.That(first.GetProperty("id").GetGuid()).IsEqualTo(draftId);
            await Assert.That(first.GetProperty("name").GetString()).IsEqualTo("Epic Development");
            savedCode = first.GetProperty("code").GetString()!;
            await Assert.That(savedCode).Matches("^[a-z0-9-]{1,20}$");
            await Assert.That(JsonElement.DeepEquals(first, await Launch("Epic Development"))).IsTrue();
            await Assert.That(JsonElement.DeepEquals(first, await Call(server, "launch", ("draftId", draftId),
                ("name", "Epic Development"), ("repositories", repositories.Reverse().ToArray())))).IsTrue();
            await Error(server, "launch", "already used", ("draftId", draftId), ("name", "Other"), ("repositories", repositories));
            await Error(server, "launch", "already used", ("draftId", draftId), ("name", "Epic Development"),
                ("repositories", new[] { repositories[0] with { name = "Changed client" }, repositories[1], repositories[2] }));
            await Error(server, "launch", "already used", ("draftId", draftId), ("name", "Epic Development"),
                ("repositories", new[] { repositories[0] with { shortKey = "OTHER" }, repositories[1], repositories[2] }));

            Task<JsonElement> Launch(string name) => Call(server, "launch", ("draftId", draftId), ("name", name), ("repositories", repositories));
        }

        await using (ServerProcess server = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog", Sut, extra: environment, capabilities: s_apps))
        {
            JsonElement open = await Call(server, "open");
            await Assert.That(open.GetProperty("mode").GetString()).IsEqualTo("workspace");
            await Assert.That(open.GetProperty("reviewsAvailable").GetBoolean()).IsTrue();
            await Assert.That(open.TryGetProperty("conceptCount", out _)).IsFalse();
            JsonElement identity = open.GetProperty("workspace");
            await Assert.That(identity.GetProperty("name").GetString()).IsEqualTo("Epic Development");
            await Assert.That(identity.GetProperty("code").GetString()).IsEqualTo(savedCode);
            JsonElement[] catalog = (await Call(server, "reviews_catalog", ("workspaceId", identity.GetProperty("id").GetGuid()))).GetProperty("repositories").EnumerateArray().ToArray();
            foreach (JsonElement item in catalog)
            {
                await Assert.That(item.GetProperty("workspaceName").GetString()).IsEqualTo("Epic Development");
            }
            await Assert.That(catalog.Select(item => item.GetProperty("checkoutPath").GetString()!).Order()).IsEquivalentTo(folders.Order(), CollectionOrdering.Matching);
            foreach (var expected in repositories)
            {
                JsonElement retained = await Assert.That(catalog.Where(item => item.GetProperty("checkoutPath").GetString() == expected.path)).HasSingleItem();
                await Assert.That(retained.GetProperty("repositoryName").GetString()).IsEqualTo(expected.name);
                await Assert.That(retained.GetProperty("shortName").GetString()).IsEqualTo(expected.shortKey);
            }

            JsonElement next = (await server.Client.CallToolAsync("workspace_create")).StructuredContent!.Value;
            await Assert.That(next.GetProperty("mode").GetString()).IsEqualTo("setup");
            await Assert.That(next.GetProperty("firstWorkspace").GetBoolean()).IsFalse();
            JsonElement second = await Call(server, "launch", ("draftId", next.GetProperty("draftId").GetGuid()), ("name", "Second workspace"), ("repositories", Array.Empty<object>()));
            await Assert.That(second.GetProperty("name").GetString()).IsEqualTo("Second workspace");
            JsonElement ambiguous = await Call(server, "open");
            await Assert.That(ambiguous.GetProperty("workspaces").GetArrayLength()).IsEqualTo(2);
            await Assert.That((await Call(server, "reviews_catalog", ("workspaceId", second.GetProperty("id").GetGuid())))
                .GetProperty("repositories").EnumerateArray()).IsEmpty();
            await Assert.That(!ambiguous.TryGetProperty("workspace", out JsonElement selection) || selection.ValueKind == JsonValueKind.Null).IsTrue();
        }
    }

    [Test]
    [Property("Requirement", "flag-decision-provenance"), Property("Requirement", "finding-pull-request-link")]
    public async Task FlagAcceptance_CommitsOneFindingAndReturnsItOnConcurrentReplay()
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = path };
        await using ServerProcess first = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog", Sut, extra: environment, capabilities: s_apps);
        await using ServerProcess second = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog", Sut, extra: environment, capabilities: s_apps);

        // Act
        IList<McpClientTool> tools = await first.Client.ListToolsAsync();

        // Assert
        foreach (var reviewTool in new[] { "reviews_findings_list", "reviews_flag_decide", "reviews_finding_detail", "reviews_flag_detail", "reviews_finding_comment_post",
            "reviews_finding_issue_target", "reviews_finding_issue_open" })
        {
            McpClientTool tool = await Assert.That(tools.Where(tool => tool.Name == reviewTool)).HasSingleItem();
            JsonNode ui = tool.ProtocolTool.Meta!["ui"]!;
            await Assert.That(ui["resourceUri"]!.GetValue<string>()).IsEqualTo(Uri);
            await Assert.That((ui["visibility"]!.AsArray().Single())!.GetValue<string>()).IsEqualTo("app");
            var arguments = tool.ProtocolTool.InputSchema.TryGetProperty("properties", out JsonElement properties)
                ? properties.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToArray() : [];
            await Assert.That(arguments).IsEquivalentTo(reviewTool switch
            {
                "reviews_flag_decide" => ["expectedRevisionId", "flagId", "verdict", "workspaceId"],
                "reviews_finding_detail" => ["findingId", "workspaceId"],
                "reviews_flag_detail" => ["flagId", "workspaceId"],
                "reviews_finding_comment_post" => ["body", "findingId", "operationKey", "placement", "revisionId", "workspaceId"],
                "reviews_finding_issue_target" => ["expectedRepositoryId", "expectedVisibility", "findingId", "workspaceId"],
                "reviews_finding_issue_open" => ["body", "confirmedRepositoryId", "confirmedVisibility", "findingId", "operationKey", "revisionId", "title", "workspaceId"],
                _ => new[] { "findingCursor", "flagCursor", "pageSize", "workspaceId" }
            }, CollectionOrdering.Matching);
            if (reviewTool == "reviews_finding_issue_target")
            {
                string[] required = tool.ProtocolTool.InputSchema.GetProperty("required").EnumerateArray()
                    .Select(property => property.GetString()!).Order(StringComparer.Ordinal).ToArray();
                await Assert.That(required).IsEquivalentTo(new[] { "findingId", "workspaceId" }, CollectionOrdering.Matching);
            }
        }
        await Assert.That((await Call(first, "open")).GetProperty("reviewsAvailable").GetBoolean()).IsTrue();
        CallToolResult draft = await first.Client.CallToolAsync("workspace_create");
        await Assert.That(draft.StructuredContent!.Value.GetProperty("reviewsAvailable").GetBoolean()).IsTrue();
        Guid workspaceId = draft.StructuredContent.Value.GetProperty("draftId").GetGuid();
        var repositoryFolder = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(repositoryFolder);
        await Call(first, "launch", ("draftId", workspaceId), ("name", "Epic"),
            ("repositories", new[] { new { path = repositoryFolder, name = "Repository", shortKey = "repo" } }));
        JsonElement workspace = await Assert.That((await Call(first, "catalog")).GetProperty("workspaces").EnumerateArray()).HasSingleItem();
        Guid repositoryId = (await Assert.That(workspace.GetProperty("repositories").EnumerateArray()).HasSingleItem()).GetProperty("id").GetGuid();
        var registration = new Dictionary<string, object?>
        {
            ["operationKey"] = "seed-finding",
            ["title"] = "Retained concern",
            ["shortDescription"] = "Retained source evidence.",
            ["ownerReference"] = "source-owner",
            ["repositoryId"] = repositoryId,
            ["repositoryKey"] = "repo",
            ["revisionId"] = "source-revision",
            ["evidenceSchemaVersion"] = 1,
            ["severity"] = "High",
            ["reportBase64"] = ""
        };
        const long pullRequestNumber = 42;
        const string pullRequestUrl = "https://example.test/pull/42";
        const string sourceBranch = "refs/heads/review";
        registration["pullRequest"] = new
        {
            targetRepository = new { provider = "ado", organization = "https://dev.azure.com/example", nativeRepositoryId = "repo" },
            number = pullRequestNumber,
            webUrl = pullRequestUrl,
            sourceRefName = sourceBranch,
            observedAtUtc = DateTimeOffset.UtcNow
        };

        await first.ActionJsonAsync("reviews.register", registration);
        await using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            Pooling = false
        }.ToString());
        await db.OpenAsync();
        await using SqliteCommand command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO Flags (FlagId, RepositoryId, OwnerReference, RevisionId, RaisedBy, RaisedUtc, State, PullRequestId)
            SELECT 'reviewed-flag', RepositoryId, OwnerReference, InitialRevisionId, 'raiser', CreatedUtc - 10000000, 'Raised', PullRequestId
            FROM Findings;
            INSERT INTO FlagDisplayNumbers (FlagId) VALUES ('reviewed-flag');
            """;
        await command.ExecuteNonQueryAsync();

        JsonElement reviewed = await Call(first, "reviews_flag_detail", ("workspaceId", workspaceId), ("flagId", "reviewed-flag"));
        string expectedRevisionId = reviewed.GetProperty("revision").GetProperty("id").GetString()!;
        await Assert.That(expectedRevisionId).IsEqualTo("source-revision");
        JsonElement[] results = await Task.WhenAll(
            Call(first, "reviews_flag_decide", ("workspaceId", workspaceId), ("flagId", "reviewed-flag"), ("expectedRevisionId", expectedRevisionId), ("verdict", "Accepted")),
            Call(second, "reviews_flag_decide", ("workspaceId", workspaceId), ("flagId", "reviewed-flag"), ("expectedRevisionId", expectedRevisionId), ("verdict", "Accepted"))).WaitAsync(TimeSpan.FromSeconds(30));
        var findingId = results[0].GetProperty("findingId").GetString();
        await Assert.That(string.IsNullOrWhiteSpace(findingId)).IsFalse();
        await Assert.That(results[1].GetProperty("findingId").GetString()).IsEqualTo(findingId);

        command.CommandText = "SELECT count(*) FROM Findings";
        await Assert.That(await command.ExecuteScalarAsync()).IsEqualTo(2L);
        command.CommandText = """
            SELECT count(*) FROM FlagDecisions d JOIN Findings f
                ON f.FindingId = d.FindingId AND f.RepositoryId = d.RepositoryId
                AND f.InitialRevisionId = d.ReviewedRevisionId
            WHERE d.FlagId = 'reviewed-flag';
            """;
        await Assert.That(await command.ExecuteScalarAsync()).IsEqualTo(1L);
        JsonElement overview = await Call(first, "reviews_findings_list", ("workspaceId", workspaceId));
        JsonElement flag = await Assert.That(overview.GetProperty("flags").GetProperty("items").EnumerateArray()).HasSingleItem();
        await Assert.That(flag.GetProperty("decision").GetProperty("findingId").GetString()).IsEqualTo(findingId);
        await Assert.That(flag.GetProperty("status").GetString()).IsEqualTo("Accepted");
        JsonElement[] findings = overview.GetProperty("findings").GetProperty("items").EnumerateArray().ToArray();
        await Assert.That(findings.Length).IsEqualTo(2);
        foreach (JsonElement item in findings.Append(flag))
        {
            JsonElement scope = item.GetProperty("scope");
            await Assert.That(scope.GetProperty("repositoryId").GetGuid()).IsEqualTo(registration["repositoryId"]);
            JsonElement pull = scope.GetProperty("pullRequest");
            await Assert.That(pull.GetProperty("number").GetInt64()).IsEqualTo(pullRequestNumber);
            await Assert.That(pull.GetProperty("url").GetString()).IsEqualTo(pullRequestUrl);
            await Assert.That(pull.GetProperty("branch").GetString()).IsEqualTo(sourceBranch);
        }

        command.CommandText = "UPDATE FlagDecisions SET ReviewedRevisionId = 'wrong-revision'";
        await Assert.That(((await Assert.That(() => command.ExecuteNonQueryAsync()).ThrowsExactly<Microsoft.Data.Sqlite.SqliteException>())!).SqliteErrorCode).IsEqualTo(19);
        command.CommandText = "UPDATE FlagDecisions SET RepositoryId = 'other-repository'";
        await Assert.That(((await Assert.That(() => command.ExecuteNonQueryAsync()).ThrowsExactly<Microsoft.Data.Sqlite.SqliteException>())!).SqliteErrorCode).IsEqualTo(19);
    }

    /// <summary>
    /// The published fixture host persists the verified identity, SHA and browser URL through the production Flag tool.
    /// </summary>
    [Test, Property("Requirement", "BR-REVIEW-PROVENANCE")]
    public async Task CallToolAsync_PublishedFixtureVerifiesHostedCommit_PersistsHostedFlagSource(CancellationToken cancellationToken)
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog", ServerProcess.FixtureRoot,
            extra: new() { ["EPIC_FIXTURE"] = "hosted-flag-source", ["EPIC_PROVIDER_CREDENTIAL_SCOPES"] = null }, seedCatalog: true, cancellationToken: cancellationToken);
        const string flagId = "published-hosted-flag";
        const string branch = "release/retry";
        const string commit = "a123456789012345678901234567890123456789";
        var request = new
        {
            FlagId = flagId,
            WorkspaceId = CatalogSeed.Workspace,
            RepositoryId = CatalogSeed.Repository,
            Title = "Retry drops the payload",
            ShortDescription = "Retry leaves the job without its input.",
            RaisedBy = "Review agent",
            Branch = branch,
            Commit = commit,
            Evidence = new { }
        };

        // Act
        CallToolResult result = await server.Client.CallToolAsync("reviews_flag_register",
            new Dictionary<string, object?> { ["request"] = request }, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(result.IsError == true).IsFalse().Because(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        await Assert.That(result.StructuredContent!.Value.GetProperty("id").GetString()).IsEqualTo(flagId);
        string database = Path.ChangeExtension(server.ShutdownPath, ".db");
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadOnly }.ToString());
        await db.OpenAsync(cancellationToken);
        await using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT SourceBranch, SourceCommit, SourceHostedRepositoryJson FROM Flags WHERE FlagId = $flag";
        command.Parameters.AddWithValue("$flag", flagId);
        await using SqliteDataReader row = await command.ExecuteReaderAsync(cancellationToken);
        await Assert.That(await row.ReadAsync(cancellationToken)).IsTrue();
        await Assert.That(row.GetString(0)).IsEqualTo(branch);
        await Assert.That(row.GetString(1)).IsEqualTo(commit);
        await Assert.That(row.GetString(2)).IsEqualTo("""{"Provider":"github","Organization":"https://github.com/fixture-owner","NativeRepositoryId":"784","ServiceUrl":"https://github.com/","CommitUrl":"https://github.com/fixture-owner/queue/commit/a123456789012345678901234567890123456789"}""");
        await Assert.That(await row.ReadAsync(cancellationToken)).IsFalse();
    }

    [Test]
    public async Task AppVisibilityDoesNotGrantWritePermission(CancellationToken cancellationToken)
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog",
            extra: new() { ["MCP_ALLOWED_ACTIONS"] = "workspace.read" }, capabilities: s_apps, cancellationToken: cancellationToken);

        // Act
        JsonElement capabilities = await server.Http.GetFromJsonAsync<JsonElement>("/api/capabilities", cancellationToken);
        using HttpResponseMessage http = await server.ActionAsync("reviews.register", Epic.Testing.CompositionCases.ValidArguments("reviews_finding_register")["request"]!);

        // Assert
        await Assert.That(capabilities.GetProperty("actions").EnumerateArray()).IsEmpty();
        await Assert.That(http.StatusCode).IsEqualTo(System.Net.HttpStatusCode.Forbidden);
        await Error(server, "reviews_catalog", "not authorized", ("workspaceId", Guid.Empty));
        var identity = new { repository = new { provider = "ado", organization = "team", nativeRepositoryId = "repo" }, reference = "number:42" };
        CallToolResult denied = await server.Client.CallToolAsync("reviews_pull_request_review", new Dictionary<string, object?>
        {
            ["workspaceId"] = Guid.NewGuid(),
            ["repositoryId"] = Guid.NewGuid(),
            ["identity"] = identity
        }, cancellationToken: cancellationToken);
        await Assert.That(denied.IsError).IsTrue();
        await Assert.That(((await Assert.That(denied.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).Contains("not authorized");
        await Error(server, "browse_folders", "not authorized");
        await Error(server, "launch", "not authorized", ("draftId", Guid.NewGuid()), ("name", "Denied"), ("repositories", Array.Empty<object>()));
    }

    /// <summary>
    /// Retains admitted connector preferences across restarts while rejecting invalid and unauthorized edits without disclosing the token.
    /// </summary>
    /// <remarks>The organization rejection checks the supported address format. It does not depend on protocol-name casing in diagnostic prose or contact a provider.</remarks>
    [Test]
    public async Task Settings_PersistAcrossRestartAndRejectInvalidEditsWithoutExposingTheToken()
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");
        const string token = "settings-test-token";
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = path, ["EPIC_ADO_PAT"] = token };

        // Act
        var style = "Use short sentences.\r\n".PadRight(1000, 'x');

        // Assert
        await using (ServerProcess server = await ServerProcess.StartAsync("workspace", Sut, extra: environment, capabilities: s_apps))
        {
            JsonElement initial = await Call(server, "settings_page_get", ("pageId", "connector.ado"));
            await Assert.That(initial.GetProperty("azureDevOpsOrganizationUrl").ValueKind).IsEqualTo(JsonValueKind.Null);
            await Assert.That(initial.GetProperty("azureDevOpsPatConfigured").GetBoolean()).IsTrue();
            JsonElement saved = await Call(server, "settings_page_save", SettingsEdit("https://dev.azure.com/contoso", style));
            await Assert.That(saved.GetProperty("azureDevOpsCommentWritingStyle").GetString()).IsEqualTo(style);
            await Assert.That(saved.GetRawText()).DoesNotContain(token);
            await Error(server, "settings_page_save", "1000 characters", SettingsEdit("https://dev.azure.com/other", style + "x"));
            await Error(server, "settings_page_save", "dev.azure.com/{organization}", SettingsEdit("http://dev.azure.com/other", "Other"));
        }
        await using (ServerProcess reopened = await ServerProcess.StartAsync("workspace", Sut, extra: environment, capabilities: s_apps))
        {
            JsonElement saved = await Call(reopened, "settings_page_get", ("pageId", "connector.ado"));
            await Assert.That(saved.GetProperty("azureDevOpsOrganizationUrl").GetString()).IsEqualTo("https://dev.azure.com/contoso");
            await Assert.That(saved.GetProperty("azureDevOpsCommentWritingStyle").GetString()).IsEqualTo(style);
        }
        environment["MCP_ALLOWED_ACTIONS"] = "connector.ado.settings.read";
        await using ServerProcess readOnly = await ServerProcess.StartAsync("workspace", Sut, extra: environment, capabilities: s_apps);
        await Error(readOnly, "settings_page_save", "not authorized", SettingsEdit("https://dev.azure.com/other", "Denied"));
        await Assert.That((await Call(readOnly, "settings_page_get", ("pageId", "connector.ado"))).GetProperty("azureDevOpsCommentWritingStyle").GetString()).IsEqualTo(style);
    }

    private static (string Name, object Value)[] SettingsEdit(string url, string style) => [("pageId", "connector.ado"),
        ("values", new { azureDevOpsOrganizationUrl = url, azureDevOpsCommentWritingStyle = style })];

    private static async Task<JsonElement> Call(ServerProcess server, string operation, params (string Name, object Value)[] arguments)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        CallToolResult result = await server.Client.CallToolAsync((operation.StartsWith("reviews_", StringComparison.Ordinal) || operation.StartsWith("settings_", StringComparison.Ordinal)) ? operation : "workspace_" + operation,
            arguments.ToDictionary(pair => pair.Name, pair => (object?)pair.Value), cancellationToken: timeout.Token);
        await Assert.That(result.IsError == true).IsFalse().Because(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(item => item.Text)));
        return result.StructuredContent!.Value;
    }

    private static async Task Error(ServerProcess server, string operation, string message, params (string Name, object Value)[] arguments)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        CallToolResult result = await server.Client.CallToolAsync((operation.StartsWith("reviews_", StringComparison.Ordinal) || operation.StartsWith("settings_", StringComparison.Ordinal)) ? operation : "workspace_" + operation,
            arguments.ToDictionary(pair => pair.Name, pair => (object?)pair.Value), cancellationToken: timeout.Token);
        await Assert.That(result.IsError == true).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).Contains(message);
    }
}
