using System.Text;
using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Domain;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;

namespace Epic.ContractTests;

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
        UploadResult result = documents.Documents.Upload(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None);

        // Assert
        await Assert.That(result.Created).IsTrue();
        UploadReceipt saved = result.Receipt;
        IndexSummaryReservation request = documents.Summaries.RequestSummary(workspace, "research", saved.DocumentId, true);
        documents.Summaries.SaveSummary(request.RequestId, ["New summary."], "New title");

        IndexTestApplication restarted = Sut;
        UploadResult[] retries = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
            restarted.Documents.Upload(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None))));
        foreach (UploadResult retry in retries)
        {
            await Assert.That(retry.Receipt).IsEqualTo(saved);
            await Assert.That(retry.Created).IsFalse();
        }
        await Assert.That(restarted.Documents.ReadMarkdown(workspace, "research", saved.DocumentId)).IsEqualTo(Markdown);
        await Assert.That((restarted.Catalogs.Sources(workspace, "research").Documents.Single()).Title).IsEqualTo("New title");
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
        UploadReceipt saved = documents.Documents.Upload(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None).Receipt;
        await using EpicDbContext db = EpicDbContextFactory.Create(path);

        // Act
        Func<UploadResult> act = () =>
            documents.Documents.Upload(new(operation, new(workspace, field == "index" ? "other" : "research"), field == "folder" ? Guid.NewGuid() : folder, field == "filename" ? "Other.md" : "Evidence.md", Encode(field == "bytes" ? "Changed" : Markdown), field == "title" ? "Other" : null, field == "description" ? "Other" : null), CancellationToken.None);

        // Assert
        IndexConflictException failure = (await Assert.That(act).ThrowsExactly<IndexConflictException>())!;
        await Assert.That(failure.Message).Contains("different request");
        await Assert.That((documents.Catalogs.Sources(workspace, "research").Documents.Single()).Id).IsEqualTo(saved.DocumentId);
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
        other.Catalogs.CreateIndex(otherWorkspace, "research", "Research", "", CancellationToken.None);
        Guid otherFolder = other.Catalogs.CreateFolder(otherWorkspace, "research", "Sources").Id;
        var operation = Guid.NewGuid();
        var original = new UploadCommand(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null);
        var independent = new UploadCommand(operation, new(otherWorkspace, "research"), otherFolder, "Evidence.md", Encode("Other"), null, null);
        UploadReceipt saved = documents.Documents.Upload(original, CancellationToken.None).Receipt;

        // Act
        UploadResult actual = other.Documents.Upload(independent, CancellationToken.None);

        // Assert
        await Assert.That(actual.Created).IsTrue();
        await Assert.That(actual.Receipt.Destination.WorkspaceId).IsEqualTo(otherWorkspace);
        await Assert.That(other.Documents.Upload(independent, CancellationToken.None).Receipt).IsEqualTo(actual.Receipt);
        await Assert.That(documents.Documents.Upload(original, CancellationToken.None).Receipt).IsEqualTo(saved);
    }

    [Test]
    public async Task Upload_PreUpgradeReceipt_ReplaysTheOriginalOperation(CancellationToken cancellationToken)
    {
        // Arrange
        (string path, Guid workspace, Guid folder, IndexTestApplication documents) =
            await PrepareAsync(_directory, beforeWorkspaceIdentities: true, cancellationToken: cancellationToken);
        var command = new UploadCommand(Guid.NewGuid(), new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null);
        const string documentId = "abcdefgh";
        var admitted = AdmittedUpload.Create(command, new DocumentId(documentId));
        MarkdownDocument document = admitted.Document;
        string workspaceKey = workspace.ToString("D");
        var expected = new UploadReceipt(command.UploadId, command.Destination, documentId, folder, document.OriginalFileName, document.Size);
        string receiptJson = JsonSerializer.Serialize(expected, JsonSerializerOptions.Web);
        await using (EpicDbContext previous = EpicDbContextFactory.Create(path))
        {
            await previous.Database.ExecuteSqlAsync($"""
                INSERT INTO IndexDocuments
                    (WorkspaceId, IndexKey, DocumentId, FolderId, OriginalFileName, FileNameKey, Title, Description, Size, Digest)
                    VALUES ({workspaceKey}, 'research', {documentId}, {folder.ToString("D")}, {document.OriginalFileName},
                            {document.OriginalFileName.ToUpperInvariant()}, {document.Title}, {document.Description}, {document.Size}, {admitted.Digest});
                INSERT INTO IndexDocumentPayloads (WorkspaceId, IndexKey, DocumentId, MarkdownBytes)
                    VALUES ({workspaceKey}, 'research', {documentId}, {admitted.Bytes});
                INSERT INTO IndexUploadReceipts (UploadId, WorkspaceId, IndexKey, DocumentId, RequestHash, ReceiptJson)
                    VALUES ({command.UploadId.ToString("D")}, {workspaceKey}, 'research', {documentId}, {admitted.RequestHash}, {receiptJson});
                """, cancellationToken);
        }

        // Act
        await EpicDatabaseMigrator.ApplyAsync(path, cancellationToken);
        UploadResult actual = documents.Documents.Upload(command, cancellationToken);

        // Assert
        await Assert.That(actual.Receipt).IsEqualTo(expected);
        await Assert.That(actual.Created).IsFalse();
        await Assert.That(documents.Documents.ReadMarkdown(workspace, "research", actual.Receipt.DocumentId)).IsEqualTo(Markdown);
        await Assert.That(documents.Catalogs.Sources(workspace, "research").Documents).HasSingleItem();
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
        Func<UploadResult> act = () =>
            documents.Documents.Upload(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
        await Assert.That(documents.Catalogs.Sources(workspace, "research").Documents).IsEmpty();
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexDocumentPayloads").SingleAsync()).IsEqualTo(0);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexUploadReceipts").SingleAsync()).IsEqualTo(0);
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_receipt");
        UploadReceipt saved = documents.Documents.Upload(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None).Receipt;
        await Assert.That((documents.Catalogs.Sources(workspace, "research").Documents.Single()).Id).IsEqualTo(saved.DocumentId);
    }

    [Test]
    public async Task Upload_DocumentIdentityCollisionDoesNotReserveTheOperation()
    {
        // Arrange
        (string? path, Guid workspace, Guid folder, IndexTestApplication? documents) = await PrepareAsync(_directory);
        UploadReceipt saved = documents.Documents.Upload(new(Guid.NewGuid(), new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None).Receipt;
        var operation = Guid.NewGuid();
        var store = new IndexTestStore(path, new SqliteWorkspaceCatalogQueryService(path));
        var bytes = Encoding.UTF8.GetBytes("Other");
        var index = new KnowledgeIndex(workspace, "research", "Research", "");
        Folder candidateFolder = index.CreateFolder("Candidates");
        MarkdownDocument candidate = index.RegisterDocument(candidateFolder.Id, new DocumentId(saved.DocumentId), "Other.md", bytes.Length, null, null);
        var admitted = AdmittedUpload.Create(new(operation, new(workspace, "research"), folder,
            candidate.OriginalFileName, Convert.ToBase64String(bytes), null, null), candidate.Id);

        // Act
        UploadStoreResult actual = store.Upload(admitted, CancellationToken.None);

        // Assert
        await Assert.That(actual).IsTypeOf<UploadStoreResult.IdentityCollision>();
        UploadReceipt retried = documents.Documents.Upload(new(operation, new(workspace, "research"), folder, "Other.md", Encode("Other"), null, null), CancellationToken.None).Receipt;
        await Assert.That(retried.DocumentId).IsNotEqualTo(saved.DocumentId);
        await Assert.That(documents.Catalogs.Sources(workspace, "research").Documents.Count).IsEqualTo(2);
    }

    [Test]
    public async Task Upload_RejectsAnEmptyOperationIdBeforeWriting()
    {
        // Arrange
        (string _, Guid workspace, Guid folder, IndexTestApplication? documents) = await PrepareAsync(_directory);

        // Act
        Func<UploadResult> act = () =>
            documents.Documents.Upload(new(Guid.Empty, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
        await Assert.That(documents.Catalogs.Sources(workspace, "research").Documents).IsEmpty();
    }

    private static string Encode(string markdown) => Convert.ToBase64String(Encoding.UTF8.GetBytes(markdown));

    private static async Task<(string Path, Guid Workspace, Guid Folder, IndexTestApplication Documents)> PrepareAsync(TemporaryDirectory directory,
        bool beforeWorkspaceIdentities = false, CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(directory.Path, "epic.db");
        if (beforeWorkspaceIdentities)
        {
            await SchemaUpgradeFixture.PrepareAsync(path, SchemaUpgradeFixture.BeforeWorkspaceIdentities, cancellationToken);
        }
        else
        {
            await Epic.Testing.TestDatabase.CreateAsync(path, cancellationToken);
        }

        var workspace = Guid.NewGuid();
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        db.InsertWorkspace(workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "uploads", "Uploads");
        var documents = new IndexTestApplication(new IndexTestStore(path, new SqliteWorkspaceCatalogQueryService(path)));
        documents.Catalogs.CreateIndex(workspace, "research", "Research", "", cancellationToken);
        return (path, workspace, documents.Catalogs.CreateFolder(workspace, "research", "Sources").Id, documents);
    }
}
