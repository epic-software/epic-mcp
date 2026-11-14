using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Requirement", "workspace-mcp-app")]
[Collection(PublishedPackagesCollection.Name)]
public sealed class WorkspaceAppTests
{
    private const string Uri = "ui://epic/workspace/v3/app.html";
    private const string SeedContext = "CTX-PR-REVIEW";
    private static readonly ClientCapabilities s_apps = JsonSerializer.Deserialize<ClientCapabilities>(
        """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")!;

    [Fact]
    public async Task PublishedModule_AdvertisesViewAndReturnsTextToClientsWithoutApps()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("workspace");
        IList<McpClientTool> tools = await server.Client.ListToolsAsync();
        McpClientTool open = Assert.Single(tools, tool => tool.Name == "workspace_open");
        Assert.Equal("Open Epic workspace", open.ProtocolTool.Title);
        JsonNode ui = open.ProtocolTool.Meta!["ui"]!;
        Assert.Equal(Uri, ui["resourceUri"]!.GetValue<string>());
        Assert.Equal(new[] { "model", "app" }, ui["visibility"]!.AsArray().Select(value => value!.GetValue<string>()));
        Assert.NotNull(open.ProtocolTool.Meta?["openai/ui"]);
        McpClientTool create = Assert.Single(tools, tool => tool.Name == "create_workspace");
        JsonNode? entrypoint = Assert.Single(create.ProtocolTool.Meta!["openai/ui"]!["entrypoints"]!.AsArray());
        Assert.Equal("thread", entrypoint!["type"]!.GetValue<string>());
        JsonNode createUi = create.ProtocolTool.Meta!["ui"]!;
        Assert.Equal(Uri, createUi["resourceUri"]!.GetValue<string>());
        Assert.Contains("model", createUi["visibility"]!.AsArray().Select(value => value!.GetValue<string>()));
        Assert.Contains("app", createUi["visibility"]!.AsArray().Select(value => value!.GetValue<string>()));
        Assert.Contains("create_workspace", server.Client.ServerInstructions!);
        Assert.Contains("open_work_item", server.Client.ServerInstructions!);
        Assert.DoesNotContain(tools, tool => tool.Name == "workspace_work_item_read");
        foreach (var reviewTool in new[] { "workspace_findings_list", "workspace_flag_decide", "reviews_finding_detail", "reviews_flag_detail", "reviews_finding_comment_post" })
        {
            Assert.DoesNotContain(tools, tool => tool.Name == reviewTool);
            McpProtocolException error = await Assert.ThrowsAsync<McpProtocolException>(() => server.Client.CallToolAsync(reviewTool).AsTask());
            Assert.Equal(McpErrorCode.InvalidParams, error.ErrorCode);
            Assert.Contains($"Unknown tool: '{reviewTool}'", error.Message, StringComparison.Ordinal);
        }
        McpClientTool workItem = Assert.Single(tools, tool => tool.Name == "open_work_item");
        Assert.Null(workItem.ProtocolTool.Meta?["ui"]);
        foreach (McpClientTool? tool in tools.Where(tool => tool.Name is not ("workspace_open" or "create_workspace" or "open_work_item" or "workspace_catalog" or "workspace_context_resolve" or "workspace_context_link" or "workspace_context_unlink")))
        {
            Assert.Equal("app", Assert.Single(tool.ProtocolTool.Meta!["ui"]!["visibility"]!.AsArray())!.GetValue<string>());
        }

        CallToolResult launch = await server.Client.CallToolAsync("workspace_open");
        Assert.StartsWith("No workspace is registered yet. This client cannot display the Epic workspace view.",
            Assert.IsType<TextContentBlock>(Assert.Single(launch.Content)).Text, StringComparison.Ordinal);
        Assert.Equal("setup", launch.StructuredContent!.Value.GetProperty("mode").GetString());
        Assert.True(launch.StructuredContent.Value.GetProperty("firstWorkspace").GetBoolean());
        Assert.False(launch.StructuredContent.Value.GetProperty("reviewsAvailable").GetBoolean());
        CallToolResult draft = await server.Client.CallToolAsync("create_workspace");
        Assert.False(draft.StructuredContent!.Value.GetProperty("reviewsAvailable").GetBoolean());

        McpClientResource resource = Assert.Single(await server.Client.ListResourcesAsync(), item => item.Uri == Uri);
        Assert.Equal(Uri, resource.Uri);
        Assert.Equal("Epic workspace", resource.Title);
        TextResourceContents contents = Assert.IsType<TextResourceContents>(Assert.Single((await server.Client.ReadResourceAsync(Uri)).Contents));
        Assert.Equal(Uri, contents.Uri);
        Assert.Equal("text/html;profile=mcp-app", contents.MimeType);
        Assert.False(string.IsNullOrWhiteSpace(contents.Text));
        Assert.DoesNotMatch(new Regex(@"\bworkspace_(?:model_get|context_(?:create|update)|concept_(?:create|update)|field_(?:create|update|delete)|member_create|relationship_(?:save|delete))\b"), contents.Text);
        Assert.DoesNotMatch(new Regex("<(?:script|link)\\b[^>]*(?:src|href)=", RegexOptions.IgnoreCase),
            contents.Text[..contents.Text.IndexOf("<script", StringComparison.Ordinal)] +
            contents.Text[contents.Text.LastIndexOf("</script>", StringComparison.Ordinal)..]);
        Assert.NotNull(contents.Meta?["ui"]?["csp"]);
        JsonNode display = contents.Meta!["openai/ui"]!;
        Assert.Equal("fullscreen", display["preferredDisplayMode"]!.GetValue<string>());
        Assert.Equal(new[] { "inline", "fullscreen" },
            display["availableDisplayModes"]!.AsArray().Select(mode => mode!.GetValue<string>()));

        const string rendererUri = "epic://workspace/mermaid.js";
        TextResourceContents renderer = Assert.IsType<TextResourceContents>(Assert.Single((await server.Client.ReadResourceAsync(rendererUri)).Contents));
        Assert.Equal("text/javascript", renderer.MimeType);
        Assert.False(string.IsNullOrWhiteSpace(renderer.Text));
    }

    [Theory]
    [InlineData("workspace")]
    [InlineData("reviews,workspace-catalog")]
    [Trait("Requirement", "project-boundaries")]
    public async Task PublishedModule_SharesProviderServicesAndCatalogContracts(string selection)
    {
        await using ServerProcess server = await ServerProcess.StartAsync(selection);

        if (selection == "workspace")
        {
            CallToolResult result = await server.Client.CallToolAsync("open_work_item", new Dictionary<string, object?> { ["workItemId"] = 42 });
            Assert.True(result.IsError);
            Assert.Contains("organization in Settings", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        }

        CallToolResult settings = await server.Client.CallToolAsync("settings_pages_list");
        Assert.False(settings.IsError == true);
        Assert.Equal(new[] { "connector.ado", "workspace.context" },
            settings.StructuredContent!.Value.GetProperty("pages").EnumerateArray().Select(page => page.GetProperty("id").GetString()));
        JsonElement initialized = (await server.ProbeAsync()).GetProperty("initializationCounts");
        Assert.Equal(1, initialized.GetProperty("workspace").GetInt32());
        Assert.Equal(selection != "workspace", initialized.TryGetProperty("reviews", out _));
    }

    [Fact]
    [Trait("Requirement", "workspace-setup")]
    public async Task Setup_OpensOnFirstLaunchAndOnRequestAndPersistsSelectedFoldersAtomically()
    {
        var root = Path.Combine(ServerProcess.Repository, "artifacts", "tests", $"workspace-setup-{Guid.NewGuid():N}");
        var folders = new[] { "web", "api", "data" }.Select(name => Directory.CreateDirectory(Path.Combine(root, name)).FullName).ToArray();
        var repositories = folders.Select((path, index) => new
        {
            path,
            name = index == 0 ? "Web client" : Path.GetFileName(path),
            shortKey = Path.GetFileName(path).ToUpperInvariant()
        }).ToArray();
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = Path.Combine(root, "epic.db") };
        string savedCode;

        await using (ServerProcess server = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog", extra: environment, capabilities: s_apps))
        {
            JsonElement listing = await Call(server, "browse_folders", ("path", root));
            Assert.Equal(root, listing.GetProperty("path").GetString());
            Assert.Equal(Path.GetDirectoryName(root), listing.GetProperty("parent").GetString());
            Assert.Equal(folders.Order(), listing.GetProperty("folders").EnumerateArray()
                .Select(folder => folder.GetProperty("path").GetString()).Order());
            await Error(server, "browse_folders", "absolute folder path", ("path", "relative-folder"));
            await Error(server, "browse_folders", "could not open", ("path", Path.Combine(root, "missing")));

            CallToolResult draft = await server.Client.CallToolAsync("create_workspace");
            Assert.True(draft.StructuredContent!.Value.GetProperty("firstWorkspace").GetBoolean());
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
            Assert.True((await Call(server, "open")).GetProperty("firstWorkspace").GetBoolean());
            Assert.DoesNotContain(await server.Client.ListToolsAsync(), tool => tool.Name == "workspace_review_catalog");

            JsonElement first = await Launch(" Epic Development ");
            Assert.Equal(draftId, first.GetProperty("id").GetGuid());
            Assert.Equal("Epic Development", first.GetProperty("name").GetString());
            savedCode = first.GetProperty("code").GetString()!;
            Assert.Matches("^[a-z0-9-]{1,20}$", savedCode);
            Assert.True(JsonElement.DeepEquals(first, await Launch("Epic Development")));
            Assert.True(JsonElement.DeepEquals(first, await Call(server, "launch", ("draftId", draftId),
                ("name", "Epic Development"), ("repositories", repositories.Reverse().ToArray()))));
            await Error(server, "launch", "already used", ("draftId", draftId), ("name", "Other"), ("repositories", repositories));
            await Error(server, "launch", "already used", ("draftId", draftId), ("name", "Epic Development"),
                ("repositories", new[] { repositories[0] with { name = "Changed client" }, repositories[1], repositories[2] }));
            await Error(server, "launch", "already used", ("draftId", draftId), ("name", "Epic Development"),
                ("repositories", new[] { repositories[0] with { shortKey = "OTHER" }, repositories[1], repositories[2] }));

            Task<JsonElement> Launch(string name) => Call(server, "launch", ("draftId", draftId), ("name", name), ("repositories", repositories));
        }

        await using (ServerProcess server = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog", extra: environment, capabilities: s_apps))
        {
            JsonElement open = await Call(server, "open");
            Assert.Equal("workspace", open.GetProperty("mode").GetString());
            Assert.True(open.GetProperty("reviewsAvailable").GetBoolean());
            Assert.False(open.GetProperty("domainDrivenDesignAvailable").GetBoolean());
            Assert.False(open.TryGetProperty("conceptCount", out _));
            JsonElement identity = open.GetProperty("workspace");
            Assert.Equal("Epic Development", identity.GetProperty("name").GetString());
            Assert.Equal(savedCode, identity.GetProperty("code").GetString());
            JsonElement[] catalog = (await Call(server, "reviews_catalog", ("workspaceId", identity.GetProperty("id").GetGuid()))).GetProperty("repositories").EnumerateArray().ToArray();
            Assert.All(catalog, item => Assert.Equal("Epic Development", item.GetProperty("workspaceName").GetString()));
            Assert.Equal(folders.Order(), catalog.Select(item => item.GetProperty("checkoutPath").GetString()).Order());
            foreach (var expected in repositories)
            {
                JsonElement retained = Assert.Single(catalog, item => item.GetProperty("checkoutPath").GetString() == expected.path);
                Assert.Equal(expected.name, retained.GetProperty("repositoryName").GetString());
                Assert.Equal(expected.shortKey, retained.GetProperty("shortName").GetString());
            }

            JsonElement next = (await server.Client.CallToolAsync("create_workspace")).StructuredContent!.Value;
            Assert.Equal("setup", next.GetProperty("mode").GetString());
            Assert.False(next.GetProperty("firstWorkspace").GetBoolean());
            JsonElement second = await Call(server, "launch", ("draftId", next.GetProperty("draftId").GetGuid()), ("name", "Second workspace"), ("repositories", Array.Empty<object>()));
            Assert.Equal("Second workspace", second.GetProperty("name").GetString());
            JsonElement ambiguous = await Call(server, "open");
            Assert.Equal(2, ambiguous.GetProperty("workspaces").GetArrayLength());
            Assert.Empty((await Call(server, "reviews_catalog", ("workspaceId", second.GetProperty("id").GetGuid())))
                .GetProperty("repositories").EnumerateArray());
            Assert.True(!ambiguous.TryGetProperty("workspace", out JsonElement selection) || selection.ValueKind == JsonValueKind.Null);
        }
    }

    [Fact]
    public async Task PublishedModule_PersistsScopedEditsAcrossRestartsAndComposesWithFindings()
    {
        var path = Path.Combine(ServerProcess.Repository, "artifacts", "tests", $"workspace-{Guid.NewGuid():N}.db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = path };
        string contextId;
        string rootId;
        string fieldId;
        await using (ServerProcess server = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog,domain-driven-design", extra: environment, capabilities: s_apps))
        {
            JsonElement model = await Call(server, "model_get");
            var workspace = Path.Combine(ServerProcess.Repository, "src", "Epic.DomainDrivenDesign.Domain");
            using var seed = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(workspace, "seed.json")));
            using var definitions = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(workspace, "finding-model.json")));
            IEnumerable<JsonElement> concepts = seed.RootElement.GetProperty("concepts").EnumerateArray()
                .Concat(definitions.RootElement.GetProperty("concepts").EnumerateArray())
                .GroupBy(item => item.GetProperty("id").GetString()).Select(group => group.Last());
            AssertSeed("boundedContexts", seed.RootElement.GetProperty("boundedContexts").EnumerateArray());
            AssertSeed("concepts", concepts);
            AssertSeed("relationships", definitions.RootElement.GetProperty("relationships").EnumerateArray());

            void AssertSeed(string collection, IEnumerable<JsonElement> expected)
            {
                JsonElement[] stored = model.GetProperty(collection).EnumerateArray().ToArray();
                foreach (JsonElement item in expected)
                {
                    Assert.Contains(stored, row => item.EnumerateObject().All(property =>
                        row.TryGetProperty(property.Name, out JsonElement value) && JsonElement.DeepEquals(property.Value, value)));
                }
            }
            await Error(server, "context_create", "Name is required", ("input", Context(" ")));
            await Error(server, "context_create", "Purpose is required", ("input", new { name = "Invalid", purpose = " ", reviewStatus = "Draft" }));
            await Error(server, "context_create", "Review status", ("input", new { name = "Invalid", purpose = "Purpose", reviewStatus = "Published" }));
            contextId = Id(await Call(server, "context_create", ("input", Context("Payments"))));
            await Error(server, "concept_create", "200 characters", ("contextId", contextId), ("input", Concept(new string('a', 201), null)));
            await Error(server, "concept_create", "Definition is required", ("contextId", contextId), ("input", new { name = "Invalid", definition = " ", kind = "Entity", reviewStatus = "Draft" }));
            await Error(server, "concept_create", "Kind must", ("contextId", contextId), ("input", Concept("Invalid", "Service")));
            Assert.Equal(contextId, Id(await Call(server, "context_update", ("id", contextId), ("input", Context("Collections")))));
            await Error(server, "context_update", "changed", ("id", contextId), ("input", Context("Stale draft")));
            rootId = Id(await Call(server, "concept_create", ("contextId", contextId), ("input", Concept("Payment", "AggregateRoot"))));
            await Error(server, "concept_create", "name is already", ("contextId", contextId), ("input", Concept(" payment ", "Entity")));
            await Error(server, "concept_update", "not found", ("contextId", SeedContext), ("id", rootId), ("input", Concept("Other", "Entity")));
            JsonElement member = await Call(server, "member_create", ("contextId", contextId), ("sourceId", rootId),
                ("input", Concept("Installment", "Entity")), ("role", "Installments"));
            var entityId = Id(member.GetProperty("concept"));
            Assert.Equal(entityId, Assert.Single(member.GetProperty("relationships").EnumerateArray()).GetProperty("targetId").GetString());
            await Error(server, "concept_update", "Reassign", ("contextId", contextId), ("id", rootId), ("input", Concept("Payment", "Entity")));
            await Error(server, "concept_update", "Only classified", ("contextId", contextId), ("id", entityId), ("input", Concept("Installment", "AggregateRoot")));

            await Error(server, "field_create", "120 characters", ("contextId", contextId), ("conceptId", rootId), ("input", new { name = "Field", dataType = new string('a', 121), required = true }));
            await Error(server, "field_create", "Required must", ("contextId", contextId), ("conceptId", rootId), ("input", new { name = "Field", dataType = "text" }));
            fieldId = Id(await Call(server, "field_create", ("contextId", contextId), ("conceptId", rootId), ("input", Field("RecordedAt", true))));
            await Error(server, "field_create", "name is already", ("contextId", contextId), ("conceptId", rootId), ("input", Field(" recordedat ", false)));
            await Error(server, "field_update", "not found", ("contextId", contextId), ("conceptId", entityId), ("id", fieldId), ("input", Field("Wrong", false)));
            await Error(server, "field_delete", "not found", ("contextId", contextId), ("conceptId", entityId), ("id", fieldId));
            await Call(server, "field_update", ("contextId", contextId), ("conceptId", rootId), ("id", fieldId), ("input", Field("CapturedAt", false)));
            await Error(server, "relationship_save", "not found", ("contextId", contextId), ("sourceId", rootId), ("input", Link("Foreign", "CON-FINDING", "References")));
            await Call(server, "relationship_save", ("contextId", contextId), ("sourceId", rootId), ("input", Link("Installments", entityId, "References")));
        }

        await using (ServerProcess server = await ServerProcess.StartAsync("workspace,domain-driven-design", extra: environment, capabilities: s_apps))
        {
            JsonElement model = await Call(server, "model_get");
            Assert.Equal("Collections", model.GetProperty("boundedContexts").EnumerateArray().Single(item => Id(item) == contextId).GetProperty("name").GetString());
            JsonElement field = Assert.Single(model.GetProperty("fields").EnumerateArray(), item => Id(item) == fieldId);
            Assert.Equal(fieldId, Id(field));
            Assert.False(field.GetProperty("required").GetBoolean());
            Assert.Equal("CapturedAt", field.GetProperty("name").GetString());
            Assert.Equal("References", model.GetProperty("relationships").EnumerateArray().Single(item => item.GetProperty("sourceId").GetString() == rootId).GetProperty("kind").GetString());
            await Call(server, "field_delete", ("contextId", contextId), ("conceptId", rootId), ("id", fieldId));
            await Call(server, "relationship_delete", ("contextId", contextId), ("sourceId", rootId), ("role", "Installments"));
            await Call(server, "concept_update", ("contextId", contextId), ("id", rootId), ("input", Concept("Payment", "Entity")));
            JsonElement after = await Call(server, "model_get");
            Assert.DoesNotContain(after.GetProperty("fields").EnumerateArray(), item => Id(item) == fieldId);
            Assert.Equal(model.GetProperty("relationships").EnumerateArray()
                    .Where(item => item.GetProperty("sourceId").GetString() != rootId).Select(item => item.GetRawText()),
                after.GetProperty("relationships").EnumerateArray().Select(item => item.GetRawText()));
            Assert.Contains(after.GetProperty("concepts").EnumerateArray(), item => item.GetProperty("name").GetString() == "Installment");
        }
    }

    [Theory, InlineData(false), InlineData(true)]
    [Trait("Requirement", "flag-decision-provenance"), Trait("Requirement", "finding-pull-request-link")]
    public async Task FlagAcceptance_CommitsOneFindingAndReturnsItOnConcurrentReplay(bool withPullRequest)
    {
        var path = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = path };
        await using ServerProcess first = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog", extra: environment, capabilities: s_apps);
        await using ServerProcess second = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog", extra: environment, capabilities: s_apps);
        IList<McpClientTool> tools = await first.Client.ListToolsAsync();
        foreach (var reviewTool in new[] { "workspace_findings_list", "workspace_flag_decide", "reviews_finding_detail", "reviews_flag_detail", "reviews_finding_comment_post" })
        {
            McpClientTool tool = Assert.Single(tools, tool => tool.Name == reviewTool);
            JsonNode ui = tool.ProtocolTool.Meta!["ui"]!;
            Assert.Equal(Uri, ui["resourceUri"]!.GetValue<string>());
            Assert.Equal("app", Assert.Single(ui["visibility"]!.AsArray())!.GetValue<string>());
            var arguments = tool.ProtocolTool.InputSchema.TryGetProperty("properties", out JsonElement properties)
                ? properties.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToArray() : [];
            Assert.Equal(reviewTool switch
            {
                "workspace_flag_decide" => ["flagId", "verdict", "workspaceId"],
                "reviews_finding_detail" => ["findingId", "workspaceId"],
                "reviews_flag_detail" => ["flagId", "workspaceId"],
                "reviews_finding_comment_post" => ["body", "findingId", "operationKey", "placement", "revisionId", "workspaceId"],
                _ => new[] { "findingCursor", "flagCursor", "pageSize", "workspaceId" }
            }, arguments);
        }
        Assert.True((await Call(first, "open")).GetProperty("reviewsAvailable").GetBoolean());
        CallToolResult draft = await first.Client.CallToolAsync("create_workspace");
        Assert.True(draft.StructuredContent!.Value.GetProperty("reviewsAvailable").GetBoolean());
        Guid workspaceId = draft.StructuredContent.Value.GetProperty("draftId").GetGuid();
        var repositoryFolder = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(repositoryFolder);
        await Call(first, "launch", ("draftId", workspaceId), ("name", "Epic"),
            ("repositories", new[] { new { path = repositoryFolder, name = "Repository", shortKey = "repo" } }));
        JsonElement workspace = Assert.Single((await Call(first, "catalog")).GetProperty("workspaces").EnumerateArray());
        Guid repositoryId = Assert.Single(workspace.GetProperty("repositories").EnumerateArray()).GetProperty("id").GetGuid();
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
        if (withPullRequest)
        {
            registration["pullRequest"] = new
            {
                targetRepository = new { provider = "ado", organization = "https://dev.azure.com/example", nativeRepositoryId = "repo" },
                number = pullRequestNumber,
                webUrl = pullRequestUrl,
                sourceRefName = sourceBranch,
                observedAtUtc = DateTimeOffset.UtcNow
            };
        }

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
            INSERT INTO Flags (FlagId, RepositoryId, OwnerReference, RevisionId, RaisedBy, RaisedUtcTicks,
                RaisedOffsetMinutes, State, PullRequestId)
            SELECT 'reviewed-flag', RepositoryId, OwnerReference, InitialRevisionId, 'raiser', CreatedUtcTicks - 10000000, 0, 'Raised', PullRequestId
            FROM Findings;
            INSERT INTO FlagDisplayNumbers (FlagId) VALUES ('reviewed-flag');
            """;
        await command.ExecuteNonQueryAsync();

        JsonElement[] results = await Task.WhenAll(
            Call(first, "flag_decide", ("workspaceId", workspaceId), ("flagId", "reviewed-flag"), ("verdict", "Accepted")),
            Call(second, "flag_decide", ("workspaceId", workspaceId), ("flagId", "reviewed-flag"), ("verdict", "Accepted"))).WaitAsync(TimeSpan.FromSeconds(30));
        var findingId = results[0].GetProperty("findingId").GetString();
        Assert.False(string.IsNullOrWhiteSpace(findingId));
        Assert.Equal(findingId, results[1].GetProperty("findingId").GetString());

        command.CommandText = "SELECT count(*) FROM Findings";
        Assert.Equal(2L, await command.ExecuteScalarAsync());
        command.CommandText = """
            SELECT count(*) FROM FlagDecisions d JOIN Findings f
                ON f.FindingId = d.FindingId AND f.RepositoryId = d.RepositoryId
                AND f.InitialRevisionId = d.ReviewedRevisionId
            WHERE d.FlagId = 'reviewed-flag';
            """;
        Assert.Equal(1L, await command.ExecuteScalarAsync());
        JsonElement overview = await Call(first, "findings_list", ("workspaceId", workspaceId));
        JsonElement flag = Assert.Single(overview.GetProperty("flags").GetProperty("items").EnumerateArray());
        Assert.Equal(findingId, flag.GetProperty("decision").GetProperty("findingId").GetString());
        Assert.Equal("Accepted", flag.GetProperty("status").GetString());
        JsonElement[] findings = overview.GetProperty("findings").GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, findings.Length);
        Assert.All(findings.Append(flag), item =>
        {
            JsonElement scope = item.GetProperty("scope");
            Assert.Equal(registration["repositoryId"], scope.GetProperty("repositoryId").GetGuid());
            JsonElement pull = scope.GetProperty("pullRequest");
            if (withPullRequest)
            {
                Assert.Equal(pullRequestNumber, pull.GetProperty("number").GetInt64());
                Assert.Equal(pullRequestUrl, pull.GetProperty("url").GetString());
                Assert.Equal(sourceBranch, pull.GetProperty("branch").GetString());
            }
            else
            {
                Assert.Equal(JsonValueKind.Null, pull.ValueKind);
            }
        });

