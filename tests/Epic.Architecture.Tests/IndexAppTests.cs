using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
    public async Task PublishedIndex_UploadsExactBytesAndRecoversInterruptedWrites()
    {
        var (database, root, environment) = Paths();
        var bytes = Encoding.UTF8.GetBytes("\uFEFF# Test quality\r\nSelected passage.\r\n");
        var encoded = Convert.ToBase64String(bytes);
        string folderId;
        string savedId;
        string summaryRequestId;

        await using (var server = await ServerProcess.StartAsync("findings,index,workspace", extra: environment, capabilities: Apps))
        {
            await SqlAsync(database, """
                INSERT INTO epic_workspaces (id, organization_id, code, name) VALUES
                ('10000000-0000-0000-0000-000000000001', '20000000-0000-0000-0000-000000000001', 'team', 'Team'),
                ('10000000-0000-0000-0000-000000000002', '20000000-0000-0000-0000-000000000002', 'team', 'Other Team');
                """);
            var html = Assert.IsType<TextResourceContents>(Assert.Single((await server.Client.ReadResourceAsync(Uri)).Contents));
            Assert.Equal("text/html;profile=mcp-app", html.MimeType);
            Assert.Contains("File explorer", html.Text);
            Assert.DoesNotMatch(@"<(?:script|link)\b[^>]*(?:src|href)=", html.Text[..html.Text.IndexOf("<script", StringComparison.Ordinal)]);
            var tools = await server.Client.ListToolsAsync();
            var upload = Assert.Single(tools, tool => tool.Name == "index_upload");
            Assert.Equal("ui://epic/workspace/app.html", upload.ProtocolTool.Meta!["ui"]!["resourceUri"]!.GetValue<string>());

            var catalog = await Call(server, "catalog");
            Assert.Equal(2, catalog.GetProperty("workspaces").GetArrayLength());
            await Call(server, "create", ("workspaceId", WorkspaceId), ("shortKey", "research"), ("title", "Research"), ("description", ""));
            await Error(server, "create", "already reserved", ("workspaceId", OtherWorkspaceId), ("shortKey", "research"),
                ("title", "Research"), ("description", ""));
            await Error(server, "folder_create", "240 characters", ("workspaceId", WorkspaceId), ("shortKey", "research"),
                ("name", new string('a', 200)));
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
            var destination = Path.Combine(root, "team", "index", "research", "uploads", "Reports");
            var savedPath = Path.Combine(destination, savedId + ".md");
            Assert.Equal(bytes, await File.ReadAllBytesAsync(savedPath));
            var readArgs = new (string, object?)[] { ("workspaceId", WorkspaceId), ("shortKey", "research"), ("documentId", savedId) };
            var summaryTool = Assert.Single(tools, item => item.Name == "index_document_summary_save");
            Assert.Null(summaryTool.ProtocolTool.Meta?["ui"]);
            var requestArgs = readArgs.Append(("suggestTitle", (object?)false)).ToArray();
            var firstRequest = await Call(server, "document_summary_request", requestArgs);
            var request = await Call(server, "document_summary_request", requestArgs);
            summaryRequestId = request.GetProperty("requestId").GetString()!;
            Assert.Equal(savedPath, request.GetProperty("path").GetString());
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
            Assert.Equal(bytes, await File.ReadAllBytesAsync(savedPath));
            var opened = await Call(server, "document_read", readArgs);
            Assert.Equal("# Test quality\r\nSelected passage.\r\n", opened.GetProperty("markdown").GetString());
            await Error(server, "document_read", "unavailable in this index",
                ("workspaceId", OtherWorkspaceId), ("shortKey", "research"), ("documentId", savedId));
            var changed = (byte[])bytes.Clone();
            changed[^3] = (byte)'!';
            await File.WriteAllBytesAsync(savedPath, changed);
            await Error(server, "document_read", "no longer matches", readArgs);
            await File.WriteAllBytesAsync(savedPath, bytes);

            var digest = Convert.ToHexString(SHA256.HashData(bytes));
            await File.WriteAllBytesAsync(Path.Combine(destination, "00000001.tmp"), bytes);
            await File.WriteAllBytesAsync(Path.Combine(destination, "00000002.md"), bytes);
            await File.WriteAllBytesAsync(Path.Combine(destination, "00000003.tmp"), [0xff]);
            await SqlAsync(database, $"""
                INSERT INTO index_documents (workspace_id, index_key, folder_id, id, original_file_name,
                    file_name_key, title, description, size, digest)
                VALUES
                ('{WorkspaceId}', 'research', '{folderId}', '00000001', 'Staged.md', 'STAGED.MD', 'Staged', '', {bytes.Length}, '{digest}'),
                ('{WorkspaceId}', 'research', '{folderId}', '00000002', 'Moved.md', 'MOVED.MD', 'Moved', '', {bytes.Length}, '{digest}'),
                ('{WorkspaceId}', 'research', '{folderId}', '00000003', 'Partial.md', 'PARTIAL.MD', 'Partial', '', {bytes.Length}, '{digest}'),
                ('{WorkspaceId}', 'research', '{folderId}', '00000004', 'Reserved.md', 'RESERVED.MD', 'Reserved', '', {bytes.Length}, '{digest}');
                """);
            Assert.Single((await Call(server, "catalog")).GetProperty("documents").EnumerateArray());
            await Error(server, "document_read", "unavailable in this index",
                ("workspaceId", WorkspaceId), ("shortKey", "research"), ("documentId", "00000001"));
        }

        environment["MCP_ALLOWED_ACTIONS"] = "index.read";
        await using var restarted = await ServerProcess.StartAsync("findings,index,workspace", extra: environment, capabilities: Apps);
        var documents = (await Call(restarted, "catalog")).GetProperty("documents").EnumerateArray().ToArray();
        Assert.Equal(3, documents.Length);
        var recovered = await Call(restarted, "document_read",
            ("workspaceId", WorkspaceId), ("shortKey", "research"), ("documentId", "00000001"));
        Assert.Contains("Selected passage.", recovered.GetProperty("markdown").GetString());
        var savedDocument = Assert.Single(documents, document => document.GetProperty("id").GetString() == savedId);
        Assert.Equal("First sentence. Second sentence. Third sentence.", savedDocument.GetProperty("description").GetString());
        Assert.True((await Call(restarted, "document_summary_status", ("requestId", summaryRequestId))).GetProperty("completed").GetBoolean());
        await Error(restarted, "document_summary_save", "not authorized",
            ("requestId", summaryRequestId), ("sentences", new[] { "Read only." }));
        var folderPath = Path.Combine(root, "team", "index", "research", "uploads", "Reports");
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(folderPath, "00000001.md")));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(folderPath, "00000002.md")));
        Assert.Empty(Directory.GetFiles(folderPath, "*.tmp"));
        await Error(restarted, "upload", "not authorized", UploadArguments(folderId, "Read only.md", encoded));
    }

    private static (string Database, string Root, Dictionary<string, string?> Environment) Paths()
    {
        var directory = Path.Combine(ServerProcess.Repository, "artifacts", "tests", "index-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var database = Path.Combine(directory, "epic.db");
        var root = Path.Combine(directory, "uploads");
        return (database, root, new() { ["EPIC_DATABASE"] = database, ["EPIC_INDEX_UPLOAD_ROOT"] = root });
    }

    private static (string, object?)[] UploadArguments(string folderId, string file, string encoded) =>
        [("workspaceId", WorkspaceId), ("shortKey", "research"), ("folderId", folderId), ("fileName", file),
            ("contentBase64", encoded), ("title", null), ("description", null)];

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
