using Epic.ContractTests.ConnectedMode;
using Epic.ContractTests.IndexPublishing;
using Epic.Index;
using Epic.Mcp.Host;
using Epic.Modules.Index.Pairing;
using Epic.Testing;
using Epic.Workspace.Data.Sql;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedIndexTools;

/// <summary>
/// Verifies what a caller is told on an installation whose allow-list leaves out <c>index.share</c>. Index itself is
/// allowed there, so the refusal speaks of the host and says what still works.
/// </summary>
[Property("Boundary", "Contract")]
[EpicRequirement("REQ-C22")]
public sealed class DeniedShareTests : IDisposable
{
    private const string Key = "wire";
    private const string Denied = "This installation may not write to the host. Nothing was stored.";
    private static readonly Guid s_dossier = new("10000000-0000-0000-0000-000000000072");
    private readonly TemporaryDirectory _directory = new();

    /// <summary>
    /// Releases the directory of the two databases.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// A write that names the connected storage is refused with the reason and the way that is left, and the host is
    /// asked nothing.
    /// </summary>
    /// <param name="tool">The name of a tool that writes and takes a storage.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments("index_create")]
    [Arguments("index_folder_create")]
    [Arguments("index_upload")]
    [Arguments("index_dossier_save")]
    [Arguments("index_dossier_upload")]
    public async Task Write_ForTheHostWithoutThePermission_SaysThatTheHostIsTheReasonAndLocalIsLeft(string tool, CancellationToken cancellationToken)
    {
        // Arrange
        (ReferenceIndexHost host, ConnectedIndexServer server) = await StartAsync(cancellationToken);
        await using ConnectedIndexServer disposed = server;

        // Act
        CallToolResult refused = await server.CallAsync(tool, Arguments(tool, "connected"), cancellationToken);

        // Assert
        (string? kind, _, string? writeOutcome) = ConnectedIndexServer.FailureOf(refused);
        await Assert.That((kind, writeOutcome, ConnectedIndexServer.MessageOf(refused), host.Exchanges.Count))
            .IsEqualTo(("Forbidden", "Rejected", Denied + " A write with storage local is still possible.", 0));
    }

    /// <summary>
    /// What the refusal says is true: the same call with the local storage is stored.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Write_ForThisPcWithoutThePermission_IsStored(CancellationToken cancellationToken)
    {
        // Arrange
        (_, ConnectedIndexServer server) = await StartAsync(cancellationToken);
        await using ConnectedIndexServer disposed = server;

        // Act
        CallToolResult created = await server.CallAsync("index_create", Arguments("index_create", "local"), cancellationToken);

        // Assert
        await Assert.That(created.IsError is true).IsFalse().Because(ConnectedIndexServer.MessageOf(created));
    }

    /// <summary>
    /// A publish has no storage to name, so its refusal does not point at one.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_WithoutThePermission_DoesNotPointAtAStorage(CancellationToken cancellationToken)
    {
        // Arrange
        await using IndexPublishingSession session = await IndexPublishingSession.StartAsync(new ScriptedIndexPairing(), new InMemoryPublishReceipts(),
            cancellationToken, "accept", authorization: new CapabilityAuthorization("index.read,index.write"));

        // Act
        CallToolResult refused = await session.CallAsync("index_publish", new { plan = TransferSamples.Plan().ToText() }, cancellationToken);

        // Assert
        await Assert.That(IndexRequestDoor.ReceiptOf(refused)["message"]!.GetValue<string>()).IsEqualTo(Denied);
    }

    private static object Arguments(string tool, string storage)
    {
        Guid workspaceId = CatalogSeed.Workspace;
        return tool switch
        {
            "index_create" => new { workspaceId, shortKey = Key, title = "Wire contracts", storage },
            "index_folder_create" => new { workspaceId, shortKey = Key, name = "Sources", storage },
            "index_upload" => new { uploadId = s_dossier, workspaceId, shortKey = Key, folderId = s_dossier, fileName = "Notes.md", contentText = "# Notes", storage },
            "index_dossier_save" => new
            {
                workspaceId,
                shortKey = Key,
                draft = new DossierDraft(s_dossier, s_dossier, null, "Dossier", "", "Summary", new DossierPageDraft(s_dossier, "Main", "Main body"), [], [], []),
                storage
            },
            "index_dossier_upload" => new
            {
                workspaceId,
                shortKey = Key,
                dossierId = s_dossier,
                uploadRevisionId = s_dossier,
                fileName = "Notes.md",
                contentText = "# Notes",
                storage
            },
            _ => throw new InvalidOperationException($"No arguments are known for {tool}.")
        };
    }

    // A server without the permission to write to the host, over a host and a local database with one workspace each.
    private async Task<(ReferenceIndexHost Host, ConnectedIndexServer Server)> StartAsync(CancellationToken cancellationToken)
    {
        string onTheHost = await DatabaseAsync("host.db", cancellationToken);
        var shared = new IndexTestApplication(new IndexTestStore(onTheHost, new SqliteWorkspaceCatalogQueryService(onTheHost)));
        var host = new ReferenceIndexHost(shared.Catalogs, shared.Documents, ConnectedIndex.Token, shared.Dossiers) { Offered = IndexContractOperations.All };
        return (host, await ConnectedIndexServer.StartAsync(host, cancellationToken, localDatabase: await DatabaseAsync("local.db", cancellationToken),
            authorization: new CapabilityAuthorization("index.read,index.write")));
    }

    private async Task<string> DatabaseAsync(string file, CancellationToken cancellationToken)
    {
        string database = Path.Combine(_directory.Path, file);
        await TestDatabase.CreateAsync(database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(database, cancellationToken: cancellationToken);
        return database;
    }
}
