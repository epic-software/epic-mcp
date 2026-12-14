using System.Text;
using System.Text.Json;
using Epic.Mcp.Host;
using Epic.Testing;
using Epic.Workspace.Data.Sql;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Reads one stored document in both modes: as the host that keeps it does, over its own store, and through a
/// connected installation. The text and the offsets are the same, also where the document starts with characters that
/// look like a byte order mark.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedIndexByteOrderMarkTests : IDisposable
{
    private const string Key = "wire";

    // The character of a byte order mark, which in the middle of a text is an ordinary character.
    private const char Mark = (char)0xFEFF;
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// A file may start with the byte order mark of its encoding. One mark is not part of the text, and the host that
    /// keeps the file leaves it out. What follows it is the text, also when that starts with the same character.
    /// </summary>
    /// <param name="marks">The number of these characters that the file starts with.</param>
    /// <param name="kept">The number of them that belong to the text.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C02")]
    [Arguments(0, 0)]
    [Arguments(1, 0)]
    [Arguments(2, 1)]
    [Arguments(3, 2)]
    public async Task DocumentRead_FileThatStartsWithByteOrderMarks_GivesTheSameTextAndOffsetsInBothModes(int marks, int kept,
        CancellationToken cancellationToken)
    {
        // Arrange
        const string Text = "# Evidence";
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        var local = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));
        IndexTestApplication.IndexToolCalls standalone = local.Tools(new CapabilityAuthorization(null));
        var host = new ReferenceIndexHost(local.Catalogs, local.Documents, ConnectedIndex.Token);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);
        Guid workspaceId = CatalogSeed.Workspace;
        await local.Catalogs.CreateIndexAsync(workspaceId, Key, "Wire contracts", "", cancellationToken);
        Guid folderId = (await local.Catalogs.CreateFolderAsync(workspaceId, Key, "Sources", cancellationToken)).Id;
        CallToolResult uploaded = await server.CallAsync("index_upload", new
        {
            uploadId = new Guid("10000000-0000-0000-0000-000000000021"),
            workspaceId,
            shortKey = Key,
            folderId,
            fileName = "evidence.md",
            contentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(new string(Mark, marks) + Text)),
            storage = "connected"
        }, cancellationToken);
        string documentId = uploaded.StructuredContent!.Value.GetProperty("receipt").GetProperty("documentId").GetString()!;

        // Act
        CallToolResult alone = standalone.Read(workspaceId, Key, documentId);
        CallToolResult connected = await server.CallAsync("index_document_read", new { workspaceId, shortKey = Key, documentId }, cancellationToken);

        // Assert
        string expected = new string(Mark, kept) + Text;
        await Assert.That((Markdown(alone), Markdown(connected))).IsEqualTo((expected, expected));
        await Assert.That(Window(connected)).IsEqualTo(Window(alone));
    }

    private static string? Markdown(CallToolResult result) => Content(result).GetProperty("markdown").GetString();

    private static string Window(CallToolResult result) => Content(result).GetProperty("window").GetRawText();

    private static JsonElement Content(CallToolResult result) => result.StructuredContent!.Value;
}
