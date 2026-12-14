using System.Text.Json;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Lists the same store once with a local read and once through a reference host that cuts its pages from the lists in
/// the opposite order, one entry a page, and compares the two. A host may cut its pages in the order of the keys of its
/// storage, so the order on the wire is not the order a reader shows.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class IndexApiListOrderTests : IDisposable
{
    private const string Key = "order";
    private static readonly Guid s_archive = new("10000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_fieldTwo = new("10000000-0000-0000-0000-0000000000a2");
    private static readonly Guid s_fieldThree = new("10000000-0000-0000-0000-0000000000a3");
    private static readonly Guid s_sources = new("10000000-0000-0000-0000-0000000000b1");
    private static readonly Guid s_notes = new("10000000-0000-0000-0000-0000000000b2");
    private static readonly Guid s_archiveFolder = new("10000000-0000-0000-0000-0000000000b3");
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_HostThatSendsTheListsInTheOppositeOrder_ListsThemAsTheLocalRead(CancellationToken cancellationToken)
    {
        // Arrange
        (IIndexCatalogs catalogs, IIndexDocuments documents) = await StoreAsync(cancellationToken);
        await ExecuteAsync("""
            INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES
                ($archive, $organization, 'archive', 'Archive'),
                ($fieldTwo, $organization, 'field-two', 'Field'),
                ($fieldThree, $organization, 'field-three', 'Field');
            """, cancellationToken);
        await IndexStoreSeed.IndexesAsync(Database, [
            KnowledgeIndex.Create(CatalogSeed.Workspace, "k1", "Zeta", ""),
            KnowledgeIndex.Create(CatalogSeed.Workspace, "k3", "Mu", ""),
            KnowledgeIndex.Create(s_fieldTwo, "k2", "Mu", "")], cancellationToken);
        string stored = JsonSerializer.Serialize(await catalogs.CatalogAsync(cancellationToken), ModuleContract.Json);
        var host = new ReferenceIndexHost(new OppositeOrder(catalogs), documents, ConnectedIndex.Token);
        await using var index = new ConnectedIndex(host, pageBytes: 1);

        // Act
        IndexCatalog listed = await index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That((Names(listed), JsonSerializer.Serialize(listed, ModuleContract.Json) == stored))
            .IsEqualTo(("Archive,Field,Field,Fixture workspace|k2,k3,k1", true));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task SourcesAsync_HostThatSendsTheListsInTheOppositeOrder_ListsThemAsTheLocalRead(CancellationToken cancellationToken)
    {
        // Arrange
        (IIndexCatalogs catalogs, IIndexDocuments documents) = await StoreAsync(cancellationToken);
        await catalogs.CreateIndexAsync(CatalogSeed.Workspace, Key, "Order", "", cancellationToken);
        await ExecuteAsync($"""
            INSERT INTO IndexFolders (WorkspaceId, IndexKey, FolderId, Name, NameKey) VALUES
                ($workspace, '{Key}', $sources, 'Sources', '{IndexNameKey.Write("Sources")}'),
                ($workspace, '{Key}', $notes, 'notes', '{IndexNameKey.Write("notes")}'),
                ($workspace, '{Key}', $archiveFolder, 'Archive', '{IndexNameKey.Write("Archive")}');
            """, cancellationToken);
        await IndexStoreSeed.UploadsAsync(Database, [
            Upload("0123abca", "Zeta"), Upload("0123abcc", "Mu"), Upload("0123abcb", "Mu")], cancellationToken);
        string stored = JsonSerializer.Serialize(await catalogs.SourcesAsync(CatalogSeed.Workspace, Key, cancellationToken), ModuleContract.Json);
        var host = new ReferenceIndexHost(new OppositeOrder(catalogs), documents, ConnectedIndex.Token);
        await using var index = new ConnectedIndex(host, pageBytes: 1);

        // Act
        IndexSources listed = await index.Catalogs.SourcesAsync(CatalogSeed.Workspace, Key, cancellationToken);

        // Assert
        await Assert.That((Names(listed), JsonSerializer.Serialize(listed, ModuleContract.Json) == stored))
            .IsEqualTo(("Archive,Sources,notes|0123abcb,0123abcc,0123abca", true));
    }

    private static string Names(IndexCatalog catalog) =>
        $"{string.Join(',', catalog.Workspaces.Select(static workspace => workspace.Name))}|{string.Join(',', catalog.Indexes.Select(static index => index.ShortKey))}";

    private static string Names(IndexSources sources) =>
        $"{string.Join(',', sources.Folders.Select(static folder => folder.Name))}|{string.Join(',', sources.Documents.Select(static document => document.Id))}";

    // An upload to the folder Archive, with an upload ID that follows from the document ID.
    private static AdmittedUpload Upload(string documentId, string title) => AdmittedUpload.Create(
        new(new Guid($"20000000-0000-0000-0000-0000{documentId}"), new(CatalogSeed.Workspace, Key), s_archiveFolder,
            $"{documentId}.md", null, title, "", "# Evidence"), new DocumentId(documentId));

    private async Task<(IIndexCatalogs Catalogs, IIndexDocuments Documents)> StoreAsync(CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        var local = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));
        return (local.Catalogs, local.Documents);
    }

    private async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(EpicDatabase.ConnectionString(Database, SqliteOpenMode.ReadWrite));
        await connection.OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$organization", WorkspaceCatalogScope.OrganizationId.ToString("D"));
        command.Parameters.AddWithValue("$workspace", CatalogSeed.Workspace.ToString("D"));
        command.Parameters.AddWithValue("$archive", s_archive.ToString("D"));
        command.Parameters.AddWithValue("$fieldTwo", s_fieldTwo.ToString("D"));
        command.Parameters.AddWithValue("$fieldThree", s_fieldThree.ToString("D"));
        command.Parameters.AddWithValue("$sources", s_sources.ToString("D"));
        command.Parameters.AddWithValue("$notes", s_notes.ToString("D"));
        command.Parameters.AddWithValue("$archiveFolder", s_archiveFolder.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // The lists of the store in the opposite order, as a host whose storage keys them otherwise would cut its pages.
    private sealed class OppositeOrder(IIndexCatalogs local) : IIndexCatalogs
    {
        public async Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken)
        {
            IndexCatalog catalog = await local.CatalogAsync(cancellationToken);
            return new([.. catalog.Workspaces.Reverse()], [.. catalog.Indexes.Reverse()]);
        }

        public async Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken)
        {
            IndexSources sources = await local.SourcesAsync(workspaceId, shortKey, cancellationToken);
            return new([.. sources.Folders.Reverse()], [.. sources.Documents.Reverse()]);
        }

        public Task<IndexEntry> CreateIndexAsync(Guid workspaceId, string shortKey, string title, string description,
            CancellationToken cancellationToken) => local.CreateIndexAsync(workspaceId, shortKey, title, description, cancellationToken);

        public Task<IndexFolder> CreateFolderAsync(Guid workspaceId, string shortKey, string name, CancellationToken cancellationToken) =>
            local.CreateFolderAsync(workspaceId, shortKey, name, cancellationToken);
    }
}
