using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Testing;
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
        await Assert.That(opened.StructuredContent!.Value.GetProperty("linkedWorkspaceId").GetGuid()).IsEqualTo(CatalogSeed.Workspace);
    }

    [Test, Property("Requirement", "workspace-context-links")]
    public async Task OpenWorkspace_HonorsExplicitContextAndKeepsMetadataFromDifferentAccountsSeparate(CancellationToken cancellationToken)
    {
        // Arrange
        Guid workspace = CatalogSeed.Workspace;
        string project = Guid.NewGuid().ToString();
        CallToolResult draft = await Sut.CallToolAsync("create_workspace", cancellationToken: cancellationToken);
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

    [Test, Property("Requirement", "workspace-scoped-review"), Property("Requirement", "flag-registration-evidence")]
    public async Task RegisterFlag_KeepsTheEvidenceInItsWorkspace(CancellationToken cancellationToken)
    {
        // Arrange
        // Keep the populated feed independent of other cases that use the shared Application host.
        await using ServerProcess server = await ServerProcess.StartAsync("workspace,reviews,workspace-catalog", seedCatalog: true,
            capabilities: ServerProcess.AppsClient);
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
        CallToolResult draft = await client.CallToolAsync("create_workspace", cancellationToken: cancellationToken);
        Guid other = draft.StructuredContent!.Value.GetProperty("draftId").GetGuid();
        CallToolResult launched = await client.CallToolAsync("workspace_launch", new Dictionary<string, object?>
        {
            ["draftId"] = other,
            ["name"] = "Unrelated workspace",
            ["repositories"] = Array.Empty<object>()
        }, cancellationToken: cancellationToken);

        // Act
        CallToolResult saved = await client.CallToolAsync("flags_register", new Dictionary<string, object?> { ["request"] = request }, cancellationToken: cancellationToken);
        CallToolResult detail = await client.CallToolAsync("reviews_flag_detail",
            new Dictionary<string, object?> { ["workspaceId"] = CatalogSeed.Workspace, ["flagId"] = flag }, cancellationToken: cancellationToken);
        CallToolResult unrelated = await client.CallToolAsync("workspace_findings_list",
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
        JsonElement decision = await WebPayload.CaptureAsync(client, "workspace_flag_decide", "accepted", new()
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
        JsonElement feed = await WebPayload.CaptureAsync(client, "workspace_findings_list", "populated", new()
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
