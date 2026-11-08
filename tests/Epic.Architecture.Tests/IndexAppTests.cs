using System.Text;
using System.Text.Json;
using Epic.Contracts.Dossiers;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Requirement", "index-upload")]
public sealed class IndexAppTests
{
    private const string Uri = "ui://epic/index/app.html";
    private const string WorkspaceId = "10000000-0000-0000-0000-000000000001";
    private const string OtherWorkspaceId = "10000000-0000-0000-0000-000000000002";
    private static readonly ClientCapabilities Apps = JsonSerializer.Deserialize<ClientCapabilities>(
        """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")!;

    [Fact]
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
            Assert.Contains("File explorer", html.Text);
            Assert.DoesNotMatch(@"<(?:script|link)\b[^>]*(?:src|href)=", html.Text[..html.Text.IndexOf("<script", StringComparison.Ordinal)]);
            var tools = await server.Client.ListToolsAsync();
            var upload = Assert.Single(tools, tool => tool.Name == "index_upload");
            var uploadUi = upload.ProtocolTool.Meta!["ui"]!;
            Assert.Equal(Uri, uploadUi["resourceUri"]!.GetValue<string>());
            Assert.Equal("app", Assert.Single(uploadUi["visibility"]!.AsArray())!.GetValue<string>());
            var addDocument = Assert.Single(tools, tool => tool.Name == "index_work_item_dossier_save");
            Assert.Null(addDocument.ProtocolTool.Meta?["ui"]);
            var catalogTool = Assert.Single(tools, tool => tool.Name == "index_catalog");
            Assert.Contains("model", catalogTool.ProtocolTool.Meta!["ui"]!["visibility"]!.AsArray().Select(value => value!.GetValue<string>()));

            var catalog = await Call(server, "catalog");
            Assert.Equal(2, catalog.GetProperty("workspaces").GetArrayLength());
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
        await using var restarted = await ServerProcess.StartAsync("index", extra: environment, capabilities: Apps);

        var persistedCatalog = await Call(restarted, "catalog");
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

    [Fact, Trait("Requirement", "index-composition")]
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
            "index_document_summary_request", "index_document_summary_save", "index_document_summary_status", "index_folder_create",
            "index_open", "index_upload", "index_work_item_dossier_save" }, snapshot.Tools);
        Assert.Equal(snapshot.Tools, snapshot.Declarations.Where(feature => feature.Kind == "tool").Select(feature => feature.Name).Order(StringComparer.Ordinal));
        Assert.Equal("index_app", Assert.Single(snapshot.Resources));
        var tools = await server.Client.ListToolsAsync();
        var open = Assert.Single(tools, tool => tool.Name == "index_open").ProtocolTool.Meta!;
        Assert.Equal(Uri, open["ui"]!["resourceUri"]!.GetValue<string>());
        Assert.Contains(open["openai/ui"]!["entrypoints"]!.AsArray(), item => item?["type"]?.GetValue<string>() == "thread");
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
                .Any(assembly => assembly.GetProperty("name").GetString() == "Epic.Contracts"));
        Assert.Equal("module:index", schemaContext.GetProperty("name").GetString());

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
