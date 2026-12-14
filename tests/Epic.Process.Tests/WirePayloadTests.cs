using System.Text;
using System.Text.Json;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

[Property("Requirement", "frontend-wire-payloads")]
[ParallelGroup("Published hosts")]
public sealed class WirePayloadTests
{
    private static string Sut => ServerProcess.PublishRoot;

    [Test]
    public async Task EpicOpen_CatalogOnlyHost_PublishesNoView(CancellationToken cancellationToken)
    {
        await using ServerProcess host = await ServerProcess.StartAsync("workspace-catalog", Sut);
        await WebPayload.CaptureAsync(host.Client, "epic_open", "no-view", new(), cancellationToken);
    }

    [Test]
    [Arguments(true, "workspace-readable")]
    [Arguments(false, "workspace-refused")]
    public async Task EpicOpen_IndexLaunch_ProjectsTheWorkspaceAccessList(bool readable, string scenario, CancellationToken cancellationToken)
    {
        string actions = readable ? "workspace.read,index.read" : "index.read";
        await using ServerProcess host = await ServerProcess.StartAsync("index,designer", Sut, seedCatalog: true,
            extra: new() { ["MCP_ALLOWED_ACTIONS"] = actions });
        CallToolResult opened = await host.Client.CallToolAsync("epic_open", new Dictionary<string, object?> { ["module"] = "index" },
            cancellationToken: cancellationToken);
        await WebPayload.MatchAsync("epic_open", scenario, opened, cancellationToken);

        CallToolResult catalog = await host.Client.CallToolAsync("index_catalog", cancellationToken: cancellationToken);
        if (!readable)
        {
            await Assert.That(catalog.IsError == true).IsFalse();
            await Assert.That(catalog.StructuredContent!.Value.GetProperty("workspaces")[0].GetProperty("id").GetGuid())
                .IsEqualTo(CatalogSeed.Workspace);
            return;
        }

        await WebPayload.MatchAsync("index_catalog", "seeded", catalog, cancellationToken);
        CallToolResult workspace = await host.Client.CallToolAsync("workspace_open", cancellationToken: cancellationToken);
        await WebPayload.MatchAsync("workspace_open", "seeded", workspace, cancellationToken);
    }

    /// <summary>
    /// Checks the launch flag through the published host composition used by the connected navigation.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C18")]
    public async Task EpicOpen_ConnectedIndex_AdvertisesConnectedNavigation(CancellationToken cancellationToken)
    {
        await using ServerProcess host = await ServerProcess.StartAsync("index", Sut,
            extra: new() { ["EPIC_HOSTED_URL"] = "https://epic.invalid", ["EPIC_HOSTED_CLIENT_ID"] = "client-one" },
            capabilities: ServerProcess.AppsClient);
        CallToolResult opened = await host.Client.CallToolAsync("epic_open", new Dictionary<string, object?> { ["module"] = "index" },
            cancellationToken: cancellationToken);

        await Assert.That(opened.IsError == true).IsFalse();
        JsonElement launch = opened.StructuredContent!.Value;
        await Assert.That(launch.GetProperty("module").GetString()).IsEqualTo("index");
        await Assert.That(launch.GetProperty("indexConnected").GetBoolean()).IsTrue();
        await Assert.That(launch.GetProperty("indexSummariesAvailable").GetBoolean()).IsTrue();
    }

    [Test]
    public async Task Designer_CapturesTheWorkspacePickerCatalog(CancellationToken cancellationToken)
    {
        await using ServerProcess host = await ServerProcess.StartAsync("designer", Sut, seedCatalog: true,
            extra: new() { ["MCP_ALLOWED_ACTIONS"] = "workspace.read,designer.read" });
        await WebPayload.CaptureAsync(host.Client, "designer_workspace_list", "seeded", new(), cancellationToken);
    }