        command.CommandText = "UPDATE FlagDecisions SET ReviewedRevisionId = 'wrong-revision'";
        Assert.Equal(19, (await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => command.ExecuteNonQueryAsync())).SqliteErrorCode);
        command.CommandText = "UPDATE FlagDecisions SET RepositoryId = 'other-repository'";
        Assert.Equal(19, (await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => command.ExecuteNonQueryAsync())).SqliteErrorCode);
    }

    [Fact, Trait("Requirement", "workspace-scoped-review"), Trait("Requirement", "flag-registration-evidence")]
    public async Task FlagRegistration_PersistsSuppliedEvidenceOnlyInTheSelectedWorkspace()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog", capabilities: s_apps);
        (Guid Workspace, Guid Repository) first = await CreateWorkspace("First");
        (Guid Workspace, Guid Repository) second = await CreateWorkspace("Second");
        IList<McpClientTool> tools = await server.Client.ListToolsAsync();
        Tool tool = Assert.Single(tools, item => item.Name == "flags_register").ProtocolTool;
        var schema = tool.InputSchema.GetRawText();
        foreach (var field in new[] { "chainOfEvents", "reproductionReport", "Critical", "High", "Medium", "Low" })
        {
            Assert.Contains($"\"{field}\"", schema);
        }

        var request = new Dictionary<string, object?>
        {
            ["workspaceId"] = first.Workspace,
            ["repositoryId"] = first.Repository,
            ["flagId"] = "first-flag",
            ["title"] = "Retry drops the payload",
            ["shortDescription"] = "Retry leaves the job without its input.",
            ["raisedBy"] = "Review agent",
            ["evidence"] = new
            {
                codeExcerpts = new[] { new { id = "retry", reference = new { repositoryKey = "repo", commit = "source", path = "Queue.cs", lines = "3-4" }, text = "Retry();" } },
                chainOfEvents = new[] { new { description = "Retry rebuilds the job with empty input.", codeExcerptId = "retry" } },
                reproductionReport = new { plan = "Retry a job with input. Expect the same input.", executionRuns = new[] { new { outcome = "Reproduced", output = "Input was empty." } } }
            }
        };
        CallToolResult saved = await Register(request);
        Assert.False(saved.IsError == true, string.Join(" ", saved.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        Assert.Equal("Medium", saved.StructuredContent!.Value.GetProperty("severity").GetString());
        Assert.True(JsonElement.DeepEquals(saved.StructuredContent.Value, (await Register(request)).StructuredContent!.Value));
        Assert.True((await Register(new(request) { ["workspaceId"] = second.Workspace })).IsError);
        Assert.True((await Register(new(request) { ["flagId"] = "invalid-severity", ["severity"] = "major" })).IsError);

        var finding = new
        {
            operationKey = "second-finding",
            title = "Second workspace concern",
            shortDescription = "Review evidence.",
            ownerReference = "second",
            repositoryId = second.Repository,
            repositoryKey = "repo",
            revisionId = "second-revision",
            evidenceSchemaVersion = 1,
            severity = "High",
            reportBase64 = ""
        };
        await server.ActionJsonAsync("reviews.register", finding);
        JsonElement firstReview = await Call(server, "findings_list", ("workspaceId", first.Workspace));
        JsonElement flag = Assert.Single(firstReview.GetProperty("flags").GetProperty("items").EnumerateArray());
        Assert.False(flag.GetProperty("revision").TryGetProperty("evidence", out _));
        CallToolResult detailResult = await server.Client.CallToolAsync("reviews_flag_detail", new Dictionary<string, object?> { ["workspaceId"] = first.Workspace, ["flagId"] = "first-flag" });
        Assert.False(detailResult.IsError == true);
        JsonElement evidence = detailResult.StructuredContent!.Value.GetProperty("revision").GetProperty("evidence");
        Assert.Equal("retry", evidence.GetProperty("chainOfEvents")[0].GetProperty("codeExcerptId").GetString());
        Assert.Equal("Retry a job with input. Expect the same input.", evidence.GetProperty("reproduction").GetProperty("plan").GetString());
        Assert.Equal("Input was empty.", evidence.GetProperty("reproduction").GetProperty("runs")[0].GetProperty("output").GetString());
        Assert.Empty(firstReview.GetProperty("findings").GetProperty("items").EnumerateArray());
        JsonElement secondReview = await Call(server, "findings_list", ("workspaceId", second.Workspace));
        Assert.Empty(secondReview.GetProperty("flags").GetProperty("items").EnumerateArray());
        Assert.Single(secondReview.GetProperty("findings").GetProperty("items").EnumerateArray());
        CallToolResult crossScope = await server.Client.CallToolAsync("workspace_flag_decide",
            new Dictionary<string, object?> { ["workspaceId"] = second.Workspace, ["flagId"] = "first-flag", ["verdict"] = "Accepted" });
        Assert.True(crossScope.IsError);

        async Task<(Guid Workspace, Guid Repository)> CreateWorkspace(string name)
        {
            CallToolResult draft = await server.Client.CallToolAsync("create_workspace");
            Guid id = draft.StructuredContent!.Value.GetProperty("draftId").GetGuid();
            await Call(server, "launch", ("draftId", id), ("name", name),
                ("repositories", new[] { new { path = ServerProcess.Repository, name = "Repository", shortKey = "repo" } }));
            JsonElement workspace = Assert.Single((await Call(server, "catalog")).GetProperty("workspaces").EnumerateArray(),
                item => item.GetProperty("id").GetGuid() == id);
            return (id, Assert.Single(workspace.GetProperty("repositories").EnumerateArray()).GetProperty("id").GetGuid());
        }

        Task<CallToolResult> Register(Dictionary<string, object?> payload) =>
            server.Client.CallToolAsync("flags_register", new Dictionary<string, object?> { ["request"] = payload }).AsTask();
    }

    [Fact]
    public async Task Containment_RejectsSecondOwnersCyclesAndPartialMemberCreation()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("workspace,domain-driven-design", capabilities: s_apps);
        var context = Id(await Call(server, "context_create", ("input", Context("Ownership"))));
        var root = await Create("Root", "AggregateRoot");
        var other = await Create("Other", "AggregateRoot");
        var entity = await Create("Entity", "Entity");
        var a = await Create("A", "ValueObject");
        var b = await Create("B", "ValueObject");
        await SaveLink(root, "Owner", entity, "Contains");
        await SaveLink(root, "Shared", a, "Contains");
        await SaveLink(other, "Shared", a, "Contains");
        await SaveLink(a, "B", b, "Contains");
        await RejectLink(other, "Second owner", entity, "one containing definition");
        await RejectLink(b, "Cycle", a, "cycle");
        await RejectLink(a, "Self", a, "cycle");
        await RejectLink(a, "Entity", entity, "value object");
        await RejectLink(root, "Root child", other, "Aggregate roots");
        await SaveLink(other, "Reference", entity, "References");
        await SaveLink(b, "Back reference", a, "References");

        JsonElement before = await Call(server, "model_get");
        await Error(server, "member_create", "Aggregate roots", ("contextId", context), ("sourceId", root), ("role", "Invalid"), ("input", Concept("Invalid", "AggregateRoot")));
        await Error(server, "member_create", "role is already", ("contextId", context), ("sourceId", root), ("role", " Owner "), ("input", Concept("Duplicate role", "ValueObject")));
        await Error(server, "member_create", "name is already", ("contextId", context), ("sourceId", root), ("role", "Unused"), ("input", Concept("Entity", "Entity")));
        Assert.True(JsonElement.DeepEquals(before, await Call(server, "model_get")));

        async Task<string> Create(string name, string kind) =>
            Id(await Call(server, "concept_create", ("contextId", context), ("input", Concept(name, kind))));
        Task<JsonElement> SaveLink(string source, string role, string target, string kind) =>
            Call(server, "relationship_save", ("contextId", context), ("sourceId", source), ("input", Link(role, target, kind)));
        Task RejectLink(string source, string role, string target, string message) =>
            Error(server, "relationship_save", message, ("contextId", context), ("sourceId", source), ("input", Link(role, target, "Contains")));
    }

    [Fact]
    public async Task AppVisibilityDoesNotGrantWritePermission()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog,domain-driven-design",
            extra: new() { ["MCP_ALLOWED_ACTIONS"] = "workspace.read,domain-driven-design.read" }, capabilities: s_apps);
        JsonElement before = await Call(server, "model_get");
        await Error(server, "reviews_catalog", "not authorized", ("workspaceId", Guid.Empty));
        var identity = new { repository = new { provider = "ado", organization = "team", nativeRepositoryId = "repo" }, reference = "number:42" };
        CallToolResult denied = await server.Client.CallToolAsync("reviews_pull_request_review", new Dictionary<string, object?>
        {
            ["workspaceId"] = Guid.NewGuid(),
            ["repositoryId"] = Guid.NewGuid(),
            ["identity"] = identity
        });
        Assert.True(denied.IsError);
        Assert.Contains("not authorized", Assert.IsType<TextContentBlock>(Assert.Single(denied.Content)).Text);
        await Error(server, "context_create", "not authorized", ("input", Context("Denied")));
        await Error(server, "browse_folders", "not authorized");
        await Error(server, "launch", "not authorized", ("draftId", Guid.NewGuid()), ("name", "Denied"), ("repositories", Array.Empty<object>()));
        Assert.True(JsonElement.DeepEquals(before, await Call(server, "model_get")));
    }

    /// <summary>
    /// Retains admitted connector preferences across restarts while rejecting invalid and unauthorized edits without disclosing the token.
    /// </summary>
    /// <remarks>The organization rejection checks the supported address format. It does not depend on protocol-name casing in diagnostic prose or contact a provider.</remarks>
    [Fact]
    public async Task Settings_PersistAcrossRestartAndRejectInvalidEditsWithoutExposingTheToken()
    {
        var path = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".db");
        const string token = "settings-test-token";
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = path, ["EPIC_ADO_PAT"] = token };
        var style = "Use short sentences.\r\n".PadRight(1000, 'x');
        await using (ServerProcess server = await ServerProcess.StartAsync("workspace", extra: environment, capabilities: s_apps))
        {
            JsonElement initial = await Call(server, "settings_page_get", ("pageId", "connector.ado"));
            Assert.Equal(JsonValueKind.Null, initial.GetProperty("azureDevOpsOrganizationUrl").ValueKind);
            Assert.True(initial.GetProperty("azureDevOpsPatConfigured").GetBoolean());
            JsonElement saved = await Call(server, "settings_page_save", SettingsEdit("https://dev.azure.com/contoso", style));
            Assert.Equal(style, saved.GetProperty("azureDevOpsCommentWritingStyle").GetString());
            Assert.DoesNotContain(token, saved.GetRawText());
            await Error(server, "settings_page_save", "1000 characters", SettingsEdit("https://dev.azure.com/other", style + "x"));
            await Error(server, "settings_page_save", "dev.azure.com/{organization}", SettingsEdit("http://dev.azure.com/other", "Other"));
        }
        await using (ServerProcess reopened = await ServerProcess.StartAsync("workspace", extra: environment, capabilities: s_apps))
        {
            JsonElement saved = await Call(reopened, "settings_page_get", ("pageId", "connector.ado"));
            Assert.Equal("https://dev.azure.com/contoso", saved.GetProperty("azureDevOpsOrganizationUrl").GetString());
            Assert.Equal(style, saved.GetProperty("azureDevOpsCommentWritingStyle").GetString());
        }
        environment["MCP_ALLOWED_ACTIONS"] = "connector.ado.settings.read";
        await using ServerProcess readOnly = await ServerProcess.StartAsync("workspace", extra: environment, capabilities: s_apps);
        await Error(readOnly, "settings_page_save", "not authorized", SettingsEdit("https://dev.azure.com/other", "Denied"));
        Assert.Equal(style, (await Call(readOnly, "settings_page_get", ("pageId", "connector.ado"))).GetProperty("azureDevOpsCommentWritingStyle").GetString());
    }

    private static (string Name, object Value)[] SettingsEdit(string url, string style) => [("pageId", "connector.ado"),
        ("values", new { azureDevOpsOrganizationUrl = url, azureDevOpsCommentWritingStyle = style })];

    private static object Context(string name) => new { name, purpose = "Describe the boundary.", reviewStatus = "Draft", expectedVersion = 0 };
    private static object Concept(string name, string? kind) => new { name, definition = "Describe the definition.", kind, reviewStatus = "Draft", expectedVersion = 0 };
    private static object Field(string name, bool required) => new { name, dataType = "datetime", required, expectedVersion = 0 };
    private static object Link(string role, string targetId, string kind) => new { role, targetId, kind };
    private static string Id(JsonElement value) => value.GetProperty("id").GetString()!;

    private static async Task<JsonElement> Call(ServerProcess server, string operation, params (string Name, object Value)[] arguments)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        CallToolResult result = await server.Client.CallToolAsync((operation.StartsWith("reviews_", StringComparison.Ordinal) || operation.StartsWith("settings_", StringComparison.Ordinal)) ? operation : (operation.StartsWith("model_", StringComparison.Ordinal) || operation.StartsWith("context_", StringComparison.Ordinal) || operation.StartsWith("concept_", StringComparison.Ordinal) || operation.StartsWith("field_", StringComparison.Ordinal) || operation.StartsWith("member_", StringComparison.Ordinal) || operation.StartsWith("relationship_", StringComparison.Ordinal) ? "domain_driven_design_" : "workspace_") + operation,
            arguments.ToDictionary(pair => pair.Name, pair => (object?)pair.Value), cancellationToken: timeout.Token);
        Assert.False(result.IsError == true, string.Join(" ", result.Content.OfType<TextContentBlock>().Select(item => item.Text)));
        return result.StructuredContent!.Value;
    }

    private static async Task Error(ServerProcess server, string operation, string message, params (string Name, object Value)[] arguments)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        CallToolResult result = await server.Client.CallToolAsync((operation.StartsWith("reviews_", StringComparison.Ordinal) || operation.StartsWith("settings_", StringComparison.Ordinal)) ? operation : (operation.StartsWith("model_", StringComparison.Ordinal) || operation.StartsWith("context_", StringComparison.Ordinal) || operation.StartsWith("concept_", StringComparison.Ordinal) || operation.StartsWith("field_", StringComparison.Ordinal) || operation.StartsWith("member_", StringComparison.Ordinal) || operation.StartsWith("relationship_", StringComparison.Ordinal) ? "domain_driven_design_" : "workspace_") + operation,
            arguments.ToDictionary(pair => pair.Name, pair => (object?)pair.Value), cancellationToken: timeout.Token);
        Assert.True(result.IsError == true);
        Assert.Contains(message, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }
}
