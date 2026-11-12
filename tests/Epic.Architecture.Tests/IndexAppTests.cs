using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Labs.Index.Contracts.Dossiers;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Requirement", "index-upload")]
[Collection(PublishedPackagesCollection.Name)]
public sealed class IndexAppTests
{
    private const string Uri = "ui://epic/index/app.html";
    private const string WorkspaceId = "10000000-0000-0000-0000-000000000001";
    private const string OtherWorkspaceId = "10000000-0000-0000-0000-000000000002";
    private static readonly ClientCapabilities Apps = JsonSerializer.Deserialize<ClientCapabilities>(
        """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")!;

    [Fact, Trait("Requirement", "index-project-workspace")]
    public async Task PublishedIndex_UploadsExactBytesAndRollsBackFailedPayloadWrites()
    {
        var (database, environment) = Paths();
        var bytes = Encoding.UTF8.GetBytes("\uFEFF# Test quality\r\nSelected passage.\r\n");
        var encoded = Convert.ToBase64String(bytes);
        string folderId;
        string savedId;
        string summaryRequestId;

        await using (var server = await ServerProcess.StartAsync("index,workspace", extra: environment, capabilities: Apps))
        {
            await SqlAsync(database, """
                INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES
                ('10000000-0000-0000-0000-000000000001', '20000000-0000-0000-0000-000000000001', 'team', 'Team'),
                ('10000000-0000-0000-0000-000000000002', '20000000-0000-0000-0000-000000000002', 'team', 'Other Team');
                """);
            var html = Assert.IsType<TextResourceContents>(Assert.Single((await server.Client.ReadResourceAsync(Uri)).Contents));
            Assert.Equal("text/html;profile=mcp-app", html.MimeType);
            Assert.Contains("Epic Indexes", html.Text);
            Assert.Contains("breadcrumb-separator", html.Text);
            Assert.Contains("Epic home", html.Text);
            Assert.DoesNotContain("Back to dossiers", html.Text);
            Assert.Contains("Search dossiers", html.Text);
            Assert.Contains("Dossier navigation", html.Text);
            Assert.Contains("Main overview", html.Text);
            Assert.Contains("Input sources", html.Text);
            Assert.Contains("Table of contents", html.Text);
            Assert.Contains("Attached source metadata", html.Text);
            Assert.Contains("Switch to ", html.Text);
            Assert.Contains("Activity log", html.Text);
            Assert.Contains("Create page", html.Text);
            Assert.Contains("Executive summary", html.Text);
            Assert.Contains("Upload dossier documents", html.Text);
            Assert.DoesNotMatch(@"<(?:script|link)\b[^>]*(?:src|href)=", html.Text[..html.Text.IndexOf("<script", StringComparison.Ordinal)]);
            var tools = await server.Client.ListToolsAsync();
            var upload = Assert.Single(tools, tool => tool.Name == "index_upload");
            var uploadUi = upload.ProtocolTool.Meta!["ui"]!;
            Assert.Null(uploadUi["resourceUri"]);
            Assert.Equal(new[] { "model", "app" }, uploadUi["visibility"]!.AsArray().Select(value => value!.GetValue<string>()));
            var addDocument = Assert.Single(tools, tool => tool.Name == "index_work_item_dossier_save");
            Assert.Null(addDocument.ProtocolTool.Meta?["ui"]);
            var catalogTool = Assert.Single(tools, tool => tool.Name == "index_catalog");
            Assert.Contains("model", catalogTool.ProtocolTool.Meta!["ui"]!["visibility"]!.AsArray().Select(value => value!.GetValue<string>()));

            var catalog = await Call(server, "catalog");
            Assert.Equal(2, catalog.GetProperty("workspaces").GetArrayLength());
            Assert.Equal("review-project", (await Call(server, "open", ("projectKey", " review-project ")))
                .GetProperty("projectKey").GetString());
            await Error(server, "project_workspace_link", "registered Epic workspace",
                ("projectKey", "review-project"), ("workspaceId", Guid.NewGuid()));
            await Call(server, "project_workspace_link", ("projectKey", "review-project"), ("workspaceId", WorkspaceId));
            await Call(server, "project_workspace_link", ("projectKey", "review-project"), ("workspaceId", OtherWorkspaceId));
            await Call(server, "project_workspace_link", ("projectKey", "separate-project"), ("workspaceId", WorkspaceId));
            Assert.Equal(OtherWorkspaceId, (await Call(server, "catalog", ("projectKey", "review-project")))
                .GetProperty("projectWorkspaceId").GetString());
            Assert.Equal(WorkspaceId, (await Call(server, "catalog", ("projectKey", "separate-project")))
                .GetProperty("projectWorkspaceId").GetString());
            await Call(server, "create", ("workspaceId", WorkspaceId), ("shortKey", "research"), ("title", "Research"), ("description", ""));
            await Error(server, "create", "already exists", ("workspaceId", WorkspaceId), ("shortKey", "research"), ("title", "Duplicate"), ("description", ""));
            await Call(server, "create", ("workspaceId", OtherWorkspaceId), ("shortKey", "research"),
                ("title", "Research"), ("description", ""));
            var folder = await Call(server, "folder_create", ("workspaceId", WorkspaceId), ("shortKey", "research"), ("name", "Reports"));
            folderId = folder.GetProperty("id").GetString()!;

            await Error(server, "upload", "valid UTF-8", UploadArguments(folderId, "Bad.md", "/w=="));
            await Error(server, "upload", "Choose a folder", UploadArguments(Guid.NewGuid().ToString("D"), "Missing.md", encoded));
            await Error(server, "upload", "Windows-safe", UploadArguments(folderId, "../Bad.md", encoded));
            var concurrent = await Task.WhenAll(
                Invoke(server, "upload", UploadArguments(folderId, "Research report.md", encoded)),
                Invoke(server, "upload", UploadArguments(folderId, "RESEARCH REPORT.MD", encoded)));
            var result = Assert.Single(concurrent, item => item.IsError != true).StructuredContent!.Value;
            Assert.True(Assert.Single(concurrent, item => item.IsError == true).IsError);
            savedId = result.GetProperty("id").GetString()!;
            Assert.Matches("^[0123456789abcdefghjkmnpqrstvwxyz]{8}$", savedId);
            Assert.Equal(bytes.Length, result.GetProperty("size").GetInt64());
            Assert.Equal(Convert.ToHexString(bytes), await ScalarAsync(database, "SELECT hex(MarkdownBytes) FROM IndexDocumentPayloads"));
            var readArgs = new (string, object?)[] { ("workspaceId", WorkspaceId), ("shortKey", "research"), ("documentId", savedId) };
            var summaryTool = Assert.Single(tools, item => item.Name == "index_document_summary_save");
            Assert.Null(summaryTool.ProtocolTool.Meta?["ui"]);
            var requestArgs = readArgs.Append(("suggestTitle", (object?)false)).ToArray();
            var firstRequest = await Call(server, "document_summary_request", requestArgs);
            var request = await Call(server, "document_summary_request", requestArgs);
            summaryRequestId = request.GetProperty("requestId").GetString()!;
            Assert.False(request.TryGetProperty("path", out _));
            var summarySource = await Call(server, "document_summary_read", ("requestId", summaryRequestId));
            Assert.Equal("# Test quality\r\nSelected passage.\r\n", summarySource.GetProperty("markdown").GetString());
            Assert.False(request.TryGetProperty("markdown", out _));
            Assert.False((await Call(server, "document_summary_status", ("requestId", summaryRequestId))).GetProperty("completed").GetBoolean());
            await Error(server, "document_summary_save", "superseded",
                ("requestId", firstRequest.GetProperty("requestId").GetString()), ("sentences", new[] { "Old summary." }));
            await Error(server, "document_summary_save", "one to three",
                ("requestId", summaryRequestId), ("sentences", new[] { "One.", "Two.", "Three.", "Four." }));
            var summary = await Call(server, "document_summary_save", ("requestId", summaryRequestId),
                ("sentences", new[] { "First sentence.", "Second sentence.", "Third sentence." }), ("suggestedTitle", "Ignored title"));
            Assert.Equal(result.GetProperty("title").GetString(), summary.GetProperty("title").GetString());
            Assert.Equal("First sentence. Second sentence. Third sentence.", summary.GetProperty("description").GetString());
            var replay = await Call(server, "document_summary_save", ("requestId", summaryRequestId), ("sentences", new[] { "Duplicate delivery." }));
            Assert.Equal(summary.GetProperty("description").GetString(), replay.GetProperty("description").GetString());
            await Error(server, "document_summary_request", "unavailable in this index",
                ("workspaceId", OtherWorkspaceId), ("shortKey", "research"), ("documentId", savedId), ("suggestTitle", false));
            var opened = await Call(server, "document_read", readArgs);
            Assert.Equal("# Test quality\r\nSelected passage.\r\n", opened.GetProperty("markdown").GetString());
            await Error(server, "document_read", "unavailable in this index",
                ("workspaceId", OtherWorkspaceId), ("shortKey", "research"), ("documentId", savedId));
            await SqlAsync(database, "CREATE TRIGGER FailUpload BEFORE INSERT ON IndexDocumentPayloads BEGIN SELECT RAISE(ABORT, 'test rollback'); END;");
            var failed = await Invoke(server, "upload", UploadArguments(folderId, "Rollback.md", encoded));
            Assert.True(failed.IsError);
            Assert.Equal(1L, await ScalarAsync(database, "SELECT count(*) FROM IndexDocuments"));
            await SqlAsync(database, "DROP TRIGGER FailUpload;");
        }

        environment["MCP_ALLOWED_ACTIONS"] = "index.read";
        environment["EPIC_PROJECT_KEY"] = "review-project";
        await using var restarted = await ServerProcess.StartAsync("index", extra: environment, capabilities: Apps);

        var persistedCatalog = await Call(restarted, "catalog");
        Assert.Equal(OtherWorkspaceId, persistedCatalog.GetProperty("projectWorkspaceId").GetString());
        await Error(restarted, "project_workspace_link", "not authorized",
            ("projectKey", "review-project"), ("workspaceId", WorkspaceId));
        Assert.Contains(persistedCatalog.GetProperty("workspaces").EnumerateArray(),
            workspace => workspace.GetProperty("id").GetString() == WorkspaceId);
        var documents = persistedCatalog.GetProperty("documents").EnumerateArray().ToArray();
        Assert.Single(documents);
        var savedDocument = Assert.Single(documents, document => document.GetProperty("id").GetString() == savedId);
        Assert.Equal("First sentence. Second sentence. Third sentence.", savedDocument.GetProperty("description").GetString());
        Assert.True((await Call(restarted, "document_summary_status", ("requestId", summaryRequestId))).GetProperty("completed").GetBoolean());
        await Error(restarted, "document_summary_save", "not authorized",
            ("requestId", summaryRequestId), ("sentences", new[] { "Read only." }));
        await Error(restarted, "upload", "not authorized", UploadArguments(folderId, "Read only.md", encoded));
    }

    [Fact, Trait("Requirement", "index-dossier-navigation")]
    public async Task PublishedIndex_PinsPagesClaimsAndRawSourcesAcrossEditsAndRestart()
    {
        var (database, environment) = Paths();
        var dossierId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var mainId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        var claimRevision = Guid.NewGuid();
        var scope = new (string, object?)[] { ("workspaceId", WorkspaceId), ("shortKey", "research"), ("dossierId", dossierId) };
        var old = scope.Append(("revisionId", (object?)firstId)).ToArray();
        string documentId;

        await using (var server = await ServerProcess.StartAsync("index", extra: environment, capabilities: Apps))
        {
            await SqlAsync(database, """
                INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES
                ('10000000-0000-0000-0000-000000000001', '20000000-0000-0000-0000-000000000001', 'team', 'Team'),
                ('10000000-0000-0000-0000-000000000002', '20000000-0000-0000-0000-000000000001', 'other', 'Other');
                """);
            await Call(server, "create", ("workspaceId", WorkspaceId), ("shortKey", "research"), ("title", "Research"), ("description", ""));
            var folder = await Call(server, "folder_create", ("workspaceId", WorkspaceId), ("shortKey", "research"), ("name", "Sources"));
            var upload = await Call(server, "upload", UploadArguments(folder.GetProperty("id").GetString()!, "Evidence.md",
                Convert.ToBase64String(Encoding.UTF8.GetBytes("Evidence survives.\r\n"))));
            documentId = upload.GetProperty("id").GetString()!;
            var first = new
            {
                dossierId, revisionId = firstId, expectedRevisionId = (Guid?)null, title = "Invoices", description = "Approval research",
                executiveSummary = "  **Review invoices before payment.**  ",
                mainPage = new { id = mainId, title = "Overview", markdown = "Start here." },
                subpages = new object[]
                {
                    new { page = new { id = pageId, title = "Rules", markdown = "Rule: ",
                        embeds = new[] { new { statementRevisionId = claimRevision, offset = 6 } } }, whenToRead = "Read to decide who approves." },
                    new { page = new { id = Guid.NewGuid(), title = "Exceptions", markdown = "Escalate." }, whenToRead = "Read for escalations." }
                },
                sourceIds = new[] { documentId },
                statements = new object[]
                {
                    new { id = Guid.NewGuid(), revisionId = claimRevision, markdown = "**Evidence survives.**",
                        sources = new[] { new { title = "Evidence", locator = "Evidence.md", documentId, exactPassage = "Evidence survives.",
                            retrievedAt = "2026-11-08T12:00:00Z" } } }
                }
            };
            (string, object?)[] SaveArgs(object draft) => [("workspaceId", WorkspaceId), ("shortKey", "research"), ("draft", draft)];
            await Error(server, "dossier_save", "executive summary is required", SaveArgs(first with { executiveSummary = " " }));
            await Error(server, "dossier_save", "distinct identities", SaveArgs(first with
            {
                subpages = [new { page = first.mainPage, whenToRead = "Duplicate." }]
            }));
            var childId = Guid.NewGuid();
            var parentPage = new { id = pageId, title = "Rules", markdown = "Follow the rule." };
            var childPage = new { id = childId, title = "Exceptions", markdown = "Escalate." };
            await Error(server, "dossier_save", "from this dossier", SaveArgs(first with
            {
                subpages = [new { page = parentPage, parentPageId = Guid.NewGuid() }], statements = []
            }));
            await Error(server, "dossier_save", "own ancestor", SaveArgs(first with
            {
                subpages = [new { page = parentPage, parentPageId = childId }, new { page = childPage, parentPageId = pageId }], statements = []
            }));
            await Error(server, "dossier_save", "Attach the uploaded documents", SaveArgs(first with { sourceIds = [] }));
            var attempts = await Task.WhenAll(Call(server, "dossier_save", SaveArgs(first)), Call(server, "dossier_save", SaveArgs(first)));
            Assert.All(attempts, result => Assert.Equal(firstId, result.GetProperty("revisionId").GetGuid()));
            await Error(server, "dossier_save", "already used", SaveArgs(first with { title = "Different" }));
            Assert.Equal(1L, await ScalarAsync(database, "SELECT count(*) FROM IndexDossierRevisions"));

            var outline = await Call(server, "dossier_read", old);
            var links = outline.GetProperty("subpages").EnumerateArray().ToArray();
            Assert.Equal(new[] { "Rules", "Exceptions" }, links.Select(link => link.GetProperty("title").GetString()));
            var link = links[0];
            Assert.Equal("Read to decide who approves.", link.GetProperty("whenToRead").GetString());
            Assert.Equal(JsonValueKind.Null, link.GetProperty("parentPageId").ValueKind);
            Assert.True(link.GetProperty("hasContent").GetBoolean());
            Assert.False(link.TryGetProperty("markdown", out _));
            Assert.Equal("Start here.", outline.GetProperty("mainPage").GetProperty("markdown").GetString());
            Assert.Equal("**Review invoices before payment.**", outline.GetProperty("executiveSummary").GetString());
            Assert.Equal(documentId, Assert.Single(outline.GetProperty("sources").EnumerateArray()).GetProperty("id").GetString());
            var page = await Call(server, "dossier_page_read", old.Append(("pageId", (object?)pageId)).ToArray());
            Assert.Equal("Rule: **Evidence survives.**", page.GetProperty("markdown").GetString());
            Assert.Equal(claimRevision, Assert.Single(page.GetProperty("statements").EnumerateArray()).GetProperty("revisionId").GetGuid());
            var edit = await Call(server, "dossier_edit", scope);
            Assert.Equal("Rule: ", edit.GetProperty("subpages")[0].GetProperty("page").GetProperty("markdown").GetString());
            Assert.Equal("**Review invoices before payment.**", edit.GetProperty("executiveSummary").GetString());

            var unrelated = first with { dossierId = Guid.NewGuid(), revisionId = Guid.NewGuid() };
            await Error(server, "dossier_save", "pages in this dossier", SaveArgs(unrelated));
            await SqlAsync(database, "CREATE TRIGGER FailSource BEFORE INSERT ON IndexDossierSources BEGIN SELECT RAISE(ABORT, 'test rollback'); END;");
            var failed = first with { dossierId = Guid.NewGuid(), revisionId = Guid.NewGuid(),
                mainPage = first.mainPage with { id = Guid.NewGuid() }, subpages = [], statements = [] };
            await Error(server, "dossier_save", "could not access", SaveArgs(failed));
            Assert.Equal(1L, await ScalarAsync(database, "SELECT count(*) FROM IndexDossiers"));
            await SqlAsync(database, "DROP TRIGGER FailSource;");

            var second = first with { revisionId = Guid.NewGuid(), expectedRevisionId = firstId, executiveSummary = "Use the new guidance.",
                mainPage = first.mainPage with { markdown = "New guidance." }, subpages = [], sourceIds = [], statements = [] };
            await Call(server, "dossier_save", SaveArgs(second));
            await Error(server, "dossier_save", "changed", SaveArgs(second with { revisionId = Guid.NewGuid() }));
            Assert.Equal(firstId, (await Call(server, "dossier_save", SaveArgs(first))).GetProperty("revisionId").GetGuid());
            var latest = await Call(server, "dossier_read", scope);
            Assert.Equal("New guidance.", latest.GetProperty("mainPage").GetProperty("markdown").GetString());
            Assert.Equal("Use the new guidance.", latest.GetProperty("executiveSummary").GetString());

            var activity = await Call(server, "dossier_activity", scope);
            var revisions = activity.GetProperty("revisions").EnumerateArray().ToArray();
            Assert.Equal(new[] { second.revisionId, firstId }, revisions.Select(revision => revision.GetProperty("revisionId").GetGuid()));
            Assert.Equal(new[] { 2, 1 }, revisions.Select(revision => revision.GetProperty("sequence").GetInt32()));
            Assert.All(revisions, revision => Assert.Equal(TimeSpan.Zero, revision.GetProperty("createdAtUtc").GetDateTimeOffset().Offset));
            Assert.Equal(new[] { "summaryUpdated", "mainPageUpdated", "pageRemoved", "pageRemoved", "sourceRemoved" },
                revisions[0].GetProperty("changes").EnumerateArray().Select(change => change.GetProperty("kind").GetString()));
            Assert.Equal("Evidence.md", revisions[0].GetProperty("changes")[4].GetProperty("subject").GetString());
            Assert.Equal("dossierCreated", Assert.Single(revisions[1].GetProperty("changes").EnumerateArray()).GetProperty("kind").GetString());
            await Error(server, "dossier_activity", "unavailable", ("workspaceId", OtherWorkspaceId), ("shortKey", "research"), ("dossierId", dossierId));
            await Error(server, "dossier_page_read", "unavailable", scope.Append(("revisionId", (object?)second.revisionId))
                .Append(("pageId", (object?)pageId)).ToArray());
            await Error(server, "dossier_source_read", "unavailable", scope.Append(("revisionId", (object?)second.revisionId))
                .Append(("documentId", (object?)documentId)).ToArray());
        }

        environment["MCP_ALLOWED_ACTIONS"] = "index.read";
        await using var restarted = await ServerProcess.StartAsync("index", extra: environment, capabilities: Apps);
        var result = await Call(restarted, "dossier_read", old);
        Assert.Equal("Start here.", result.GetProperty("mainPage").GetProperty("markdown").GetString());
        Assert.Equal("**Review invoices before payment.**", result.GetProperty("executiveSummary").GetString());
        var source = await Call(restarted, "dossier_source_read", old.Append(("documentId", (object?)documentId)).ToArray());
        Assert.Equal("Evidence survives.\r\n", source.GetProperty("markdown").GetString());
        var catalog = await Call(restarted, "dossier_list", ("workspaceId", WorkspaceId), ("shortKey", "research"));
        Assert.Single(catalog.GetProperty("dossiers").EnumerateArray());
        await Error(restarted, "dossier_save", "not authorized", ("workspaceId", WorkspaceId), ("shortKey", "research"), ("draft", new
        {
            dossierId, revisionId = Guid.NewGuid(), expectedRevisionId = (Guid?)null, title = "Denied", description = "", executiveSummary = "Denied write.",
            mainPage = new { id = mainId, title = "Main", markdown = "" },
            subpages = Array.Empty<object>(), sourceIds = Array.Empty<string>()
        }));
    }

    [Fact, Trait("Requirement", "dossier-source-upload")]
    public async Task PublishedIndex_UploadsAndPinsDossierSourcesWithoutChangingOlderRevisions()
    {
        var (database, environment) = Paths();
        var dossierId = Guid.NewGuid();
        var initialRevision = Guid.NewGuid();
        var parentId = Guid.NewGuid();
        var childId = Guid.NewGuid();
        var grandchildId = Guid.NewGuid();
        var bytes = Encoding.UTF8.GetBytes("# Release evidence\r\n\r\nReview completed.\r\n");
        (string, object?)[] Upload(Guid revision, string fileName, string? folderId = null) =>
            [("workspaceId", WorkspaceId), ("shortKey", "research"), ("dossierId", dossierId), ("uploadRevisionId", revision),
                ("folderId", folderId), ("fileName", fileName), ("contentBase64", Convert.ToBase64String(bytes)), ("title", "Evidence")];

        await using (var server = await ServerProcess.StartAsync("index", extra: environment, capabilities: Apps))
        {
            await SqlAsync(database, """
                INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES
                ('10000000-0000-0000-0000-000000000001', '20000000-0000-0000-0000-000000000001', 'team', 'Team');
                """);
            await Call(server, "create", ("workspaceId", WorkspaceId), ("shortKey", "research"), ("title", "Research"), ("description", ""));
            await Call(server, "dossier_save", ("workspaceId", WorkspaceId), ("shortKey", "research"), ("draft", new
            {
                dossierId, revisionId = initialRevision, expectedRevisionId = (Guid?)null, title = "Release", description = "Release evidence.",
                executiveSummary = "Check the **release evidence**.",
                mainPage = new { id = Guid.NewGuid(), title = "Overview", markdown = "Start here." },
                subpages = new object[]
                {
                    new { page = new { id = grandchildId, title = "Approval", markdown = "Approve." }, parentPageId = childId },
                    new { page = new { id = parentId, title = "Procedure", markdown = "" } },
                    new { page = new { id = childId, title = "Verification", markdown = "Verify." }, parentPageId = parentId }
                },
                sourceIds = Array.Empty<string>()
            }));

            var upload = Assert.Single(await server.Client.ListToolsAsync(), tool => tool.Name == "index_dossier_upload");
            Assert.Equal(new[] { "model", "app" }, upload.ProtocolTool.Meta!["ui"]!["visibility"]!.AsArray().Select(value => value!.GetValue<string>()));

            await SqlAsync(database, "UPDATE IndexDossierRevisions SET ExecutiveSummary = '', CreatedAtUtc = NULL");
            var revision = Guid.NewGuid();
            await Error(server, "dossier_upload", "Add an executive summary", Upload(revision, "Release.md"));
            var firstUpload = Upload(revision, "Release.md").Append(("executiveSummary", (object?)"  Check the **release evidence**.  ")).ToArray();
            await SqlAsync(database, "CREATE TRIGGER FailAttach BEFORE INSERT ON IndexDossierSources BEGIN SELECT RAISE(ABORT, 'test rollback'); END;");
            await Error(server, "dossier_upload", "could not access", firstUpload);
            Assert.Equal(0L, await ScalarAsync(database, "SELECT count(*) FROM IndexFolders"));
            Assert.Equal(0L, await ScalarAsync(database, "SELECT count(*) FROM IndexDocuments"));
            Assert.Equal(0L, await ScalarAsync(database, "SELECT count(*) FROM IndexDocumentPayloads"));
            Assert.Equal(1L, await ScalarAsync(database, "SELECT count(*) FROM IndexDossierRevisions"));
            Assert.Equal("", await ScalarAsync(database, "SELECT ExecutiveSummary FROM IndexDossierRevisions"));
            await SqlAsync(database, "DROP TRIGGER FailAttach;");

            var attempts = await Task.WhenAll(
                Call(server, "dossier_upload", firstUpload),
                Call(server, "dossier_upload", firstUpload),
                Call(server, "dossier_upload", [.. Upload(Guid.NewGuid(), "Review.md"), ("executiveSummary", "Check the **release evidence**.")]));
            Assert.All(attempts.Take(2), result => Assert.Equal(revision, result.GetProperty("revisionId").GetGuid()));
            Assert.Equal(1L, await ScalarAsync(database, "SELECT count(*) FROM IndexFolders WHERE Name = 'Dossier sources'"));
            Assert.Equal(2L, await ScalarAsync(database, "SELECT count(*) FROM IndexDocuments"));
            Assert.Equal(3L, await ScalarAsync(database, "SELECT count(*) FROM IndexDossierRevisions"));

            await Error(server, "dossier_upload", "already used",
                [.. Upload(revision, "Release.md"), ("executiveSummary", "A different summary.")]);
            await Error(server, "dossier_upload", "different executive summary",
                [.. Upload(Guid.NewGuid(), "Different.md"), ("executiveSummary", "A different summary.")]);
            await Error(server, "dossier_upload", "Choose a folder", Upload(Guid.NewGuid(), "Wrong folder.md", Guid.NewGuid().ToString("D")));
            await Error(server, "dossier_upload", "already exists", Upload(Guid.NewGuid(), "RELEASE.MD"));

            var scope = new (string, object?)[] { ("workspaceId", WorkspaceId), ("shortKey", "research"), ("dossierId", dossierId) };
            var old = await Call(server, "dossier_read", scope.Append(("revisionId", (object?)initialRevision)).ToArray());
            Assert.Empty(old.GetProperty("sources").EnumerateArray());
            Assert.Equal("", old.GetProperty("executiveSummary").GetString());
            var current = await Call(server, "dossier_read", scope);
            Assert.Equal(old.GetProperty("mainPage").GetProperty("revisionId").GetGuid(), current.GetProperty("mainPage").GetProperty("revisionId").GetGuid());
            Assert.Equal(old.GetProperty("subpages")[0].GetProperty("revisionId").GetGuid(), current.GetProperty("subpages")[0].GetProperty("revisionId").GetGuid());
            Assert.Equal(childId, current.GetProperty("subpages")[0].GetProperty("parentPageId").GetGuid());
            Assert.Equal(parentId, current.GetProperty("subpages")[2].GetProperty("parentPageId").GetGuid());
            Assert.True(current.GetProperty("subpages")[0].GetProperty("hasContent").GetBoolean());
            Assert.False(current.GetProperty("subpages")[1].GetProperty("hasContent").GetBoolean());
            var edit = await Call(server, "dossier_edit", scope);
            Assert.Equal(childId, edit.GetProperty("subpages")[0].GetProperty("parentPageId").GetGuid());
            Assert.Equal("Check the **release evidence**.", current.GetProperty("executiveSummary").GetString());
            var sources = current.GetProperty("sources").EnumerateArray().ToArray();
            Assert.Equal(new[] { "Release.md", "Review.md" }, sources.Select(source => source.GetProperty("originalFileName").GetString()));
            Assert.All(sources, source => Assert.Equal(bytes.Length, source.GetProperty("size").GetInt64()));
            Assert.All(sources, source => Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), source.GetProperty("digest").GetString()));
            var sourceRead = await Call(server, "dossier_source_read", [.. scope,
                ("revisionId", current.GetProperty("dossier").GetProperty("revisionId").GetGuid()), ("documentId", sources[0].GetProperty("id").GetString())]);
            Assert.Equal(Encoding.UTF8.GetString(bytes), sourceRead.GetProperty("markdown").GetString());

            var activity = await Call(server, "dossier_activity", scope);
            var revisions = activity.GetProperty("revisions").EnumerateArray().ToArray();
            Assert.Equal(new[] { 3, 2, 1 }, revisions.Select(revision => revision.GetProperty("sequence").GetInt32()));
            var uploads = revisions.Take(2).SelectMany(item => item.GetProperty("changes").EnumerateArray()).ToArray();
            Assert.Equal(new[] { "sourceAdded", "summaryUpdated", "sourceAdded" }, uploads.Select(change => change.GetProperty("kind").GetString()));
            Assert.Equal(new[] { "Release.md", "Review.md" }, uploads.Where(change => change.GetProperty("kind").GetString() == "sourceAdded")
                .Select(change => change.GetProperty("subject").GetString()).Order(StringComparer.Ordinal));
            Assert.Equal(JsonValueKind.Null, revisions[2].GetProperty("createdAtUtc").ValueKind);
            var older = await Call(server, "dossier_activity", [.. scope, ("beforeSequence", 2)]);
            Assert.Equal(initialRevision, Assert.Single(older.GetProperty("revisions").EnumerateArray()).GetProperty("revisionId").GetGuid());
        }

        environment["MCP_ALLOWED_ACTIONS"] = "index.read";
        await using var readOnly = await ServerProcess.StartAsync("index", extra: environment, capabilities: Apps);
        await Error(readOnly, "dossier_upload", "not authorized", Upload(Guid.NewGuid(), "Denied.md"));
    }

    [Fact, Trait("Requirement", "index-composition"), Trait("Requirement", "index-mermaid-preview"), Trait("Requirement", "index-explicit-open")]
    public async Task PublishedIndex_AloneExposesItsAppAndPersistsADossier()
    {
        var (database, environment) = Paths();
        await using var server = await ServerProcess.StartAsync("index", extra: environment, capabilities: Apps);
        await SqlAsync(database, """
            INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES
            ('10000000-0000-0000-0000-000000000001', '20000000-0000-0000-0000-000000000001', 'team', 'Team');
            INSERT INTO Indexes (WorkspaceId, IndexKey, Title, Description) VALUES
            ('10000000-0000-0000-0000-000000000001', 'research', 'Research', '');
            INSERT INTO IndexFolders (FolderId, WorkspaceId, IndexKey, Name, NameKey) VALUES
            ('30000000-0000-0000-0000-000000000001', '10000000-0000-0000-0000-000000000001', 'research', 'Reports', 'REPORTS');
            """);

        var snapshot = await server.DiscoverAsync();
        Assert.Equal(new[] { "index_catalog", "index_create", "index_document_read", "index_document_summary_read",
            "index_document_summary_request", "index_document_summary_save", "index_document_summary_status",
            "index_dossier_activity", "index_dossier_edit", "index_dossier_list", "index_dossier_page_read", "index_dossier_read", "index_dossier_save",
            "index_dossier_source_read", "index_dossier_upload", "index_folder_create", "index_open", "index_project_workspace_link",
            "index_upload", "index_work_item_dossier_save" }, snapshot.Tools);
        Assert.Equal(snapshot.Tools, snapshot.Declarations.Where(feature => feature.Kind == "tool").Select(feature => feature.Name).Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "index_app", "index_diagram_renderer" }, snapshot.Resources);
        Assert.Equal(snapshot.Resources, snapshot.Declarations.Where(feature => feature.Kind == "resource")
            .Select(feature => feature.Name).Order(StringComparer.Ordinal));
        const string rendererUri = "epic://index/mermaid.js";
        var html = Assert.IsType<TextResourceContents>(Assert.Single((await server.Client.ReadResourceAsync(Uri)).Contents));
        Assert.Contains(rendererUri, html.Text);
        Assert.DoesNotContain("""globalThis["mermaid"]""", html.Text);
        var renderer = Assert.IsType<TextResourceContents>(Assert.Single((await server.Client.ReadResourceAsync(rendererUri)).Contents));
        Assert.Equal("text/javascript", renderer.MimeType);
        Assert.Contains("""globalThis["mermaid"]""", renderer.Text);
        var tools = await server.Client.ListToolsAsync();
        var open = Assert.Single(tools, tool => tool.Name == "index_open").ProtocolTool.Meta!;
        Assert.Equal(Uri, open["ui"]!["resourceUri"]!.GetValue<string>());
        Assert.Contains(open["openai/ui"]!["entrypoints"]!.AsArray(), item => item?["type"]?.GetValue<string>() == "thread");
        Assert.All(tools.Where(tool => tool.Name != "index_open"), tool =>
        {
            Assert.Null(tool.ProtocolTool.Meta?["ui"]?["resourceUri"]);
            Assert.Null(tool.ProtocolTool.Meta?["openai/outputTemplate"]);
            Assert.Null(tool.ProtocolTool.Meta?["openai/ui"]);
        });
        foreach (var name in new[] { "index_catalog", "index_create", "index_folder_create", "index_upload",
            "index_document_read", "index_dossier_edit", "index_dossier_upload", "index_dossier_save",
            "index_dossier_list", "index_dossier_read", "index_dossier_page_read", "index_dossier_source_read" })
        {
            var tool = Assert.Single(tools, tool => tool.Name == name);
            Assert.Equal(new[] { "model", "app" }, tool.ProtocolTool.Meta!["ui"]!["visibility"]!.AsArray()
                .Select(value => value!.GetValue<string>()));
        }
        Assert.True((await Call(server, "open")).GetProperty("opened").GetBoolean());
        var probe = await server.ProbeAsync();
        Assert.Equal("index", Assert.Single(probe.GetProperty("initializationCounts").EnumerateObject()).Name);

        var catalog = await Call(server, "catalog");
        Assert.Equal(WorkspaceId, catalog.GetProperty("workspaces")[0].GetProperty("id").GetString());
        var folderId = catalog.GetProperty("folders")[0].GetProperty("id").GetString();
        var dossier = WorkItemDossierSchema.Template.Replace("<title>", "Checkout", StringComparison.Ordinal)
            .Replace("## Executive summary", "## Executive summary\n\nCheckout evidence was reviewed.", StringComparison.Ordinal);
        var saved = await Call(server, "work_item_dossier_save", ("workspaceId", WorkspaceId), ("shortKey", "research"),
            ("folderId", folderId), ("fileName", "checkout.md"), ("markdown", dossier));
        Assert.Equal("Checkout", saved.GetProperty("title").GetString());
        Assert.Equal(saved.GetProperty("id").GetString(),
            (await Call(server, "catalog")).GetProperty("documents")[0].GetProperty("id").GetString());
        var schemaContext = Assert.Single((await server.ProbeAsync()).GetProperty("contexts").EnumerateArray(),
            context => context.GetProperty("assemblies").EnumerateArray()
                .Any(assembly => assembly.GetProperty("name").GetString() == "Epic.Labs.Index.Contracts"));
        Assert.Equal("Default", schemaContext.GetProperty("name").GetString());

    }

    private static (string Database, Dictionary<string, string?> Environment) Paths()
    {
        var directory = Path.Combine(ServerProcess.Repository, "artifacts", "tests", "index-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var database = Path.Combine(directory, "epic.db");
        return (database, new() { ["EPIC_DATABASE"] = database });
    }

    private static (string, object?)[] UploadArguments(string folderId, string file, string encoded) =>
        [("workspaceId", WorkspaceId), ("shortKey", "research"), ("folderId", folderId), ("fileName", file),
            ("contentBase64", encoded), ("title", null), ("description", null)];

    private static async Task<object?> ScalarAsync(string path, string sql)
    {
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        await db.OpenAsync();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    private static async Task SqlAsync(string path, string sql)
    {
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        await db.OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<JsonElement> Call(ServerProcess server, string operation, params (string, object?)[] args)
    {
        var result = await Invoke(server, operation, args);
        Assert.False(result.IsError == true, string.Join(" ", result.Content.OfType<TextContentBlock>().Select(item => item.Text)));
        return result.StructuredContent!.Value;
    }

    private static async Task Error(ServerProcess server, string operation, string message, params (string, object?)[] args)
    {
        var result = await Invoke(server, operation, args);
        Assert.True(result.IsError);
        Assert.Contains(message, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    private static async Task<CallToolResult> Invoke(ServerProcess server, string operation, params (string, object?)[] args) =>
        await server.Client.CallToolAsync("index_" + operation, args.ToDictionary(item => item.Item1, item => item.Item2));
}