    [Test]
    public async Task Index_CapturesTheDocumentAndDossierWorkflow(CancellationToken cancellationToken)
    {
        ClientCapabilities? capabilities = JsonSerializer.Deserialize<ClientCapabilities>(
            """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""");
        await using ServerProcess host = await ServerProcess.StartAsync("index", Sut, seedCatalog: true, capabilities: capabilities);
        Dictionary<string, object?> scope = new() { ["workspaceId"] = CatalogSeed.Workspace, ["shortKey"] = "wire" };
        Dictionary<string, string> generated = new(StringComparer.OrdinalIgnoreCase);
        Guid uploadId = new("10000000-0000-0000-0000-000000000021");
        Guid dossierId = new("10000000-0000-0000-0000-000000000022");
        Guid revisionId = new("10000000-0000-0000-0000-000000000023");
        Guid pageId = new("10000000-0000-0000-0000-000000000024");
        Guid uploadRevisionId = new("10000000-0000-0000-0000-000000000025");

        Task<JsonElement> Capture(string tool, Dictionary<string, object?> arguments, string scenario = "seeded") =>
            WebPayload.CaptureAsync(host.Client, tool, scenario, arguments, cancellationToken,
                value => WebPayload.Normalize(value, generated));

        Task<JsonElement> CaptureGenerated(string tool, Dictionary<string, object?> arguments,
            Func<JsonElement, string> getValue, string stable) =>
            WebPayload.CaptureAsync(host.Client, tool, "seeded", arguments, cancellationToken, value =>
            {
                generated.Add(getValue(value), stable);
                return WebPayload.Normalize(value, generated);
            });

        await Capture("index_create", new(scope) { ["title"] = "Wire contracts", ["description"] = "Frontend examples" });
        JsonElement folder = await CaptureGenerated("index_folder_create", new(scope) { ["name"] = "Sources" },
            value => value.GetProperty("id").GetGuid().ToString("D"), "10000000-0000-0000-0000-000000000026");
        Guid folderId = folder.GetProperty("id").GetGuid();
        JsonElement uploaded = await CaptureGenerated("index_upload", new(scope)
        {
            ["uploadId"] = uploadId,
            ["folderId"] = folderId,
            ["fileName"] = "evidence.md",
            ["contentBase64"] = Convert.ToBase64String(Encoding.UTF8.GetBytes("# Evidence")),
            ["title"] = "Evidence",
            ["description"] = null,
        }, value => value.GetProperty("receipt").GetProperty("documentId").GetString()!, "doc-0001");
        string documentId = uploaded.GetProperty("receipt").GetProperty("documentId").GetString()!;
        Dictionary<string, object?> document = new(scope) { ["documentId"] = documentId };
        await Capture("index_document_read", document);
        await Capture("index_catalog", new(), "populated");
        await Capture("index_sources", scope);
        JsonElement summaryRequest = await CaptureGenerated("index_document_summary_request",
            new(document) { ["suggestTitle"] = false },
            value => value.GetProperty("requestId").GetGuid().ToString("D"), "10000000-0000-0000-0000-000000000027");
        await Capture("index_document_summary_status", new() { ["requestId"] = summaryRequest.GetProperty("requestId").GetGuid() });

        var draft = new
        {
            dossierId,
            revisionId,
            expectedRevisionId = (Guid?)null,
            title = "Contract dossier",
            description = "",
            executiveSummary = "One source",
            mainPage = new { id = pageId, title = "Overview", markdown = "Sample text" },
            sourceIds = new[] { documentId },
            subpages = Array.Empty<object>(),
            statements = Array.Empty<object>()
        };
        var dossier = new Dictionary<string, object?>(scope) { ["dossierId"] = dossierId };
        var revision = new Dictionary<string, object?>(dossier) { ["revisionId"] = revisionId };
        await Capture("index_dossier_save", new(scope) { ["draft"] = draft });
        await Capture("index_dossier_list", scope);
        await CaptureGenerated("index_dossier_read", dossier,
            value => value.GetProperty("mainPage").GetProperty("revisionId").GetGuid().ToString("D"),
            "10000000-0000-0000-0000-000000000028");
        await Capture("index_dossier_draft_read", dossier);
        await Capture("index_dossier_activity", dossier);
        await Capture("index_dossier_page_read", new(revision) { ["pageId"] = pageId });
        await Capture("index_dossier_source_read", new(revision) { ["documentId"] = documentId });
        await Capture("index_dossier_upload", new(dossier)
        {
            ["uploadRevisionId"] = uploadRevisionId,
            ["folderId"] = folderId,
            ["fileName"] = "follow-up.md",
            ["contentBase64"] = Convert.ToBase64String(Encoding.UTF8.GetBytes("# Follow-up")),
            ["title"] = "Follow-up"
        });
    }

