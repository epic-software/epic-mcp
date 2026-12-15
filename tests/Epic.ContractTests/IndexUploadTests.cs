using System.Text;
using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Domain;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Exercises upload admission and durable replay against a temporary SQLite database.
/// </summary>
[Property("Requirement", "index-upload-replay")]
public sealed class IndexUploadTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private string Database => Path.Combine(_directory.Path, "epic.db");
    private IndexTestApplication Sut => new(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));

    private const string Markdown = "# Evidence\r\nExact bytes.\n";

    public void Dispose() => _directory.Dispose();

    [Test]
    public async Task Upload_ReplaysTheOriginalReceiptAfterRestartSummaryEditsAndConcurrentRetries()
    {
        // Arrange
        (string? path, Guid workspace, Guid folder, IndexTestApplication? documents) = await PrepareAsync(_directory);
        var operation = Guid.NewGuid();

        // Act
        UploadResult result = await documents.Documents.UploadAsync(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None);

        // Assert
        await Assert.That(result.Created).IsTrue();
        UploadReceipt saved = result.Receipt;
        IndexSummaryReservation request = await documents.Summaries.RequestSummaryAsync(workspace, "research", saved.DocumentId, true, CancellationToken.None);
        documents.Summaries.SaveSummary(request.RequestId, ["New summary."], "New title");

        IndexTestApplication restarted = Sut;
        UploadResult[] retries = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
            restarted.Documents.UploadAsync(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None))));
        foreach (UploadResult retry in retries)
        {
            await Assert.That(retry.Receipt).IsEqualTo(saved);
            await Assert.That(retry.Created).IsFalse();
        }
        await Assert.That(await restarted.Documents.ReadMarkdownAsync(workspace, "research", saved.DocumentId, CancellationToken.None)).IsEqualTo(Markdown);
        await Assert.That(((await restarted.Catalogs.SourcesAsync(workspace, "research", CancellationToken.None)).Documents.Single()).Title).IsEqualTo("New title");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexDocuments").SingleAsync()).IsEqualTo(1);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexUploadReceipts").SingleAsync()).IsEqualTo(1);
    }

    [Test]
    [Arguments("index")]
    [Arguments("folder")]
    [Arguments("filename")]
    [Arguments("title")]
    [Arguments("description")]
    [Arguments("bytes")]
    public async Task Upload_RejectsReusingAnOperationForADifferentRequest(string field)
    {
        // Arrange
        (string? path, Guid workspace, Guid folder, IndexTestApplication? documents) = await PrepareAsync(_directory);
        var operation = Guid.NewGuid();
        UploadReceipt saved = (await documents.Documents.UploadAsync(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None)).Receipt;
        await using EpicDbContext db = EpicDbContextFactory.Create(path);

        // Act
        Func<Task> act = () =>
            documents.Documents.UploadAsync(new(operation, new(workspace, field == "index" ? "other" : "research"), field == "folder" ? Guid.NewGuid() : folder, field == "filename" ? "Other.md" : "Evidence.md", Encode(field == "bytes" ? "Changed" : Markdown), field == "title" ? "Other" : null, field == "description" ? "Other" : null), CancellationToken.None);

        // Assert
        UploadConflictException failure = (await Assert.That(act).ThrowsExactly<UploadConflictException>())!;
        await Assert.That(failure.Message).Contains("different request");
        await Assert.That(((await documents.Catalogs.SourcesAsync(workspace, "research", CancellationToken.None)).Documents.Single()).Id).IsEqualTo(saved.DocumentId);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexUploadReceipts").SingleAsync()).IsEqualTo(1);
    }

    [Test]
    public async Task Upload_TheSameOperationHasAnIndependentReceiptInEachWorkspace()
    {
        // Arrange
        (string path, Guid workspace, Guid folder, IndexTestApplication documents) = await PrepareAsync(_directory);
        var otherWorkspace = Guid.NewGuid();
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        db.InsertWorkspace(otherWorkspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "other", "Other");
        var other = new IndexTestApplication(new IndexTestStore(path,
            new SqliteWorkspaceCatalogQueryService(path, WorkspaceAccess.Only(otherWorkspace))));
        await other.Catalogs.CreateIndexAsync(otherWorkspace, "research", "Research", "", CancellationToken.None);
        Guid otherFolder = (await other.Catalogs.CreateFolderAsync(otherWorkspace, "research", "Sources", CancellationToken.None)).Id;
        var operation = Guid.NewGuid();
        var original = new UploadCommand(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null);
        var independent = new UploadCommand(operation, new(otherWorkspace, "research"), otherFolder, "Evidence.md", Encode("Other"), null, null);
        UploadReceipt saved = (await documents.Documents.UploadAsync(original, CancellationToken.None)).Receipt;

        // Act
        UploadResult actual = await other.Documents.UploadAsync(independent, CancellationToken.None);

        // Assert
        await Assert.That(actual.Created).IsTrue();
        await Assert.That(actual.Receipt.Destination.WorkspaceId).IsEqualTo(otherWorkspace);
        await Assert.That((await other.Documents.UploadAsync(independent, CancellationToken.None)).Receipt).IsEqualTo(actual.Receipt);
        await Assert.That((await documents.Documents.UploadAsync(original, CancellationToken.None)).Receipt).IsEqualTo(saved);
    }

    [Test]
    public async Task Upload_PreUpgradeReceipt_ReplaysTheOriginalOperation(CancellationToken cancellationToken)
    {
        // Arrange
        string path = Database;
        await SchemaUpgradeFixture.PrepareAsync(path, SchemaUpgradeFixture.BeforeWorkspaceIdentities, cancellationToken);
        IndexTestApplication documents = Sut;
        const string workspaceKey = "11111111-1111-1111-1111-111111111111";
        const string folderKey = "22222222-2222-2222-2222-222222222222";
        var workspace = Guid.Parse(workspaceKey);
        var folder = Guid.Parse(folderKey);
        var command = new UploadCommand(Guid.NewGuid(), new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null);
        const string documentId = "abcdefgh";
        // A retained receipt keeps the fingerprint written before the schema upgrade.
        const string previousRequestHash = "5DE87EA2F691D7DD3BB9478CD7D293A46992F499E42C90EB3139812334D3B094";
        var admitted = AdmittedUpload.Create(command, new DocumentId(documentId));
        MarkdownDocument document = admitted.Document;
        var expected = new UploadReceipt(command.UploadId, command.Destination, documentId, folder, document.OriginalFileName, document.Size);
        string receiptJson = JsonSerializer.Serialize(expected, JsonSerializerOptions.Web);
        await using (EpicDbContext previous = EpicDbContextFactory.Create(path))
        {
            previous.InsertWorkspace(workspaceKey, WorkspaceCatalogScope.OrganizationId.ToString("D"), "uploads", "Uploads");
            // The index is created before the upgrade, where the Workspace adapter cannot read the catalog yet.
            await new IndexTestApplication(new IndexTestStore(path, new PreUpgradeWorkspaceCatalog(path)))
                .Catalogs.CreateIndexAsync(workspace, "research", "Research", "", cancellationToken);
            await previous.Database.ExecuteSqlAsync($"""
                INSERT INTO IndexFolders (WorkspaceId, IndexKey, FolderId, Name, NameKey)
                    VALUES ({workspaceKey}, 'research', {folderKey}, 'Sources', 'SOURCES');
                INSERT INTO IndexDocuments
                    (WorkspaceId, IndexKey, DocumentId, FolderId, OriginalFileName, FileNameKey, Title, Description, Size, Digest)
                    VALUES ({workspaceKey}, 'research', {documentId}, {folder.ToString("D")}, {document.OriginalFileName},
                            {document.OriginalFileName.ToUpperInvariant()}, {document.Title}, {document.Description}, {document.Size}, {admitted.Digest});
                INSERT INTO IndexDocumentPayloads (WorkspaceId, IndexKey, DocumentId, MarkdownBytes)
                    VALUES ({workspaceKey}, 'research', {documentId}, {admitted.Bytes});
                INSERT INTO IndexUploadReceipts (UploadId, WorkspaceId, IndexKey, DocumentId, RequestHash, ReceiptJson)
                    VALUES ({command.UploadId.ToString("D")}, {workspaceKey}, 'research', {documentId}, {previousRequestHash}, {receiptJson});
                """, cancellationToken);
        }

        // Act
        await EpicDatabaseMigrator.ApplyAsync(path, cancellationToken);
        UploadResult actual = await documents.Documents.UploadAsync(command, cancellationToken);

        // Assert
        await Assert.That(actual.Receipt).IsEqualTo(expected);
        await Assert.That(actual.Created).IsFalse();
        await Assert.That(await documents.Documents.ReadMarkdownAsync(workspace, "research", actual.Receipt.DocumentId, CancellationToken.None)).IsEqualTo(Markdown);
        await Assert.That((await documents.Catalogs.SourcesAsync(workspace, "research", CancellationToken.None)).Documents).HasSingleItem();
    }

    [Test]
    public async Task Upload_ReceiptFailureRollsBackMetadataAndPayloadAndTheSameOperationCanRetry()
    {
        // Arrange
        (string? path, Guid workspace, Guid folder, IndexTestApplication? documents) = await PrepareAsync(_directory);
        var operation = Guid.NewGuid();
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER fail_receipt BEFORE INSERT ON IndexUploadReceipts
            BEGIN SELECT RAISE(ABORT, 'receipt unavailable'); END;
            """);

        // Act
        Func<Task> act = () =>
            documents.Documents.UploadAsync(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
        await Assert.That((await documents.Catalogs.SourcesAsync(workspace, "research", CancellationToken.None)).Documents).IsEmpty();
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexDocumentPayloads").SingleAsync()).IsEqualTo(0);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexUploadReceipts").SingleAsync()).IsEqualTo(0);
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_receipt");
        UploadReceipt saved = (await documents.Documents.UploadAsync(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None)).Receipt;
        await Assert.That(((await documents.Catalogs.SourcesAsync(workspace, "research", CancellationToken.None)).Documents.Single()).Id).IsEqualTo(saved.DocumentId);
    }

    [Test]
    public async Task Upload_ToolChecksTheReceiptBeforeReportingAFilenameConflict()
    {
        (_, Guid workspace, Guid folder, IndexTestApplication app) = await PrepareAsync(_directory);
        IndexTestApplication.IndexToolCalls tools = app.Tools(new CapabilityAuthorization(null));
        var committedId = Guid.NewGuid();
        var competingId = Guid.NewGuid();
        CallToolResult Send(Guid id) =>
            tools.Upload(id, workspace, "research", folder, "Evidence.md", Encode(Markdown), null, null, CancellationToken.None);

        CallToolResult first = Send(committedId);
        CallToolResult replay = Send(committedId);
        await Assert.That(replay.StructuredContent!.Value.GetProperty("created").GetBoolean()).IsFalse();
        await Assert.That(replay.StructuredContent!.Value.GetProperty("receipt").GetRawText())
            .IsEqualTo(first.StructuredContent!.Value.GetProperty("receipt").GetRawText());
        for (var attempt = 0; attempt < 2; attempt++)
        {
            CallToolResult rejected = Send(competingId);
            await Assert.That(rejected.IsError).IsTrue();
            await Assert.That(rejected.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(ModuleErrorCodes.Conflict);
            await Assert.That(ToolResults.WriteOutcomeOf(rejected)).IsEqualTo(WriteOutcome.NotCommitted);
        }

        CallToolResult denied = app.Tools(new CapabilityAuthorization("index.read"))
            .Upload(committedId, workspace, "research", folder, "Evidence.md", Encode(Markdown), null, null, CancellationToken.None);
        await Assert.That(ToolResults.WriteOutcomeOf(denied)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That((await app.Catalogs.SourcesAsync(workspace, "research", CancellationToken.None)).Documents).HasSingleItem();
    }

    [Test]
    public async Task Upload_UnconfirmedCommitReplaysTheExactRequestAfterTheStoreReopens()
    {
        (string path, Guid workspace, Guid folder, _) = await PrepareAsync(_directory);
        var id = Guid.NewGuid();
        var authorization = new CapabilityAuthorization(null);
        CallToolResult Send(IndexTestApplication attempt) => attempt.Tools(authorization)
            .Upload(id, workspace, "research", folder, "Evidence.md", Encode(Markdown), null, null, CancellationToken.None);

        var acknowledgement = new LostSqliteCommitAcknowledgement();
        var interrupted = new IndexTestApplication(new IndexTestStore(path, new SqliteWorkspaceCatalogQueryService(path), acknowledgement));
        acknowledgement.Arm();
        CallToolResult first = Send(interrupted);

        await Assert.That(((TextContentBlock)first.Content[0]).Text).Contains(id.ToString());
        await Assert.That(first.StructuredContent).IsNull();
        await Assert.That(first.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(ModuleErrorCodes.OutcomeUnknown);
        await Assert.That(ToolResults.WriteOutcomeOf(first)).IsEqualTo(WriteOutcome.Unknown);
        IndexTestApplication reopened = Sut;
        CallToolResult replay = Send(reopened);
        await Assert.That(replay.StructuredContent!.Value.GetProperty("created").GetBoolean()).IsFalse();
        await Assert.That(replay.StructuredContent!.Value.GetProperty("receipt").GetProperty("uploadId").GetGuid()).IsEqualTo(id);
        await Assert.That((await reopened.Catalogs.SourcesAsync(workspace, "research", CancellationToken.None)).Documents).HasSingleItem();
    }

    /// <summary>
    /// An upload whose new document ID is taken is refused and tried again with another one. That also holds when the
    /// document under the ID has the same bytes: it is another document, with a name of its own.
    /// </summary>
    /// <param name="sameBytes">Whether the document that has the ID holds the bytes of the upload.</param>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Upload_DocumentIdentityCollisionDoesNotReserveTheOperation(bool sameBytes)
    {
        // Arrange
        (string path, Guid workspace, Guid folder, IndexTestApplication documents) = await PrepareAsync(_directory);
        var operation = new Guid("5d0c8e7a-3b41-4f62-9a1e-7c2b6d4f8e03");
        var destination = new IndexDestination(workspace, "research");
        // The use case reads first and writes later. Between the two, another document takes the ID of the upload.
        var storage = new CollidingStorage(new IndexTestStore(path, new SqliteWorkspaceCatalogQueryService(path)), "Sources", "Collided.md",
            Encode(sameBytes ? Markdown : "# Collided"));
        var sut = new IndexDocuments(storage, storage);

        // Act
        UploadResult result = await sut.UploadAsync(new(operation, destination, folder, "Other.md", Encode(Markdown), null, null), CancellationToken.None);

        // Assert
        await Assert.That(storage.Kept).Count().IsEqualTo(2);
        string collided = storage.Kept[0].DocumentId;
        string stored = storage.Kept[1].DocumentId;
        var receipt = new UploadReceipt(operation, destination, stored, folder, "Other.md", Encoding.UTF8.GetByteCount(Markdown));
        // The first write answers the collision and keeps nothing, so the second finds no receipt and stores the upload.
        await Assert.That(storage.Answers).IsEquivalentTo(new object[]
        {
            new UploadStoreResult<UploadResult>.Refused(new UploadRejection.IdentityCollision()),
            new UploadStoreResult<UploadResult>.Committed(new UploadResult(receipt, Created: true))
        }, CollectionOrdering.Matching);
        await Assert.That(result).IsEqualTo(new UploadResult(receipt, Created: true));
        await Assert.That((await documents.Catalogs.SourcesAsync(workspace, "research", CancellationToken.None)).Documents
            .Select(document => $"{document.Id} {document.OriginalFileName}"))
            .IsEquivalentTo([$"{collided} Collided.md", $"{stored} Other.md"]);
    }

    /// <summary>
    /// A folder belongs to one index. The ID of a folder of another one is no destination, and the caller is told so.
    /// </summary>
    [Test]
    public async Task Upload_IntoAFolderOfAnotherIndex_IsRefusedAsAMissingFolder()
    {
        // Arrange
        (string _, Guid workspace, Guid _, IndexTestApplication documents) = await PrepareAsync(_directory);
        await documents.Catalogs.CreateIndexAsync(workspace, "other", "Other", "", CancellationToken.None);
        Guid elsewhere = (await documents.Catalogs.CreateFolderAsync(workspace, "other", "Sources", CancellationToken.None)).Id;

        // Act
        Func<Task> act = () => documents.Documents.UploadAsync(
            new(Guid.NewGuid(), new(workspace, "research"), elsewhere, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None);

        // Assert
        UploadDestinationNotFoundException refused = (await Assert.That(act).ThrowsExactly<UploadDestinationNotFoundException>())!;
        await Assert.That(refused.Message).IsEqualTo("Choose a folder in this index.");
    }

    /// <summary>
    /// A filename is in use when it shares the stored key of another one, also where only Unicode folds the two.
    /// </summary>
    [Test]
    public async Task Upload_FilenameThatFoldsToOneInTheFolder_IsRefusedThereAndTakenElsewhere()
    {
        // Arrange
        (string _, Guid workspace, Guid folder, IndexTestApplication documents) = await PrepareAsync(_directory);
        Guid other = (await documents.Catalogs.CreateFolderAsync(workspace, "research", "Other", CancellationToken.None)).Id;
        UploadCommand UploadInto(Guid destination, string fileName) =>
            new(Guid.NewGuid(), new(workspace, "research"), destination, fileName, Encode(Markdown), null, null);
        await documents.Documents.UploadAsync(UploadInto(folder, "Sales.md"), CancellationToken.None);

        // Act
        Func<Task> act = () => documents.Documents.UploadAsync(UploadInto(folder, "\u017fales.md"), CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<UploadConflictException>();
        await Assert.That((await documents.Documents.UploadAsync(UploadInto(other, "\u017fales.md"), CancellationToken.None)).Created).IsTrue();
    }

    /// <summary>
    /// An index and a folder that were stored before their values had a bound stay readable, and take documents.
    /// </summary>
    [Test, EpicRequirement("REQ-C23")]
    public async Task Upload_IntoAnIndexAndAFolderOverTodaysBounds_IsStored()
    {
        // Arrange: the rows as an earlier version wrote them.
        (string path, Guid workspace, Guid folder, IndexTestApplication documents) = await PrepareAsync(_directory);
        string title = new('t', KnowledgeIndex.MaximumTitleLength + 1), description = new('d', KnowledgeIndex.MaximumDescriptionLength + 1);
        string name = new('n', Folder.MaximumNameLength + 1);
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            await db.Database.ExecuteSqlAsync($"UPDATE Indexes SET Title = {title}, Description = {description}");
            await db.Database.ExecuteSqlAsync($"UPDATE IndexFolders SET Name = {name}, NameKey = {name.ToUpperInvariant()}");
        }

        // Act
        UploadResult actual = await documents.Documents.UploadAsync(new(Guid.NewGuid(), new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null),
            CancellationToken.None);

        // Assert
        await Assert.That(actual.Created).IsTrue();
        IndexEntry index = (await documents.Catalogs.CatalogAsync(CancellationToken.None)).Indexes.Single();
        await Assert.That((index.Title, index.Description)).IsEqualTo((title, description));
        await Assert.That((await documents.Catalogs.SourcesAsync(workspace, "research", CancellationToken.None)).Folders.Single().Name).IsEqualTo(name);
    }

    /// <summary>
    /// Rejects an empty upload operation identity before SQLite retains a document.
    /// </summary>
    [Test]
    public async Task Upload_RejectsAnEmptyOperationIdBeforeWriting()
    {
        // Arrange
        (string _, Guid workspace, Guid folder, IndexTestApplication? documents) = await PrepareAsync(_directory);

        // Act
        Func<Task> act = () =>
            documents.Documents.UploadAsync(new(Guid.Empty, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexRuleException>();
        await Assert.That((await documents.Catalogs.SourcesAsync(workspace, "research", CancellationToken.None)).Documents).IsEmpty();
    }

    private static string Encode(string markdown) => Convert.ToBase64String(Encoding.UTF8.GetBytes(markdown));

    /// <summary>
    /// Admits another document under the ID of the first bytes it keeps, so that the ID is taken between the read of an
    /// upload and its write, and keeps the answer of every write.
    /// </summary>
    private sealed class CollidingStorage(IndexTestStore store, string folder, string fileName, string contentBase64)
        : IIndexUnitOfWork, IDocumentPayloads
    {
        internal List<PayloadReference> Kept { get; } = [];

        internal List<object> Answers { get; } = [];

        public Task<T> ReadAsync<T>(IndexScope scope, Func<IIndexReadSession, Task<T>> read, CancellationToken cancellationToken) =>
            store.ReadAsync(scope, read, cancellationToken);

        public async Task<T> WriteAsync<T>(IndexScope scope, string unconfirmed, Func<IIndexSession, Task<IndexWrite<T>>> write,
            CancellationToken cancellationToken)
        {
            T answer = await store.WriteAsync(scope, unconfirmed, write, cancellationToken);
            Answers.Add(answer!);
            return answer;
        }

        public async Task KeepAsync(PayloadReference reference, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
        {
            if (Kept.Count == 0)
            {
                await new IndexDocuments(store, store).AdmitDocumentAsync(new(new(reference.WorkspaceId, reference.ShortKey),
                    reference.DocumentId, folder, fileName, null, null, contentBase64), cancellationToken);
            }

            Kept.Add(reference);
            await store.KeepAsync(reference, bytes, cancellationToken);
        }

        public Task<byte[]?> FindAsync(PayloadReference reference, CancellationToken cancellationToken) =>
            store.FindAsync(reference, cancellationToken);
    }

    private static async Task<(string Path, Guid Workspace, Guid Folder, IndexTestApplication Documents)> PrepareAsync(TemporaryDirectory directory)
    {
        var path = Path.Combine(directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);

        var workspace = Guid.NewGuid();
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        db.InsertWorkspace(workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "uploads", "Uploads");
        var documents = new IndexTestApplication(new IndexTestStore(path, new SqliteWorkspaceCatalogQueryService(path)));
        await documents.Catalogs.CreateIndexAsync(workspace, "research", "Research", "", CancellationToken.None);
        return (path, workspace, (await documents.Catalogs.CreateFolderAsync(workspace, "research", "Sources", CancellationToken.None)).Id, documents);
    }
}
