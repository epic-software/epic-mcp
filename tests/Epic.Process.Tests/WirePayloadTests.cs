using System.Text;
using System.Text.Json;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

[Property("Requirement", "frontend-wire-payloads")]
[ParallelGroup("Published hosts")]
public sealed class WirePayloadTests
{
    private static readonly ClientCapabilities s_apps = JsonSerializer.Deserialize<ClientCapabilities>(
        """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")!;

    [Test]
    public async Task EpicOpen_CatalogOnlyHost_PublishesNoView(CancellationToken cancellationToken)
    {
        await using ServerProcess host = await ServerProcess.StartAsync("workspace-catalog", capabilities: s_apps);
        await WebPayload.CaptureAsync(host.Client, "epic_open", "no-view", new(), cancellationToken);
    }

    [Test]
    [Arguments(true, "workspace-readable")]
    [Arguments(false, "workspace-refused")]
    public async Task EpicOpen_IndexLaunch_ProjectsTheWorkspaceAccessList(bool readable, string scenario, CancellationToken cancellationToken)
    {
        string actions = readable ? "workspace.read,index.read" : "index.read";
        await using ServerProcess host = await ServerProcess.StartAsync("index,designer", seedCatalog: true,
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

    [Test]
    public async Task Designer_CapturesTheWorkspacePickerCatalog(CancellationToken cancellationToken)
    {
        await using ServerProcess host = await ServerProcess.StartAsync("designer", seedCatalog: true,
            extra: new() { ["MCP_ALLOWED_ACTIONS"] = "workspace.read,designer.read" });
        await WebPayload.CaptureAsync(host.Client, "designer_workspace_list", "seeded", new(), cancellationToken);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task EpicOpen_DefaultWorkspaceCannotOpen_ProjectsTheRecoveryLaunch(bool readable, CancellationToken cancellationToken)
    {
        await using ServerProcess host = await ServerProcess.StartAsync("workspace,index", seedCatalog: true, capabilities: s_apps,
            extra: new() { ["MCP_ALLOWED_ACTIONS"] = readable ? null : "index.read" });
        if (!readable)
        {
            CallToolResult denied = await host.Client.CallToolAsync("epic_open", cancellationToken: cancellationToken);
            await WebPayload.MatchAsync("epic_open", "recovered-access-denied", denied, cancellationToken);
            return;
        }

        CallToolResult stale = await host.Client.CallToolAsync("epic_open",
            new Dictionary<string, object?> { ["workspaceId"] = new Guid("10000000-0000-0000-0000-000000000042") },
            cancellationToken: cancellationToken);
        await WebPayload.MatchAsync("epic_open", "recovered-stale-workspace", stale, cancellationToken);
        CallToolResult unresolved = await host.Client.CallToolAsync("epic_open",
            new Dictionary<string, object?> { ["context"] = new { authority = "wire-tests" } }, cancellationToken: cancellationToken);
        await WebPayload.MatchAsync("epic_open", "recovered-context-error", unresolved, cancellationToken);
    }

    [Test]
    public async Task Index_CapturesTheDocumentAndDossierWorkflow(CancellationToken cancellationToken)
    {
        await using ServerProcess host = await ServerProcess.StartAsync("index", seedCatalog: true, capabilities: s_apps);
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
        await Capture("index_dossier_edit", dossier);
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
        await using ServerProcess host = await ServerProcess.StartAsync("workspace,index,reviews,workspace-catalog", seedCatalog: true, capabilities: s_apps);
        Dictionary<string, string> generated = new();
        var context = new { authority = "wire-tests", threadId = "thread", projectId = "project" };
        Task<JsonElement> Capture(string tool, string scenario, Dictionary<string, object?> arguments) =>
            WebPayload.CaptureAsync(host.Client, tool, scenario, arguments, cancellationToken,
                value => WebPayload.Normalize(value, generated));

        JsonElement draft = await WebPayload.CaptureAsync(host.Client, "create_workspace", "seeded", new(), cancellationToken, value =>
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
        Dictionary<string, object?> link = new() { ["context"] = context, ["workspaceId"] = workspaceId, ["scope"] = "thread" };
        await Capture("workspace_context_link", "confirmation", link);
        await Capture("workspace_context_link", "confirmed", new(link) { ["confirmed"] = true });
        await Capture("workspace_context_resolve", "seeded", new() { ["context"] = context });
        await Capture("epic_open", "workspace-entry", new() { ["module"] = "workspace", ["context"] = context });
        JsonElement launched = await Capture("epic_open", "workspace-linked", new() { ["module"] = "index", ["context"] = context });
        await Assert.That(launched.GetProperty("linkedWorkspaceId").GetGuid()).IsEqualTo(workspaceId);
        await Capture("workspace_context_unlink", "seeded", new() { ["context"] = context, ["scope"] = "thread" });
        await Capture("workspace_findings_list", "empty", new() { ["workspaceId"] = workspaceId });
    }
}
