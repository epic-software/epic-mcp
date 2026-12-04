using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Testing;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

[Property("Requirement", "index-upload")]
[ParallelGroup("Published hosts")]
public sealed class IndexAppTests
{
    private static string Sut => ServerProcess.PublishRoot;

    private const string WorkspaceId = "10000000-0000-0000-0000-000000000001";
    private static readonly ClientCapabilities s_apps = JsonSerializer.Deserialize<ClientCapabilities>(
        """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")!;

    [Test]
    public async Task PublishedIndex_ReplaysOneUploadReceiptAcrossTwoConcurrentHostsAndRestart()
    {
        // Arrange
        (string? database, Dictionary<string, string?>? environment) = Paths();
        (string, object?)[] request;

        // Act
        string id;

        // Assert
        await using (ServerProcess server = await ServerProcess.StartAsync("index,workspace", Sut, extra: environment, capabilities: s_apps))
        {
            await SqlAsync(database, """
                INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES
                ('10000000-0000-0000-0000-000000000001', '20000000-0000-0000-0000-000000000001', 'team', 'Team');
                """);
            await Call(server, "create", ("workspaceId", WorkspaceId), ("shortKey", "research"), ("title", "Research"), ("description", ""));
            JsonElement folder = await Call(server, "folder_create", ("workspaceId", WorkspaceId), ("shortKey", "research"), ("name", "Sources"));
            request = UploadArguments(folder.GetProperty("id").GetString()!, "Evidence.md", Convert.ToBase64String(Encoding.UTF8.GetBytes("Evidence")));
            await using ServerProcess second = await ServerProcess.StartAsync("index,workspace", Sut, extra: environment, capabilities: s_apps);
            JsonElement[] results = await Task.WhenAll(Enumerable.Range(0, 8).Select(number => Call(number % 2 == 0 ? server : second, "upload", request)));
            await Assert.That(results.Where(result => result.GetProperty("created").GetBoolean())).HasSingleItem();
            id = results[0].GetProperty("receipt").GetProperty("documentId").GetString()!;
            foreach (JsonElement result in results)
            {
                await Assert.That(result.GetProperty("receipt").GetProperty("documentId").GetString()).IsEqualTo(id);
            }
            var distinctReceipts = results.Select(result => result.GetProperty("receipt").GetRawText()).Distinct().ToArray();
            await Assert.That(distinctReceipts).HasSingleItem();
            McpClientTool tool = await Assert.That((await server.Client.ListToolsAsync()).Where(item => item.Name == "index_upload")).HasSingleItem();
            await Assert.That(tool.ProtocolTool.InputSchema.GetProperty("required").EnumerateArray().Select(value => value.GetString())).Contains("uploadId");
        }

        await using ServerProcess restarted = await ServerProcess.StartAsync("index,workspace", Sut, extra: environment, capabilities: s_apps);
        JsonElement replay = await Call(restarted, "upload", request);
        await Assert.That(replay.GetProperty("receipt").GetProperty("documentId").GetString()).IsEqualTo(id);
        await Assert.That(replay.GetProperty("created").GetBoolean()).IsFalse();
        await Assert.That(await ScalarAsync(database, "SELECT count(*) FROM IndexDocuments")).IsEqualTo(1L);
        await Assert.That(await ScalarAsync(database, "SELECT count(*) FROM IndexUploadReceipts")).IsEqualTo(1L);
        (string, object?)[] changed = request.Select(item => item.Item1 == "contentBase64"
            ? (item.Item1, (object?)Convert.ToBase64String(Encoding.UTF8.GetBytes("Changed"))) : item).ToArray();
        await Error(restarted, "upload", "different request", changed);
    }

    private static (string Database, Dictionary<string, string?> Environment) Paths()
    {
        var directory = Path.Combine(PreparedPackages.WorkRoot, "index-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var database = Path.Combine(directory, "epic.db");
        return (database, new() { ["EPIC_DATABASE"] = database });
    }

    private static (string, object?)[] UploadArguments(string folderId, string file, string encoded) =>
        [("uploadId", Guid.NewGuid()), ("workspaceId", WorkspaceId), ("shortKey", "research"), ("folderId", folderId), ("fileName", file),
            ("contentBase64", encoded), ("title", null), ("description", null)];

    private static async Task<object?> ScalarAsync(string path, string sql)
    {
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        await db.OpenAsync();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    private static async Task SqlAsync(string path, string sql)
    {
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        await db.OpenAsync();
        await using SqliteCommand command = db.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<JsonElement> Call(ServerProcess server, string operation, params (string, object?)[] args)
    {
        CallToolResult result = await Invoke(server, operation, args);
        await Assert.That(result.IsError == true).IsFalse().Because(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(item => item.Text)));
        return result.StructuredContent!.Value;
    }

    private static async Task Error(ServerProcess server, string operation, string message, params (string, object?)[] args)
    {
        CallToolResult result = await Invoke(server, operation, args);
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).Contains(message);
    }

    private static async Task<CallToolResult> Invoke(ServerProcess server, string operation, params (string, object?)[] args) =>
        await server.Client.CallToolAsync("index_" + operation, args.ToDictionary(item => item.Item1, item => item.Item2));
}
