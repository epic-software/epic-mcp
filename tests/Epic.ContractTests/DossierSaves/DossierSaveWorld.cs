using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.ContractTests.ConnectedMode;
using Epic.Index;
using Epic.Mcp.Host;
using Epic.Requests;
using Epic.Testing;
using Epic.Workspace.Data.Sql;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.DossierSaves;

/// <summary>
/// A standalone installation with one index that holds one document, for tests that save a dossier over the wire as a
/// client does.
/// </summary>
internal sealed class DossierSaveWorld : IAsyncDisposable
{
    /// <summary>
    /// The key of the index.
    /// </summary>
    internal const string Key = "wire";

    /// <summary>
    /// A passage that the document holds.
    /// </summary>
    internal const string Passage = "An exact passage.";

    private const string SaveTool = "index_dossier_save";
    private readonly IndexRequestDoor _door;

    private DossierSaveWorld(IndexRequestDoor door, IndexTestApplication application, string documentId)
    {
        _door = door;
        Application = application;
        DocumentId = documentId;
    }

    /// <summary>
    /// Gets the application operations over the database of the installation.
    /// </summary>
    internal IndexTestApplication Application { get; }

    /// <summary>
    /// Gets the ID of the document of the index.
    /// </summary>
    internal string DocumentId { get; }

    /// <summary>
    /// Starts the installation.
    /// </summary>
    /// <param name="database">The path of a database file that does not exist yet.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The installation; dispose it to stop the server.</returns>
    internal static async Task<DossierSaveWorld> StartAsync(string database, CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(database, cancellationToken: cancellationToken);
        var application = new IndexTestApplication(new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database)));
        await application.Catalogs.CreateIndexAsync(CatalogSeed.Workspace, Key, "Wire contracts", "", cancellationToken);
        IndexFolder folder = await application.Catalogs.CreateFolderAsync(CatalogSeed.Workspace, Key, "Sources", cancellationToken);
        UploadResult uploaded = await application.Documents.UploadAsync(new(Guid.NewGuid(), new(CatalogSeed.Workspace, Key), folder.Id, "evidence.md", null,
            "Evidence", null, "# Evidence\n\n" + Passage), cancellationToken);
        IndexRequestDoor door = await IndexRequestDoor.OpenAsync(InstallationKind.Standalone, database, new CapabilityAuthorization(null), cancellationToken);
        return new(door, application, uploaded.Receipt.DocumentId);
    }

    /// <summary>
    /// Writes a new dossier whose main page embeds one statement that cites the document, as a client sends it.
    /// </summary>
    /// <returns>The draft, which a test may change.</returns>
    internal JsonObject Draft()
    {
        var statement = Guid.NewGuid();
        return JsonSerializer.SerializeToNode(new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Gateway", "", "Summary",
            new(Guid.NewGuid(), "Main", "Body", [new(statement, 4)]), [], [DocumentId],
            [new(Guid.NewGuid(), statement, " claim", [new("Evidence", "evidence.md", Passage, DateTimeOffset.UnixEpoch, DocumentId: DocumentId)])]),
            JsonSerializerOptions.Web)!.AsObject();
    }

    /// <summary>
    /// Saves a draft through <c>index_dossier_save</c>.
    /// </summary>
    /// <param name="draft">The draft.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <param name="shortKey">The key of the index to save it in.</param>
    /// <returns>The result of the tool.</returns>
    internal async Task<CallToolResult> SaveAsync(JsonObject draft, CancellationToken cancellationToken, string shortKey = Key) =>
        await _door.Client.CallToolAsync(SaveTool, new Dictionary<string, object?>
        {
            ["workspaceId"] = CatalogSeed.Workspace,
            ["shortKey"] = shortKey,
            ["draft"] = draft
        }, cancellationToken: cancellationToken);

    /// <summary>
    /// Counts the dossiers of the index.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The number of dossiers.</returns>
    internal async Task<int> CountAsync(CancellationToken cancellationToken) =>
        (await Application.Dossiers.ListDossiersAsync(CatalogSeed.Workspace, Key, cancellationToken)).Count;

    /// <summary>
    /// Reads how a save was refused: the kind, the write outcome and the message.
    /// </summary>
    /// <param name="result">The result of a save.</param>
    /// <returns>The three, with null for what the result does not state.</returns>
    internal static (string? Kind, string? WriteOutcome, string Message) RefusalOf(CallToolResult result)
    {
        (string? kind, _, string? writeOutcome) = ConnectedIndexServer.FailureOf(result);
        return (kind, writeOutcome, ConnectedIndexServer.MessageOf(result));
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => _door.DisposeAsync();
}
