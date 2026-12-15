using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Lists;
using Epic.Index.Pairing;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Modules.Index.Pairing;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Lists one SQLite store once with a local read and once through a reference host that reads its pages from that
/// store by key, one entry a page, and compares the two. The pages of such a host follow the order of the keys of its
/// storage, and the connector sorts the joined pages into the order of a local read.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class IndexApiPagedHostTests : IDisposable
{
    private const string Key = "k1";
    private static readonly Guid s_zulu = new("10000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_alpha = new("10000000-0000-0000-0000-0000000000a2");
    private static readonly Guid s_sources = new("10000000-0000-0000-0000-0000000000b1");
    private static readonly Guid s_notes = new("10000000-0000-0000-0000-0000000000b2");
    private static readonly Guid s_archive = new("10000000-0000-0000-0000-0000000000b3");
    private static readonly Guid s_kappa = new("10000000-0000-0000-0000-0000000000c1");
    private static readonly Guid s_beta = new("10000000-0000-0000-0000-0000000000c2");
    private static readonly Guid s_alphaDossier = new("10000000-0000-0000-0000-0000000000c3");
    private static readonly DateTimeOffset s_now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The original escaped description exceeds the connector limit. Both host readers must reach the next index.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CatalogAsync_OversizedLegacyDescription_ReachesLaterIndexesAndKeepsTheOriginal(bool readByKey,
        CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        string description = new('é', 1_800_000);
        await IndexStoreSeed.IndexesAsync(Database, [
            new KnowledgeIndex(CatalogSeed.Workspace, Key, "First", description),
            KnowledgeIndex.Create(CatalogSeed.Workspace, "k2", "Second", "Intact")], cancellationToken);
        var store = new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database));
        var local = new IndexTestApplication(store);
        var host = new ReferenceIndexHost(local.Catalogs, local.Documents, ConnectedIndex.Token,
            pages: readByKey ? new IndexPagedLists(store, store) : null);
        await using var index = new ConnectedIndex(host, pageBytes: 1);

        IndexCatalog listed = await index.Catalogs.CatalogAsync(cancellationToken);

        await Assert.That(listed.Indexes).IsEquivalentTo([
            new IndexEntry(CatalogSeed.Workspace, Key, "First", description[..2047] + "…"),
            new IndexEntry(CatalogSeed.Workspace, "k2", "Second", "Intact")], CollectionOrdering.Matching);
        IndexCatalog retained = await local.Catalogs.CatalogAsync(cancellationToken);
        await Assert.That(retained.Indexes[0].Description).IsEqualTo(description);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_HostThatReadsItsPagesByKey_ListsWhatALocalReadOfTheSameStoreLists(CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication local, ReferenceIndexHost host) = await StoreAsync(cancellationToken);
        IndexCatalog stored = await local.Catalogs.CatalogAsync(cancellationToken);
        await using var index = new ConnectedIndex(host, pageBytes: 1);

        // Act
        IndexCatalog listed = await index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That(listed.Indexes.Select(static entry => entry.ShortKey)).IsEquivalentTo(["k3", "k0", "k2", "k1"], CollectionOrdering.Matching);
        await Assert.That(listed.Workspaces.Select(static workspace => workspace.Name))
            .IsEquivalentTo(["Alpha", "Fixture workspace", "Zulu"], CollectionOrdering.Matching);
        await Assert.That(listed.Indexes).IsEquivalentTo(stored.Indexes, CollectionOrdering.Matching);
        await Assert.That(listed.Workspaces).IsEquivalentTo(stored.Workspaces, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Fetch leaves incomplete labels on the host while still copying an unrelated document in full.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C16")]
    [EpicRequirement("REQ-C14")]
    public async Task FetchAsync_LegacySourcePreviews_LeavesTheOriginalsReadableAndCopiesOnlyCompleteEntries(CancellationToken cancellationToken)
    {
        (IndexTestApplication original, ReferenceIndexHost host) = await StoreAsync(cancellationToken);
        string text = new('é', 750_000);
        string fileName = text + ".md";
        await using (EpicDbContext db = EpicDbContextFactory.Create(Database))
        {
            await db.Database.ExecuteSqlAsync($"""
                UPDATE IndexFolders SET Name = {text}, NameKey = {IndexNameKey.Write(text)} WHERE Name = 'notes';
                UPDATE IndexDocuments SET OriginalFileName = {fileName}, FileNameKey = {IndexNameKey.Write(fileName)} WHERE DocumentId = '0123abca';
                UPDATE IndexDocuments SET Description = {text} WHERE DocumentId = '0123abc0';
                """, cancellationToken);
        }

        await using var connected = new ConnectedIndex(host, pageBytes: 1);
        IndexTestApplication pc = await IndexRequestDoor.CreateWorldAsync(Path.Combine(_directory.Path, "pc.db"), CatalogSeed.Workspace, cancellationToken);
        var pairing = new IndexPairing(new StoragePlace(new(pc.Catalogs, pc.Documents, pc.Dossiers, Offer: null)), new StoragePlace(connected.Operations));

        IndexTransfer fetched = await pairing.FetchAsync(new(CatalogSeed.Workspace, Key), null, false, cancellationToken);

        await Assert.That(fetched.Stopped).IsNull();
        await Assert.That(fetched.Steps.Where(step => step.Kind == PairedKind.Document && step.Fate == TransferFate.Left).Select(step => step.Id))
            .IsEquivalentTo(["0123abca", "0123abcc", "0123abc0"]);
        IndexSources copied = await pc.Catalogs.SourcesAsync(CatalogSeed.Workspace, Key, cancellationToken);
        await Assert.That(copied.Documents.Select(document => document.Id)).IsEquivalentTo(["0123abcb"]);
        await Assert.That(copied.Folders.Select(folder => folder.Name)).IsEquivalentTo(["Archive", "Sources"]);
        IndexSources retained = await original.Catalogs.SourcesAsync(CatalogSeed.Workspace, Key, cancellationToken);
        await Assert.That(retained.Folders.Single(folder => folder.Id == s_notes).Name).IsEqualTo(text);
        await Assert.That(retained.Documents.Single(doc => doc.Id == "0123abca").OriginalFileName).IsEqualTo(fileName);
        await Assert.That(retained.Documents.Single(doc => doc.Id == "0123abc0").Description).IsEqualTo(text);
        byte[] bytes = await connected.Documents.ReadOriginalAsync(CatalogSeed.Workspace, Key, "0123abca", cancellationToken);
        await Assert.That(System.Text.Encoding.UTF8.GetString(bytes)).IsEqualTo("# Evidence");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task SourcesAsync_HostThatReadsItsPagesByKey_ListsWhatALocalReadOfTheSameStoreLists(CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication local, ReferenceIndexHost host) = await StoreAsync(cancellationToken);
        IndexSources stored = await local.Catalogs.SourcesAsync(CatalogSeed.Workspace, Key, cancellationToken);
        await using var index = new ConnectedIndex(host, pageBytes: 1);

        // Act
        IndexSources listed = await index.Catalogs.SourcesAsync(CatalogSeed.Workspace, Key, cancellationToken);

        // Assert
        await Assert.That(listed.Documents.Select(static document => document.Id))
            .IsEquivalentTo(["0123abcb", "0123abc0", "0123abcc", "0123abca"], CollectionOrdering.Matching);
        await Assert.That(listed.Folders.Select(static folder => folder.Name)).IsEquivalentTo(["Archive", "Sources", "notes"], CollectionOrdering.Matching);
        await Assert.That(listed.Documents).IsEquivalentTo(stored.Documents, CollectionOrdering.Matching);
        await Assert.That(listed.Folders).IsEquivalentTo(stored.Folders, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task ListDossiersAsync_HostThatReadsItsPagesByKey_ListsWhatALocalReadOfTheSameStoreLists(CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication local, ReferenceIndexHost host) = await StoreAsync(cancellationToken);
        IReadOnlyList<DossierEntry> stored = await local.Dossiers.ListDossiersAsync(CatalogSeed.Workspace, Key, cancellationToken);
        await using var index = new ConnectedIndex(host, pageBytes: 1);

        // Act
        IReadOnlyList<DossierEntry> listed = await index.Dossiers.ListDossiersAsync(CatalogSeed.Workspace, Key, cancellationToken);

        // Assert
        await Assert.That(listed.Select(static dossier => dossier.Title)).IsEquivalentTo(["Alpha", "Beta", "Kappa"], CollectionOrdering.Matching);
        await Assert.That(listed).IsEquivalentTo(stored, CollectionOrdering.Matching);
    }

    /// <summary>
    /// The page on the wire is in the order of the keys of the storage, and not in the order of a local read. So the
    /// host read it by key and did not cut it from a whole list.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task SendAsync_FirstPageOfTheSources_HoldsTheEntriesInTheOrderOfTheKeysOfTheStorage(CancellationToken cancellationToken)
    {
        // Arrange
        (IndexTestApplication _, ReferenceIndexHost host) = await StoreAsync(cancellationToken);
        using var caller = new HttpMessageInvoker(host, disposeHandler: false);
        using var request = new HttpRequestMessage(HttpMethod.Get,
            new Uri(new("https://epic.test"), $"/api/index/{CatalogSeed.Workspace:D}/{Key}/sources?maxBytes=4096"));
        request.Headers.Authorization = new("Bearer", ConnectedIndex.Token);

        // Act
        using HttpResponseMessage response = await caller.SendAsync(request, cancellationToken);

        // Assert
        IndexSourcesPage page = JsonSerializer.Deserialize<IndexSourcesPage>(await response.Content.ReadAsStringAsync(cancellationToken), ModuleContract.Json)!;
        await Assert.That(page.Documents.Select(static document => document.Id))
            .IsEquivalentTo(["0123abc0", "0123abca", "0123abcb", "0123abcc"], CollectionOrdering.Matching);
        await Assert.That(page.Folders.Select(static folder => folder.Id)).IsEquivalentTo([s_sources, s_notes, s_archive], CollectionOrdering.Matching);
        await Assert.That(page.Next).IsNull();
    }

    /// <summary>
    /// A SQLite store with three workspaces, four indexes, three folders, four documents and three dossiers, of which
    /// the order of the keys differs from the order of the names and titles, and a host over it that reads its pages
    /// from the store by key.
    /// </summary>
    /// <param name="cancellationToken">Cancels the arrangement.</param>
    /// <returns>The operations of the store, and the host.</returns>
    private async Task<(IndexTestApplication Local, ReferenceIndexHost Host)> StoreAsync(CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        await ExecuteAsync("""
            INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES
                ($zulu, $organization, 'zulu', 'Zulu'),
                ($alpha, $organization, 'alpha', 'Alpha');
            """, cancellationToken);
        await IndexStoreSeed.IndexesAsync(Database, [
            KnowledgeIndex.Create(CatalogSeed.Workspace, Key, "Zeta", ""),
            KnowledgeIndex.Create(CatalogSeed.Workspace, "k2", "Mu", ""),
            KnowledgeIndex.Create(s_zulu, "k0", "Beta", ""),
            KnowledgeIndex.Create(s_alpha, "k3", "Alpha", "")], cancellationToken);
        await ExecuteAsync($"""
            INSERT INTO IndexFolders (WorkspaceId, IndexKey, FolderId, Name, NameKey) VALUES
                ($workspace, '{Key}', $sources, 'Sources', '{IndexNameKey.Write("Sources")}'),
                ($workspace, '{Key}', $notes, 'notes', '{IndexNameKey.Write("notes")}'),
                ($workspace, '{Key}', $archive, 'Archive', '{IndexNameKey.Write("Archive")}');
            """, cancellationToken);
        await IndexStoreSeed.UploadsAsync(Database, [
            Upload("0123abca", s_archive, "Zeta"), Upload("0123abcc", s_notes, "Mu"), Upload("0123abcb", s_archive, "Alpha"),
            Upload("0123abc0", s_sources, "Beta")], cancellationToken);
        var store = new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database));
        var dossiers = new IndexDossiers(store, store, new StoppedClock(s_now));
        await dossiers.SaveDossierAsync(CatalogSeed.Workspace, Key, Dossier(s_kappa, "e1", null, "Old title", "f1"), cancellationToken);
        await dossiers.SaveDossierAsync(CatalogSeed.Workspace, Key, Dossier(s_beta, "e2", null, "Beta", "f2"), cancellationToken);
        await dossiers.SaveDossierAsync(CatalogSeed.Workspace, Key, Dossier(s_alphaDossier, "e3", null, "Alpha", "f3"), cancellationToken);
        await dossiers.SaveDossierAsync(CatalogSeed.Workspace, Key, Dossier(s_kappa, "e4", "e1", "Kappa", "f1"), cancellationToken);
        var local = new IndexTestApplication(store);
        var host = new ReferenceIndexHost(local.Catalogs, local.Documents, ConnectedIndex.Token, local.Dossiers, new IndexPagedLists(store, store))
        {
            Offered = IndexContractOperations.All
        };
        return (local, host);
    }

    /// <summary>
    /// An upload to the index of the tests, with an upload ID that follows from the document ID.
    /// </summary>
    /// <param name="documentId">The ID of the document.</param>
    /// <param name="folderId">The folder of the document.</param>
    /// <param name="title">The title of the document.</param>
    /// <returns>The admitted upload.</returns>
    private static AdmittedUpload Upload(string documentId, Guid folderId, string title) => AdmittedUpload.Create(
        new(new Guid($"20000000-0000-0000-0000-0000{documentId}"), new(CatalogSeed.Workspace, Key), folderId,
            $"{documentId}.md", null, title, "", "# Evidence"), new DocumentId(documentId));

    /// <summary>
    /// A revision of a dossier without sources, with one main page.
    /// </summary>
    /// <param name="dossierId">The ID of the dossier.</param>
    /// <param name="revision">The last two digits of the ID of the revision.</param>
    /// <param name="expected">The last two digits of the ID of the revision it follows, or <see langword="null"/> for a new dossier.</param>
    /// <param name="title">The title of the dossier.</param>
    /// <param name="page">The last two digits of the ID of the main page.</param>
    /// <returns>The draft.</returns>
    private static DossierDraft Dossier(Guid dossierId, string revision, string? expected, string title, string page) =>
        new(dossierId, Id(revision), expected is null ? null : Id(expected), title, "", "Summary", new(Id(page), "Main", "Body"), [], []);

    /// <summary>
    /// An ID of the tests that ends in two given digits.
    /// </summary>
    /// <param name="digits">The last two digits.</param>
    /// <returns>The ID.</returns>
    private static Guid Id(string digits) => new($"10000000-0000-0000-0000-0000000000{digits}");

    /// <summary>
    /// Runs SQL on the store, with the IDs of the tests as its parameters.
    /// </summary>
    /// <param name="sql">The statements.</param>
    /// <param name="cancellationToken">Cancels the statements.</param>
    /// <returns>Completion when the statements ran.</returns>
    private async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(EpicDatabase.ConnectionString(Database, SqliteOpenMode.ReadWrite));
        await connection.OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$organization", WorkspaceCatalogScope.OrganizationId.ToString("D"));
        command.Parameters.AddWithValue("$workspace", CatalogSeed.Workspace.ToString("D"));
        command.Parameters.AddWithValue("$zulu", s_zulu.ToString("D"));
        command.Parameters.AddWithValue("$alpha", s_alpha.ToString("D"));
        command.Parameters.AddWithValue("$sources", s_sources.ToString("D"));
        command.Parameters.AddWithValue("$notes", s_notes.ToString("D"));
        command.Parameters.AddWithValue("$archive", s_archive.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