    [Test]
    public async Task Workspace_CapturesTheLaunchAndThreadSwitch(CancellationToken cancellationToken)
    {
        ClientCapabilities? capabilities = JsonSerializer.Deserialize<ClientCapabilities>(
            """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""");
        await using ServerProcess host = await ServerProcess.StartAsync("workspace,index,reviews,workspace-catalog", Sut,
            seedCatalog: true, capabilities: capabilities);
        Dictionary<string, string> generated = new();
        var context = new { authority = "wire-tests", threadId = "thread", projectId = "project" };
        Task<JsonElement> Capture(string tool, string scenario, Dictionary<string, object?> arguments) =>
            WebPayload.CaptureAsync(host.Client, tool, scenario, arguments, cancellationToken,
                value => WebPayload.Normalize(value, generated));

        JsonElement draft = await WebPayload.CaptureAsync(host.Client, "workspace_create", "seeded", new(), cancellationToken, value =>
        {
            generated.Add(value.GetProperty("draftId").GetGuid().ToString("D"), "10000000-0000-0000-0000-000000000041");
            return WebPayload.Normalize(value, generated);
        });
        Guid workspaceId = draft.GetProperty("draftId").GetGuid();
        await WebPayload.CaptureAsync(host.Client, "workspace_launch", "seeded", new()
        {
            ["draftId"] = workspaceId,
            ["name"] = "Second workspace",
            ["repositories"] = Array.Empty<object>()
        }, cancellationToken, value =>
        {
            generated.Add(value.GetProperty("code").GetString()!, "00000000000000000041");
            return WebPayload.Normalize(value, generated);
        });
        await Capture("settings_pages_list", "seeded", new());
        await Capture("settings_page_get", "seeded", new() { ["pageId"] = "workspace.context" });
        await Capture("settings_page_save", "seeded", new()
        {
            ["pageId"] = "workspace.context",
            ["values"] = new { askBeforeLinking = true }
        });

        // A workspace page reads and saves the values of the workspace it is asked for.
        Dictionary<string, object?> folderPage = new() { ["pageId"] = "workspace.folder", ["workspaceId"] = workspaceId };
        await Capture("settings_page_get", "workspace-folder", folderPage);
        DirectoryInfo parent = Directory.CreateTempSubdirectory("epic-wire-");
        try
        {
            await WebPayload.CaptureAsync(host.Client, "settings_page_save", "workspace-folder",
                new(folderPage) { ["values"] = new { folder = Path.Combine(parent.FullName, "second") } }, cancellationToken, value =>
                {
                    generated.Add(value.GetProperty("folder").GetString()!, @"C:\Epic\second");
                    return WebPayload.Normalize(value, generated);
                });
        }
        finally
        {
            parent.Delete(recursive: true);
        }

        Dictionary<string, object?> link = new() { ["context"] = context, ["workspaceId"] = workspaceId, ["scope"] = "thread" };
        await Capture("workspace_context_link_app", "confirmation", link);
        await Capture("workspace_context_link_app", "confirmed", new(link) { ["confirmed"] = true });
        await Capture("epic_open", "workspace-entry", new() { ["module"] = "workspace", ["context"] = context });
        JsonElement launched = await Capture("epic_open", "workspace-linked", new() { ["module"] = "index", ["context"] = context });
        await Assert.That(launched.GetProperty("workspaceId").GetGuid()).IsEqualTo(workspaceId);
        await Capture("workspace_context_unlink", "seeded", new() { ["context"] = context, ["scope"] = "thread" });
        await Capture("reviews_findings_list", "empty", new() { ["workspaceId"] = workspaceId });
        await Capture("workspace_remember", "seeded", new() { ["workspaceId"] = workspaceId });

        // The view reads this launch with the same parser, so the fallback source cannot change on one side only.
        JsonElement restored = await Capture("epic_open", "workspace-recent", new() { ["module"] = "index" });
        await Assert.That(restored.GetProperty("selectionSource").GetString()).IsEqualTo("recent");
    }
}
