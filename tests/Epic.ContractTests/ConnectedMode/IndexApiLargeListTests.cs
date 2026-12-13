using System.Text.Json;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Mcp;
using Epic.Testing;
using Epic.Workspace.Data.Sql;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Fills a store with more entries of the longest size the rules admit than one answer of the Index API may hold,
/// and lists them through the reference host with the Index operations of connected mode. A list has no bound on the
/// number of its entries, so only pages keep every answer within what local Epic reads.
/// </summary>
/// <remarks>
/// The entries are written in one transaction, and only the connected read has a deadline, so the load of a full test
/// run on the setup cannot fail a test.
/// </remarks>
[Property("Boundary", "Contract")]
public sealed class IndexApiLargeListTests : IDisposable
{
    private const string Key = "large";

    // What local Epic reads of one answer: the largest document and room for a byte order mark.
    private const long MaximumAnswerBytes = MarkdownDocument.MaximumSize + 1024;

    // The operation budget of the suite, which allows for concurrent CI runs.
    private static readonly TimeSpan s_readBudget = TimeSpan.FromMinutes(1);

    // The JSON of the contract writes a character outside ASCII as an escape of six bytes, so this text is the
    // longest an entry can be for its number of characters.
    private static readonly string s_title = new('é', KnowledgeIndex.MaximumTitleLength);
    private static readonly string s_description = new('é', KnowledgeIndex.MaximumDescriptionLength);
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_MoreIndexesOfTheLongestSizeThanOneAnswerHolds_ListsThemAll(CancellationToken cancellationToken)
    {
        // Arrange
        (IIndexCatalogs catalogs, IIndexDocuments documents) = await StoreAsync(cancellationToken);
        await IndexStoreSeed.IndexesAsync(Database, Enumerable.Range(0, 800).Select(number =>
            KnowledgeIndex.Create(CatalogSeed.Workspace, $"k{number:D3}", s_title, s_description)), cancellationToken);

        string stored = JsonSerializer.Serialize(await catalogs.CatalogAsync(cancellationToken), ModuleContract.Json);
        var host = new ReferenceIndexHost(catalogs, documents, ConnectedIndex.Token);
        await using var index = new ConnectedIndex(host);
        using CancellationTokenSource read = ReadDeadline(cancellationToken);

        // Act
        IndexCatalog listed = await index.Catalogs.CatalogAsync(read.Token);

        // Assert
        await Assert.That(System.Text.Encoding.UTF8.GetByteCount(stored)).IsGreaterThan((int)MaximumAnswerBytes);
        await Assert.That((listed.Indexes.Count, JsonSerializer.Serialize(listed, ModuleContract.Json) == stored)).IsEqualTo((800, true));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task SourcesAsync_MoreDocumentsOfTheLongestSizeThanOneAnswerHolds_ListsThemAll(CancellationToken cancellationToken)
    {
        // Arrange
        (IIndexCatalogs catalogs, IIndexDocuments documents) = await StoreAsync(cancellationToken);
        await catalogs.CreateIndexAsync(CatalogSeed.Workspace, Key, "Large", "", cancellationToken);
        IndexFolder folder = await catalogs.CreateFolderAsync(CatalogSeed.Workspace, Key, "Sources", cancellationToken);
        string name = new('é', MarkdownDocument.MaximumFileNameLength - 6);
        await IndexStoreSeed.UploadsAsync(Database, Enumerable.Range(0, 720).Select(number => AdmittedUpload.Create(
            new(new Guid($"20000000-0000-0000-0000-{number:D12}"), new(CatalogSeed.Workspace, Key), folder.Id,
                $"{number:D3}{name}.md", null, s_title, s_description, "# Evidence"), new DocumentId($"{number:D8}"))), cancellationToken);

        string stored = JsonSerializer.Serialize(await catalogs.SourcesAsync(CatalogSeed.Workspace, Key, cancellationToken), ModuleContract.Json);
        var host = new ReferenceIndexHost(catalogs, documents, ConnectedIndex.Token);
        await using var index = new ConnectedIndex(host);
        using CancellationTokenSource read = ReadDeadline(cancellationToken);

        // Act
        IndexSources listed = await index.Catalogs.SourcesAsync(CatalogSeed.Workspace, Key, read.Token);

        // Assert
        await Assert.That(System.Text.Encoding.UTF8.GetByteCount(stored)).IsGreaterThan((int)MaximumAnswerBytes);
        await Assert.That((listed.Documents.Count, listed.Folders.Count, JsonSerializer.Serialize(listed, ModuleContract.Json) == stored))
            .IsEqualTo((720, 1, true));
    }

    private async Task<(IIndexCatalogs Catalogs, IIndexDocuments Documents)> StoreAsync(CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        var local = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));
        return (local.Catalogs, local.Documents);
    }

    private static CancellationTokenSource ReadDeadline(CancellationToken cancellationToken)
    {
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(s_readBudget);
        return deadline;
    }
}
