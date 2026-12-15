using Epic.ContractTests.ConnectedMode;
using Epic.Index;
using Epic.Index.Pairing;
using Epic.Modules.Index.Pairing;
using Epic.Modules.Index.Publishing;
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
    [EpicRequirement("REQ-C27")]
    public async Task Plan_ForAHostThatStatesItsLargestWrite_LeavesTheDocumentWhoseRequestDoesNotFit(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication thisPc = await PlaceAsync("pc.db", cancellationToken);
        IndexTestApplication onTheHost = await PlaceAsync("host.db", cancellationToken);
        await thisPc.Catalogs.CreateIndexAsync(CatalogSeed.Workspace, Key, "Technical designs", "", cancellationToken);
        Guid folder = (await thisPc.Catalogs.CreateFolderAsync(CatalogSeed.Workspace, Key, "Reports", cancellationToken)).Id;
        Task<UploadResult> UploadAsync(string fileName, string description) => thisPc.Documents.UploadAsync(
            new(Guid.NewGuid(), new(CatalogSeed.Workspace, Key), folder, fileName, null, "Title", description, "# Text"), cancellationToken);
        await UploadAsync("plain.md", "Fits");
        await UploadAsync("described.md", new string('d', 1500));
        var host = new ReferenceIndexHost(onTheHost.Catalogs, onTheHost.Documents, ConnectedIndex.Token, onTheHost.Dossiers)
        {
            Offered = IndexContractOperations.All,
            MaximumWriteBytes = 1000
        };
        await using var connected = new ConnectedIndex(host);
        var sut = new IndexPairing(new StoragePlace(new(thisPc.Catalogs, thisPc.Documents, thisPc.Dossiers, Offer: null)),
            new StoragePlace(connected.Operations with { Dossiers = new ForwardingDossiers(connected.Dossiers) }));

        // Act
        PublishPlan plan = await sut.PlanAsync(new(CatalogSeed.Workspace, Key), null, false, cancellationToken);
        var comparison = LocalCopyComparisonResult.From(new(plan.Comparison, plan));

        // Assert
        await Assert.That(plan.WouldSend.Where(static step => step.Kind == PairedKind.Document).Select(static step => step.Name))
            .IsEquivalentTo(["plain.md"]);
        await Assert.That(plan.WouldLeave.Select(static step => $"{step.Name}: {step.Reason}"))
            .IsEquivalentTo(["described.md: It is larger than the host takes."]);
        LocalCopyThing sent = comparison.Things.Single(thing => thing.Name == "plain.md");
        LocalCopyThing left = comparison.Things.Single(thing => thing.Name == "described.md");
        await Assert.That((sent.Title, sent.Description)).IsEqualTo(("Title", "Fits"));
        await Assert.That(left.Title).IsNull();
        await Assert.That(left.Description).IsNull();
    }

    // A provider can wrap just the declared dossier operations without knowing the document size limit.
    private sealed class ForwardingDossiers(IIndexDossiers inner) : IIndexDossiers
    {
        public Task<IReadOnlyList<DossierEntry>> ListDossiersAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
            inner.ListDossiersAsync(workspaceId, shortKey, cancellationToken);

        public Task<DossierEntry> SaveDossierAsync(Guid workspaceId, string shortKey, DossierDraft draft, CancellationToken cancellationToken) =>
            inner.SaveDossierAsync(workspaceId, shortKey, draft, cancellationToken);

        public Task<DossierEntry> UploadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
            Guid? folderId, string fileName, string? contentBase64, string? contentText, string? title, string? executiveSummary,
            CancellationToken cancellationToken) =>
            inner.UploadDossierSourceAsync(workspaceId, shortKey, dossierId, uploadRevisionId, folderId, fileName, contentBase64,
                contentText, title, executiveSummary, cancellationToken);

        public Task<DossierRead> ReadDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId,
            CancellationToken cancellationToken) => inner.ReadDossierAsync(workspaceId, shortKey, dossierId, revisionId, cancellationToken);

        public Task<DossierPageRead> ReadDossierPageAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, Guid pageId,
            CancellationToken cancellationToken) => inner.ReadDossierPageAsync(workspaceId, shortKey, dossierId, revisionId, pageId, cancellationToken);

        public Task<string> ReadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, string documentId,
            CancellationToken cancellationToken) => inner.ReadDossierSourceAsync(workspaceId, shortKey, dossierId, revisionId, documentId, cancellationToken);

        public Task<DossierDraft> EditDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, CancellationToken cancellationToken) =>
            inner.EditDossierAsync(workspaceId, shortKey, dossierId, cancellationToken);

        public Task<DossierActivityResult> ReadDossierActivityAsync(Guid workspaceId, string shortKey, Guid dossierId, int? beforeSequence,
            CancellationToken cancellationToken) => inner.ReadDossierActivityAsync(workspaceId, shortKey, dossierId, beforeSequence, cancellationToken);
    }

    private async Task<IndexTestApplication> PlaceAsync(string name, CancellationToken cancellationToken)
    {
        string database = Path.Combine(_directory.Path, name);
        await TestDatabase.CreateAsync(database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(database, cancellationToken: cancellationToken);
        return new(new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database)));
    }
}
