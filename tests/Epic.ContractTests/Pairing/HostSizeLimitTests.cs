using Epic.ContractTests.ConnectedMode;
using Epic.Index;
using Epic.Index.Pairing;
using Epic.Modules.Index.Pairing;
using Epic.Testing;
using Epic.Workspace.Data.Sql;

namespace Epic.ContractTests.Pairing;

/// <summary>
/// Plans a publish over the real storages: a database on this PC, and a host that states how large a write may be.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class HostSizeLimitTests : IDisposable
{
    private const string Key = "designs";
    private readonly TemporaryDirectory _directory = new();

    /// <summary>
    /// Removes the databases.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The size of a request is that of all it carries. Both documents have the same content, and only the one with a
    /// long description does not fit.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_ForAHostThatStatesItsLargestWrite_LeavesTheDocumentWhoseRequestDoesNotFit(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication thisPc = await PlaceAsync("pc.db", cancellationToken);
        IndexTestApplication onTheHost = await PlaceAsync("host.db", cancellationToken);
        await thisPc.Catalogs.CreateIndexAsync(CatalogSeed.Workspace, Key, "Technical designs", "", cancellationToken);
        Guid folder = (await thisPc.Catalogs.CreateFolderAsync(CatalogSeed.Workspace, Key, "Reports", cancellationToken)).Id;
        Task<UploadResult> UploadAsync(string fileName, string description) => thisPc.Documents.UploadAsync(
            new(Guid.NewGuid(), new(CatalogSeed.Workspace, Key), folder, fileName, null, "Title", description, "# Text"), cancellationToken);
        await UploadAsync("plain.md", "");
        await UploadAsync("described.md", new string('d', 1500));
        var host = new ReferenceIndexHost(onTheHost.Catalogs, onTheHost.Documents, ConnectedIndex.Token, onTheHost.Dossiers)
        {
            Offered = IndexContractOperations.All,
            MaximumWriteBytes = 1000
        };
        await using var connected = new ConnectedIndex(host);
        var sut = new IndexPairing(new StoragePlace(new(thisPc.Catalogs, thisPc.Documents, thisPc.Dossiers)),
            new StoragePlace(new(connected.Catalogs, connected.Documents, connected.Dossiers)));

        // Act
        PublishPlan plan = await sut.PlanAsync(new(CatalogSeed.Workspace, Key), null, false, cancellationToken);

        // Assert
        await Assert.That(plan.WouldSend.Where(static step => step.Kind == PairedKind.Document).Select(static step => step.Name))
            .IsEquivalentTo(["plain.md"]);
        await Assert.That(plan.WouldLeave.Select(static step => $"{step.Name}: {step.Reason}"))
            .IsEquivalentTo(["described.md: It is larger than the host takes."]);
    }

    private async Task<IndexTestApplication> PlaceAsync(string name, CancellationToken cancellationToken)
    {
        string database = Path.Combine(_directory.Path, name);
        await TestDatabase.CreateAsync(database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(database, cancellationToken: cancellationToken);
        return new(new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database)));
    }
}
