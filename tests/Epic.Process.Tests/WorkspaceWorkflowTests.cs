using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Testing;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

[ParallelGroup("Application")]
[ClassDataSource<ApplicationHost>(Shared = SharedType.PerTestSession)]
public sealed class WorkspaceWorkflowTests(ApplicationHost host)
{
    private McpClient Sut => host.Server.Client;

    [Test]
    [Arguments("index")]
    [Arguments("designer")]
    [EpicRequirement("designer-linked-workspace")]
    public async Task OpenEpic_UsesTheWorkspaceLinkedToTheThread(string module, CancellationToken cancellationToken)
    {
        // Arrange
        var context = new { authority = "workflow-tests", threadId = Guid.NewGuid().ToString(), projectId = Guid.NewGuid().ToString() };
        var link = new Dictionary<string, object?> { ["workspaceId"] = CatalogSeed.Workspace, ["context"] = context, ["scope"] = "thread" };
        CallToolResult linked = await Sut.CallToolAsync("workspace_context_link", link, cancellationToken: cancellationToken);
        await Assert.That(linked.IsError).IsNotEqualTo(true);

        // Act
        var args = new Dictionary<string, object?> { ["module"] = module, ["context"] = context };
        CallToolResult opened = await Sut.CallToolAsync("epic_open", args, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(opened.StructuredContent!.Value.GetProperty("workspaceId").GetGuid()).IsEqualTo(CatalogSeed.Workspace);
    }

    [Test, Property("Requirement", "workspace-context-links")]
    public async Task OpenWorkspace_HonorsExplicitContextAndKeepsMetadataFromDifferentAccountsSeparate(CancellationToken cancellationToken)
    {
        // Arrange
        Guid workspace = CatalogSeed.Workspace;
        string project = Guid.NewGuid().ToString();
        CallToolResult draft = await Sut.CallToolAsync("workspace_create", cancellationToken: cancellationToken);
        Guid secondWorkspace = draft.StructuredContent!.Value.GetProperty("draftId").GetGuid();
        CallToolResult launched = await Sut.CallToolAsync("workspace_launch", new Dictionary<string, object?>
        {
            ["draftId"] = secondWorkspace,
            ["name"] = "Second metadata workspace",
            ["repositories"] = Array.Empty<object>()
        }, cancellationToken: cancellationToken);
        await Assert.That(launched.IsError).IsNotEqualTo(true);
        await Assert.That(launched.StructuredContent!.Value.GetProperty("id").GetGuid()).IsEqualTo(secondWorkspace);
        JsonObject Portable(string thread) => new()
        {
            ["epic/context"] = new JsonObject { ["authority"] = "portable/account", ["projectId"] = project, ["threadId"] = thread }
        };
        JsonObject Account(string subject) => new()
        {
            ["openai/organization"] = "organization",
            ["openai/session"] = project,
            ["openai/subject"] = subject
        };
        async Task<JsonElement> Call(string name, JsonObject metadata, Dictionary<string, object?>? arguments = null)
        {
            CallToolResult result = await Sut.CallToolAsync(new CallToolRequestParams
            {
                Name = name,
                Meta = metadata,
                Arguments = arguments?.ToDictionary(pair => pair.Key, pair => JsonSerializer.SerializeToElement(pair.Value))
            }, cancellationToken);
            return result.StructuredContent!.Value;
        }
        await Call("workspace_context_link", Portable("anchor"), new() { ["workspaceId"] = workspace });
        await Call("workspace_context_link", Account("first-user"), new() { ["workspaceId"] = workspace });

        // Act
        JsonElement inherited = await Call("workspace_open", Portable("inherited"));
        JsonElement overridden = await Call("workspace_open", Portable("inherited"), new()
        {
            ["context"] = new { authority = "another/account", threadId = "inherited", projectId = project }
        });
        JsonElement owner = await Call("workspace_open", Account("first-user"));
        JsonElement other = await Call("workspace_open", Account("second-user"));

        // Assert
        await Assert.That(inherited.GetProperty("workspace").GetProperty("id").GetGuid()).IsEqualTo(workspace);
        await Assert.That(inherited.GetProperty("selectionSource").GetString()).IsEqualTo("project");
        await Assert.That(overridden.GetProperty("workspace").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(owner.GetProperty("workspace").GetProperty("id").GetGuid()).IsEqualTo(workspace);
        await Assert.That(owner.GetProperty("selectionSource").GetString()).IsEqualTo("thread");
        await Assert.That(other.GetProperty("workspace").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(other.GetProperty("context").GetProperty("projectId").ValueKind).IsEqualTo(JsonValueKind.Null);
    }

    private const string RecentModules = "workspace,index,designer";
    private const string RecentAccount = "workflow/account";
    private static readonly Lazy<Task<RecentSelections>> s_recentSelections = new(SeedRecentSelectionsAsync);

    /// <summary>
    /// A database in which the account selected <paramref name="Second"/> last and the installation the seeded workspace.
    /// </summary>
    private sealed record RecentSelections(string Database, Guid Second)
    {
        internal Dictionary<string, string?> Environment() => new() { ["EPIC_DATABASE"] = Database };
    }

    // A writable host registers a second workspace and saves both selections, then stops. Every case reads after that restart.
    private static async Task<RecentSelections> SeedRecentSelectionsAsync()
    {
        var seed = new RecentSelections(Path.Combine(PreparedPackages.WorkRoot, $"workspace-recent-{Guid.NewGuid():N}.db"), Guid.NewGuid());
        var chooser = new { authority = RecentAccount, threadId = "chooser" };
        await using ServerProcess writable = await ServerProcess.StartAsync(RecentModules, extra: seed.Environment(), seedCatalog: true,
            capabilities: ServerProcess.AppsClient);
        Guid second = (await ReadAsync(writable.Client, "workspace_create", new(), CancellationToken.None)).GetProperty("draftId").GetGuid();
        await ReadAsync(writable.Client, "workspace_launch",
            new() { ["draftId"] = second, ["name"] = "Recently opened", ["repositories"] = Array.Empty<object>() }, CancellationToken.None);
        await ReadAsync(writable.Client, "workspace_remember", new() { ["workspaceId"] = CatalogSeed.Workspace }, CancellationToken.None);
        await ReadAsync(writable.Client, "workspace_remember", new() { ["workspaceId"] = CatalogSeed.Workspace, ["context"] = chooser }, CancellationToken.None);
        await ReadAsync(writable.Client, "workspace_remember", new() { ["workspaceId"] = second, ["context"] = chooser }, CancellationToken.None);
        return seed with { Second = second };
    }

    private static async Task<JsonElement> ReadAsync(McpClient client, string tool, Dictionary<string, object?> arguments, CancellationToken cancellationToken)
    {
        CallToolResult result = await client.CallToolAsync(tool, arguments, cancellationToken: cancellationToken);
        await Assert.That(result.IsError).IsNotEqualTo(true);
        return result.StructuredContent!.Value;
    }

    [Test, Property("Requirement", "workspace-recent-selection")]
    [Arguments("workspace")]
    [Arguments("index")]
    [Arguments("designer")]
    public async Task OpenEpic_UnlinkedChatAfterRestart_RestoresTheLastSelectionOfItsAccount(string module, CancellationToken cancellationToken)
    {
        // Arrange
        RecentSelections seed = await s_recentSelections.Value;
        await using ServerProcess restarted = await ServerProcess.StartAsync(RecentModules, extra: seed.Environment(), capabilities: ServerProcess.AppsClient, cancellationToken: cancellationToken);
        var chat = new { authority = RecentAccount, threadId = "new-chat-" + module };

        // Act
        JsonElement launch = await ReadAsync(restarted.Client, "epic_open", new() { ["module"] = module, ["context"] = chat }, cancellationToken);

        // Assert
        JsonElement selection = module == "workspace" ? launch.GetProperty("workspaceEntry") : launch;
        JsonElement id = module == "workspace" ? selection.GetProperty("workspace").GetProperty("id") : selection.GetProperty("workspaceId");
        await Assert.That(id.GetGuid()).IsEqualTo(seed.Second);
        await Assert.That(selection.GetProperty("selectionSource").GetString()).IsEqualTo("recent");

        // Restoring links nothing: the chat still resolves to no workspace.
        JsonElement link = await ReadAsync(restarted.Client, "workspace_context_resolve", new() { ["context"] = chat }, cancellationToken);
        await Assert.That(link.GetProperty("workspaceId").ValueKind).IsEqualTo(JsonValueKind.Null);
    }

    /// <summary>
    /// A host that supplies no context gets the selection of the installation, and another account gets none.
    /// </summary>
    [Test, Property("Requirement", "workspace-recent-selection")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OpenEpic_NoContextOrAnotherAccount_DoesNotRestoreTheSelectionOfThisAccount(bool otherAccount, CancellationToken cancellationToken)
    {
        // Arrange
        RecentSelections seed = await s_recentSelections.Value;
        await using ServerProcess restarted = await ServerProcess.StartAsync(RecentModules, extra: seed.Environment(), capabilities: ServerProcess.AppsClient, cancellationToken: cancellationToken);
        Dictionary<string, object?> arguments = new() { ["module"] = "index" };
        if (otherAccount)
        {
            arguments["context"] = new { authority = "workflow/another-account", threadId = "new-chat" };
        }

        // Act
        JsonElement launch = await ReadAsync(restarted.Client, "epic_open", arguments, cancellationToken);

        // Assert
        if (otherAccount)
        {
            await Assert.That(launch.GetProperty("workspaceId").ValueKind).IsEqualTo(JsonValueKind.Null);
            await Assert.That(launch.GetProperty("selectionSource").ValueKind).IsEqualTo(JsonValueKind.Null);
            return;
        }

        await Assert.That(launch.GetProperty("workspaceId").GetGuid()).IsEqualTo(CatalogSeed.Workspace);
        await Assert.That(launch.GetProperty("selectionSource").GetString()).IsEqualTo("recent");
    }

    [Test, Property("Requirement", "workspace-recent-selection"), Property("Requirement", "workspace-context-links")]
    [Arguments("project")]
    [Arguments("thread")]
    [Arguments("explicit")]
    public async Task OpenEpic_LinkedOrNamedWorkspace_WinsOverTheLastSelection(string source, CancellationToken cancellationToken)
    {
        // Arrange
        RecentSelections seed = await s_recentSelections.Value;
        await using ServerProcess restarted = await ServerProcess.StartAsync(RecentModules, extra: seed.Environment(), capabilities: ServerProcess.AppsClient, cancellationToken: cancellationToken);
        string unique = Guid.NewGuid().ToString("N");
        var chat = new { authority = RecentAccount, threadId = "chat-" + unique, projectId = "project-" + unique };
        Dictionary<string, object?> arguments = new() { ["module"] = "index", ["context"] = chat };
        if (source == "explicit")
        {
            arguments["workspaceId"] = CatalogSeed.Workspace;
        }
        else
        {
            object linked = source == "project" ? new { chat.authority, chat.projectId } : chat;
            await ReadAsync(restarted.Client, "workspace_context_link",
                new() { ["workspaceId"] = CatalogSeed.Workspace, ["context"] = linked, ["scope"] = source }, cancellationToken);
        }

        // Act
        JsonElement launch = await ReadAsync(restarted.Client, "epic_open", arguments, cancellationToken);

        // Assert
        await Assert.That(launch.GetProperty("workspaceId").GetGuid()).IsEqualTo(CatalogSeed.Workspace);
        await Assert.That(launch.GetProperty("selectionSource").GetString()).IsEqualTo(source);
    }

    /// <summary>
    /// The account selected a workspace this host may not open. The host says nothing about it and opens its only workspace.
    /// </summary>
    [Test, Property("Requirement", "workspace-recent-selection")]
    public async Task OpenEpic_HostLimitedToOneWorkspace_OpensItAsTheImplicitChoice(CancellationToken cancellationToken)
    {
        // Arrange
        RecentSelections seed = await s_recentSelections.Value;
        Dictionary<string, string?> environment = seed.Environment();
        environment["MCP_ALLOWED_WORKSPACES"] = CatalogSeed.Workspace.ToString("D");
        await using ServerProcess limited = await ServerProcess.StartAsync(RecentModules, extra: environment, capabilities: ServerProcess.AppsClient, cancellationToken: cancellationToken);
        var chat = new { authority = RecentAccount, threadId = "limited-chat" };

        // Act
        JsonElement launch = await ReadAsync(limited.Client, "epic_open", new() { ["module"] = "index", ["context"] = chat }, cancellationToken);

        // Assert
        await Assert.That(launch.GetProperty("workspaceId").GetGuid()).IsEqualTo(CatalogSeed.Workspace);
        await Assert.That(launch.GetProperty("selectionSource").ValueKind).IsEqualTo(JsonValueKind.Null);
    }

    [Test, Property("Requirement", "workspace-recent-selection")]
    public async Task Remember_ReadOnlyHost_IsRefusedAndTheHostStillRestoresTheSavedSelection(CancellationToken cancellationToken)
    {
        // Arrange
        RecentSelections seed = await s_recentSelections.Value;
        Dictionary<string, string?> environment = seed.Environment();
        environment["MCP_ALLOWED_ACTIONS"] = "workspace.read";
        await using ServerProcess readOnly = await ServerProcess.StartAsync("workspace", extra: environment, capabilities: ServerProcess.AppsClient, cancellationToken: cancellationToken);
        var chat = new { authority = RecentAccount, threadId = "read-only-chat" };

        // Act
        CallToolResult refused = await readOnly.Client.CallToolAsync("workspace_remember",
            new Dictionary<string, object?> { ["workspaceId"] = CatalogSeed.Workspace, ["context"] = chat }, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(refused.IsError).IsTrue();
        await Assert.That(refused.Meta?["epic/writeOutcome"]?.GetValue<string>()).IsEqualTo("Rejected");
        JsonElement entry = (await ReadAsync(readOnly.Client, "epic_open", new() { ["context"] = chat }, cancellationToken)).GetProperty("workspaceEntry");
        await Assert.That(entry.GetProperty("workspace").GetProperty("id").GetGuid()).IsEqualTo(seed.Second);
        await Assert.That(entry.GetProperty("selectionSource").GetString()).IsEqualTo("recent");
    }

    /// <summary>
    /// The fallback is optional: a launch opens without it, and the operator finds the cause on standard error.
    /// </summary>
    [Test, Property("Requirement", "workspace-recent-selection"), Property("Requirement", "failure-tracing-tools")]
    public async Task OpenEpic_UnreadableLastSelection_OpensWithoutItAndTracesTheCause(CancellationToken cancellationToken)
    {
        // Arrange
        // The table is renamed, so this case has its own database.
        RecentSelections seed = await SeedRecentSelectionsAsync();
        await using ServerProcess restarted = await ServerProcess.StartAsync(RecentModules, extra: seed.Environment(), capabilities: ServerProcess.AppsClient, cancellationToken: cancellationToken);
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = seed.Database, Pooling = false }.ToString()))
        {
            await connection.OpenAsync(cancellationToken);
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE WorkspaceRecentSelections RENAME TO UnavailableWorkspaceRecentSelections";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        // Act
        JsonElement launch = await ReadAsync(restarted.Client, "epic_open",
            new() { ["module"] = "workspace", ["context"] = new { authority = RecentAccount, threadId = "new-chat" } }, cancellationToken);

        // Assert
        await Assert.That(launch.GetProperty("workspaceEntry").GetProperty("workspace").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(launch.GetProperty("workspaceEntry").GetProperty("workspaces").GetArrayLength()).IsEqualTo(2);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        string[] logs;
        while ((logs = restarted.Errors.Where(line => line.Contains("\"EventId\":3102", StringComparison.Ordinal)).ToArray()).Length == 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), deadline.Token);
        }

        string line = await Assert.That(logs).HasSingleItem();
        using var parsed = JsonDocument.Parse(line);
        await Assert.That(parsed.RootElement.GetProperty("LogLevel").GetString()).IsEqualTo("Warning");
        await Assert.That(parsed.RootElement.GetProperty("Exception").GetString()!).Contains("WorkspaceStorageException").And.Contains("SqliteException");
    }

    [Test, Property("Requirement", "workspace-scoped-review"), Property("Requirement", "flag-registration-evidence")]
    public async Task RegisterFlag_KeepsTheEvidenceInItsWorkspace(CancellationToken cancellationToken)
    {
        // Arrange
        // Keep the populated feed independent of other cases that use the shared Application host.
        await using ServerProcess server = await ServerProcess.StartAsync("workspace,reviews,workspace-catalog", seedCatalog: true,
            capabilities: ServerProcess.AppsClient, cancellationToken: cancellationToken);
        McpClient client = server.Client;
        const string flag = "workflow-retry";
        var request = new
        {
            workspaceId = CatalogSeed.Workspace,
            repositoryId = CatalogSeed.Repository,
            flagId = flag,
            branch = "feature/retry",
            commit = "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207",
            title = "Retry loses the payload",
            shortDescription = "Retry starts with empty input.",
            raisedBy = "Reviewer",
            evidence = new
            {
                codeExcerpts = new[] { new { id = "retry", reference = new { repositoryKey = "repo", commit = "source", path = "Queue.cs", lines = "3-4" }, text = "Retry();" } },
                chainOfEvents = new[] { new { description = "The job starts without its payload.", codeExcerptId = "retry" } },
                reproductionReport = new { plan = "Retry with a payload.", executionRuns = new[] { new { outcome = "Reproduced", output = "Input was empty." } } }
            }
        };
        CallToolResult draft = await client.CallToolAsync("workspace_create", cancellationToken: cancellationToken);
        Guid other = draft.StructuredContent!.Value.GetProperty("draftId").GetGuid();
        CallToolResult launched = await client.CallToolAsync("workspace_launch", new Dictionary<string, object?>
        {
            ["draftId"] = other,
            ["name"] = "Unrelated workspace",
            ["repositories"] = Array.Empty<object>()
        }, cancellationToken: cancellationToken);

        // Act
        CallToolResult saved = await client.CallToolAsync("reviews_flag_register", new Dictionary<string, object?> { ["request"] = request }, cancellationToken: cancellationToken);
        CallToolResult detail = await client.CallToolAsync("reviews_flag_detail",
            new Dictionary<string, object?> { ["workspaceId"] = CatalogSeed.Workspace, ["flagId"] = flag }, cancellationToken: cancellationToken);
        CallToolResult unrelated = await client.CallToolAsync("reviews_findings_list",
            new Dictionary<string, object?> { ["workspaceId"] = other }, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(launched.IsError).IsNotEqualTo(true);
        await Assert.That(saved.IsError).IsNotEqualTo(true);
        await Assert.That(detail.IsError).IsNotEqualTo(true);
        await Assert.That(unrelated.IsError).IsNotEqualTo(true);
        Dictionary<string, string> generated = new();
        JsonElement flagDetail = detail.StructuredContent!.Value;
        generated.Add(flagDetail.GetProperty("revision").GetProperty("id").GetString()!, "flag-revision");
        generated.Add(flagDetail.GetProperty("summary").GetProperty("displayId").GetString()!, "FLG-0001");
        await WebPayload.MatchAsync("reviews_flag_detail", "raised", detail, cancellationToken, value => WebPayload.Normalize(value, generated));
        JsonElement evidence = detail.StructuredContent!.Value.GetProperty("revision").GetProperty("evidence");
        await Assert.That(evidence.GetProperty("chainOfEvents")[0].GetProperty("codeExcerptId").GetString()).IsEqualTo("retry");
        await Assert.That(evidence.GetProperty("reproduction").GetProperty("runs")[0].GetProperty("output").GetString()).IsEqualTo("Input was empty.");
        await Assert.That(unrelated.StructuredContent!.Value.GetProperty("flags").GetProperty("items").EnumerateArray()).IsEmpty();
        string revisionId = flagDetail.GetProperty("revision").GetProperty("id").GetString()!;
        JsonElement decision = await WebPayload.CaptureAsync(client, "reviews_flag_decide", "accepted", new()
        {
            ["workspaceId"] = CatalogSeed.Workspace,
            ["flagId"] = flag,
            ["expectedRevisionId"] = revisionId,
            ["verdict"] = "Accepted"
        }, cancellationToken, value =>
        {
            generated.Add(value.GetProperty("findingId").GetString()!, "finding-acceptance");
            JsonObject receipt = JsonNode.Parse(WebPayload.Normalize(value, generated).GetRawText())!.AsObject();
            receipt["decidedBy"] = "Fixture reviewer";
            return JsonSerializer.SerializeToElement(receipt);
        });
        await Assert.That(decision.GetProperty("decidedBy").GetString()).IsEqualTo(Environment.UserName);
        await WebPayload.CaptureAsync(client, "reviews_finding_detail", "accepted", new()
        {
            ["workspaceId"] = CatalogSeed.Workspace,
            ["findingId"] = decision.GetProperty("findingId").GetString()
        }, cancellationToken, value =>
        {
            generated.Add(value.GetProperty("summary").GetProperty("displayId").GetString()!, "FND-0001");
            return WebPayload.Normalize(value, generated);
        });
        JsonElement feed = await WebPayload.CaptureAsync(client, "reviews_findings_list", "populated", new()
        {
            ["workspaceId"] = CatalogSeed.Workspace
        }, cancellationToken, value =>
        {
            JsonObject snapshot = JsonNode.Parse(WebPayload.Normalize(value, generated).GetRawText())!.AsObject();
            snapshot["flags"]!["items"]![0]!["decision"]!["decidedBy"] = "Fixture reviewer";
            return JsonSerializer.SerializeToElement(snapshot);
        });
        await Assert.That(feed.GetProperty("flags").GetProperty("items")[0].GetProperty("decision").GetProperty("decidedBy").GetString())
            .IsEqualTo(Environment.UserName);
    }
}
