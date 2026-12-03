using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Epic.Testing;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Process.Tests;

/// <summary>
/// Pins the published Workspace MCP contract through isolated host processes and fixture databases.
/// </summary>
[Trait("Requirement", "workspace-mcp-app")]
[Collection(PreparedPackagesCollection.Name)]
public sealed class WorkspaceAppTests
{
    private const string Uri = "ui://epic/workspace/v11/app.html";
    private static readonly ClientCapabilities s_apps = JsonSerializer.Deserialize<ClientCapabilities>(
        """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")!;

    [Fact]
    public async Task PublishedModule_AdvertisesViewAndReturnsTextToClientsWithoutApps()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("workspace");
        IList<McpClientTool> tools = await server.Client.ListToolsAsync();
        McpClientTool open = Assert.Single(tools, tool => tool.Name == "epic_open");
        Assert.Equal("Open Epic", open.ProtocolTool.Title);
        JsonNode ui = open.ProtocolTool.Meta!["ui"]!;
        Assert.Equal(Uri, ui["resourceUri"]!.GetValue<string>());
        Assert.Equal(new[] { "model", "app" }, ui["visibility"]!.AsArray().Select(value => value!.GetValue<string>()));
        JsonNode? entrypoint = Assert.Single(open.ProtocolTool.Meta!["openai/ui"]!["entrypoints"]!.AsArray());
        Assert.Equal("thread", entrypoint!["type"]!.GetValue<string>());
        McpClientTool create = Assert.Single(tools, tool => tool.Name == "create_workspace");
        Assert.Null(create.ProtocolTool.Meta?["openai/ui"]);
        JsonNode createUi = create.ProtocolTool.Meta!["ui"]!;
        Assert.Equal(Uri, createUi["resourceUri"]!.GetValue<string>());
        Assert.Contains("model", createUi["visibility"]!.AsArray().Select(value => value!.GetValue<string>()));
        Assert.Contains("app", createUi["visibility"]!.AsArray().Select(value => value!.GetValue<string>()));
        Assert.Contains("create_workspace", server.Client.ServerInstructions!);
        Assert.Contains("open_work_item", server.Client.ServerInstructions!);
        Assert.DoesNotContain(tools, tool => tool.Name == "workspace_work_item_read");
        foreach (var reviewTool in new[] { "workspace_findings_list", "workspace_flag_decide", "reviews_finding_detail", "reviews_flag_detail", "reviews_finding_comment_post",
            "reviews_finding_issue_target", "reviews_finding_issue_open" })
        {
            Assert.DoesNotContain(tools, tool => tool.Name == reviewTool);
            McpProtocolException error = await Assert.ThrowsAsync<McpProtocolException>(() => server.Client.CallToolAsync(reviewTool).AsTask());
            Assert.Equal(McpErrorCode.InvalidParams, error.ErrorCode);
            Assert.Contains($"Unknown tool: '{reviewTool}'", error.Message, StringComparison.Ordinal);
        }
        McpClientTool workItem = Assert.Single(tools, tool => tool.Name == "open_work_item");
        Assert.Null(workItem.ProtocolTool.Meta?["ui"]);
        foreach (McpClientTool? tool in tools.Where(tool => tool.Name is not ("epic_open" or "workspace_open" or "create_workspace" or "open_work_item" or "workspace_catalog" or "workspace_context_resolve" or "workspace_context_link" or "workspace_context_unlink")))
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
        Assert.Equal("Epic", resource.Title);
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
        var root = Path.Combine(PreparedPackages.WorkRoot, $"workspace-setup-{Guid.NewGuid():N}");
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

    [Theory, InlineData(false), InlineData(true)]
    [Trait("Requirement", "flag-decision-provenance"), Trait("Requirement", "finding-pull-request-link")]
    public async Task FlagAcceptance_CommitsOneFindingAndReturnsItOnConcurrentReplay(bool withPullRequest)
    {
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = path };
        await using ServerProcess first = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog", extra: environment, capabilities: s_apps);
        await using ServerProcess second = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog", extra: environment, capabilities: s_apps);
        IList<McpClientTool> tools = await first.Client.ListToolsAsync();
        foreach (var reviewTool in new[] { "workspace_findings_list", "workspace_flag_decide", "reviews_finding_detail", "reviews_flag_detail", "reviews_finding_comment_post",
            "reviews_finding_issue_target", "reviews_finding_issue_open" })
        {
            McpClientTool tool = Assert.Single(tools, tool => tool.Name == reviewTool);
            JsonNode ui = tool.ProtocolTool.Meta!["ui"]!;
            Assert.Equal(Uri, ui["resourceUri"]!.GetValue<string>());
            Assert.Equal("app", Assert.Single(ui["visibility"]!.AsArray())!.GetValue<string>());
            var arguments = tool.ProtocolTool.InputSchema.TryGetProperty("properties", out JsonElement properties)
                ? properties.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToArray() : [];
            Assert.Equal(reviewTool switch
            {
                "workspace_flag_decide" => ["expectedRevisionId", "flagId", "verdict", "workspaceId"],
                "reviews_finding_detail" => ["findingId", "workspaceId"],
                "reviews_flag_detail" => ["flagId", "workspaceId"],
                "reviews_finding_comment_post" => ["body", "findingId", "operationKey", "placement", "revisionId", "workspaceId"],
                "reviews_finding_issue_target" => ["findingId", "workspaceId"],
                "reviews_finding_issue_open" => ["body", "confirmedVisibility", "findingId", "operationKey", "revisionId", "title", "workspaceId"],
                _ => new[] { "findingCursor", "flagCursor", "pageSize", "workspaceId" }
            }, arguments);
        }
        Assert.True((await Call(first, "open")).GetProperty("reviewsAvailable").GetBoolean());
        CallToolResult draft = await first.Client.CallToolAsync("create_workspace");
        Assert.True(draft.StructuredContent!.Value.GetProperty("reviewsAvailable").GetBoolean());
        Guid workspaceId = draft.StructuredContent.Value.GetProperty("draftId").GetGuid();
        var repositoryFolder = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid().ToString("N"));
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
            INSERT INTO Flags (FlagId, RepositoryId, OwnerReference, RevisionId, RaisedBy, RaisedUtc, State, PullRequestId)
            SELECT 'reviewed-flag', RepositoryId, OwnerReference, InitialRevisionId, 'raiser', CreatedUtc - 10000000, 'Raised', PullRequestId
            FROM Findings;
            INSERT INTO FlagDisplayNumbers (FlagId) VALUES ('reviewed-flag');
            """;
        await command.ExecuteNonQueryAsync();

        JsonElement reviewed = await Call(first, "reviews_flag_detail", ("workspaceId", workspaceId), ("flagId", "reviewed-flag"));
        string expectedRevisionId = reviewed.GetProperty("revision").GetProperty("id").GetString()!;
        Assert.Equal("source-revision", expectedRevisionId);
        JsonElement[] results = await Task.WhenAll(
            Call(first, "flag_decide", ("workspaceId", workspaceId), ("flagId", "reviewed-flag"), ("expectedRevisionId", expectedRevisionId), ("verdict", "Accepted")),
            Call(second, "flag_decide", ("workspaceId", workspaceId), ("flagId", "reviewed-flag"), ("expectedRevisionId", expectedRevisionId), ("verdict", "Accepted"))).WaitAsync(TimeSpan.FromSeconds(30));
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
        JsonElement requestSchema = tool.InputSchema.GetProperty("properties").GetProperty("request");
        string?[] required = [.. requestSchema.GetProperty("required").EnumerateArray().Select(property => property.GetString())];
        Assert.Contains("commit", required);
        Assert.DoesNotContain("branch", required);
        var schema = tool.InputSchema.GetRawText();
        foreach (var field in new[] { "branch", "commit", "chainOfEvents", "reproductionReport", "Critical", "High", "Medium", "Low" })
        {
            Assert.Contains($"\"{field}\"", schema);
        }

        const string branch = "feature/retry";
        const string commit = "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207";
        var request = new Dictionary<string, object?>
        {
            ["branch"] = branch,
            ["commit"] = commit,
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
        DateTimeOffset registrationStarted = DateTimeOffset.UtcNow;
        CallToolResult saved = await Register(request);
        Assert.False(saved.IsError == true, string.Join(" ", saved.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        Assert.Equal("Medium", saved.StructuredContent!.Value.GetProperty("severity").GetString());
        Assert.True(JsonElement.DeepEquals(saved.StructuredContent.Value, (await Register(request)).StructuredContent!.Value));
        Assert.True((await Register(new(request) { ["workspaceId"] = second.Workspace })).IsError);
        Assert.True((await Register(new(request) { ["flagId"] = "invalid-severity", ["severity"] = "major" })).IsError);
        var detached = new Dictionary<string, object?>(request) { ["flagId"] = "detached", ["commit"] = commit.ToUpperInvariant() };
        detached.Remove("branch");
        Assert.False((await Register(detached)).IsError == true);
        Assert.True((await Register(new(request) { ["flagId"] = "head-branch", ["branch"] = "HEAD" })).IsError);
        Assert.True((await Register(new(request) { ["flagId"] = "blank-branch", ["branch"] = " " })).IsError);
        var noCommit = new Dictionary<string, object?>(request) { ["flagId"] = "missing-commit" };
        noCommit.Remove("commit");
        Assert.True((await Register(noCommit)).IsError);
        Assert.True((await Register(new(request) { ["flagId"] = "unpinned", ["commit"] = "HEAD" })).IsError);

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
        JsonElement[] flags = [.. firstReview.GetProperty("flags").GetProperty("items").EnumerateArray()];
        Assert.Equal(2, flags.Length);
        JsonElement flag = Assert.Single(flags, item => item.GetProperty("id").GetString() == "first-flag");
        JsonElement detachedFlag = Assert.Single(flags, item => item.GetProperty("id").GetString() == "detached");
        Assert.False(flag.GetProperty("revision").TryGetProperty("evidence", out _));
        Assert.Equal(branch, flag.GetProperty("source").GetProperty("branch").GetString());
        Assert.Equal(commit, flag.GetProperty("source").GetProperty("commit").GetString());
        Assert.Equal(JsonValueKind.Null, detachedFlag.GetProperty("source").GetProperty("branch").ValueKind);
        Assert.Equal(commit, detachedFlag.GetProperty("source").GetProperty("commit").GetString());
        Assert.InRange(flag.GetProperty("raisedBy").GetProperty("raisedAt").GetDateTimeOffset(), registrationStarted, DateTimeOffset.UtcNow);
        CallToolResult detailResult = await server.Client.CallToolAsync("reviews_flag_detail", new Dictionary<string, object?> { ["workspaceId"] = first.Workspace, ["flagId"] = "first-flag" });
        Assert.False(detailResult.IsError == true);
        JsonElement detail = detailResult.StructuredContent!.Value;
        Assert.True(JsonElement.DeepEquals(flag, detail.GetProperty("summary")));
        JsonElement evidence = detail.GetProperty("revision").GetProperty("evidence");
        Assert.Equal("retry", evidence.GetProperty("chainOfEvents")[0].GetProperty("codeExcerptId").GetString());
        Assert.Equal("Retry a job with input. Expect the same input.", evidence.GetProperty("reproduction").GetProperty("plan").GetString());
        Assert.Equal("Input was empty.", evidence.GetProperty("reproduction").GetProperty("runs")[0].GetProperty("output").GetString());
        Assert.Empty(firstReview.GetProperty("findings").GetProperty("items").EnumerateArray());
        JsonElement secondReview = await Call(server, "findings_list", ("workspaceId", second.Workspace));
        Assert.Empty(secondReview.GetProperty("flags").GetProperty("items").EnumerateArray());
        Assert.Single(secondReview.GetProperty("findings").GetProperty("items").EnumerateArray());
        CallToolResult crossScope = await server.Client.CallToolAsync("workspace_flag_decide",
            new Dictionary<string, object?> { ["workspaceId"] = second.Workspace, ["flagId"] = "first-flag", ["expectedRevisionId"] = "flag-first-flag", ["verdict"] = "Accepted" });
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

    /// <summary>
    /// The published fixture host persists the verified identity, SHA and browser URL through the production Flag tool.
    /// </summary>
    [Fact, Trait("Requirement", "BR-REVIEW-PROVENANCE")]
    public async Task CallToolAsync_PublishedFixtureVerifiesHostedCommit_PersistsHostedFlagSource()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog", ServerProcess.FixtureRoot,
            extra: new() { ["EPIC_FIXTURE"] = "hosted-flag-source", ["EPIC_PROVIDER_CREDENTIAL_SCOPES"] = null }, seedCatalog: true);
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

        CallToolResult result = await server.Client.CallToolAsync("flags_register",
            new Dictionary<string, object?> { ["request"] = request }, cancellationToken: token);

        Assert.False(result.IsError == true, string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        Assert.Equal(flagId, result.StructuredContent!.Value.GetProperty("id").GetString());
        string database = Path.ChangeExtension(server.ShutdownPath, ".db");
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadOnly }.ToString());
        await db.OpenAsync(token);
        await using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT SourceBranch, SourceCommit, SourceHostedRepositoryJson FROM Flags WHERE FlagId = $flag";
        command.Parameters.AddWithValue("$flag", flagId);
        await using SqliteDataReader row = await command.ExecuteReaderAsync(token);
        Assert.True(await row.ReadAsync(token));
        Assert.Equal(branch, row.GetString(0));
        Assert.Equal(commit, row.GetString(1));
        Assert.Equal("""{"Provider":"github","Organization":"https://github.com/fixture-owner","NativeRepositoryId":"784","ServiceUrl":"https://github.com/","CommitUrl":"https://github.com/fixture-owner/queue/commit/a123456789012345678901234567890123456789"}""",
            row.GetString(2));
        Assert.False(await row.ReadAsync(token));
    }

    [Fact]
    public async Task AppVisibilityDoesNotGrantWritePermission()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace,workspace-catalog",
            extra: new() { ["MCP_ALLOWED_ACTIONS"] = "workspace.read" }, capabilities: s_apps);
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
        await Error(server, "browse_folders", "not authorized");
        await Error(server, "launch", "not authorized", ("draftId", Guid.NewGuid()), ("name", "Denied"), ("repositories", Array.Empty<object>()));
    }

    /// <summary>
    /// Retains admitted connector preferences across restarts while rejecting invalid and unauthorized edits without disclosing the token.
    /// </summary>
    /// <remarks>The organization rejection checks the supported address format. It does not depend on protocol-name casing in diagnostic prose or contact a provider.</remarks>
    [Fact]
    public async Task Settings_PersistAcrossRestartAndRejectInvalidEditsWithoutExposingTheToken()
    {
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");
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

    private static async Task<JsonElement> Call(ServerProcess server, string operation, params (string Name, object Value)[] arguments)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        CallToolResult result = await server.Client.CallToolAsync((operation.StartsWith("reviews_", StringComparison.Ordinal) || operation.StartsWith("settings_", StringComparison.Ordinal)) ? operation : "workspace_" + operation,
            arguments.ToDictionary(pair => pair.Name, pair => (object?)pair.Value), cancellationToken: timeout.Token);
        Assert.False(result.IsError == true, string.Join(" ", result.Content.OfType<TextContentBlock>().Select(item => item.Text)));
        return result.StructuredContent!.Value;
    }

    private static async Task Error(ServerProcess server, string operation, string message, params (string Name, object Value)[] arguments)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        CallToolResult result = await server.Client.CallToolAsync((operation.StartsWith("reviews_", StringComparison.Ordinal) || operation.StartsWith("settings_", StringComparison.Ordinal)) ? operation : "workspace_" + operation,
            arguments.ToDictionary(pair => pair.Name, pair => (object?)pair.Value), cancellationToken: timeout.Token);
        Assert.True(result.IsError == true);
        Assert.Contains(message, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }
}
