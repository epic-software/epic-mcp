using System.Text;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Domain;
using Epic.Mcp.Host;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ModelContextProtocol.Protocol;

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
        await Assert.That((restarted.Catalogs.Catalog().Documents.Single()).Title).IsEqualTo("New title");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexDocuments").SingleAsync()).IsEqualTo(1);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexUploadReceipts").SingleAsync()).IsEqualTo(1);
    }

    [Test]
    [Arguments("workspace")]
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
        var otherWorkspace = Guid.NewGuid();
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        db.InsertWorkspace(otherWorkspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "other", "Other");

        // Act
        Func<UploadResult> act = () =>
            documents.Documents.Upload(new(operation, new(field == "workspace" ? otherWorkspace : workspace, field == "index" ? "other" : "research"), field == "folder" ? Guid.NewGuid() : folder, field == "filename" ? "Other.md" : "Evidence.md", Encode(field == "bytes" ? "Changed" : Markdown), field == "title" ? "Other" : null, field == "description" ? "Other" : null), CancellationToken.None);

        // Assert
        UploadConflictException failure = (await Assert.That(act).ThrowsExactly<UploadConflictException>())!;
        await Assert.That(failure.Message).Contains("different request");
        await Assert.That((documents.Catalogs.Catalog().Documents.Single()).Id).IsEqualTo(saved.DocumentId);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexUploadReceipts").SingleAsync()).IsEqualTo(1);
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
        await Assert.That(documents.Catalogs.Catalog().Documents).IsEmpty();
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexDocumentPayloads").SingleAsync()).IsEqualTo(0);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexUploadReceipts").SingleAsync()).IsEqualTo(0);
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_receipt");
        UploadReceipt saved = documents.Documents.Upload(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None).Receipt;
        await Assert.That((documents.Catalogs.Catalog().Documents.Single()).Id).IsEqualTo(saved.DocumentId);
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
            await Assert.That(rejected.StructuredContent!.Value.GetProperty("writeOutcome").GetString()).IsEqualTo("NotCommitted");
        }

        CallToolResult denied = app.Tools(new CapabilityAuthorization("index.read"))
            .Upload(committedId, workspace, "research", folder, "Evidence.md", Encode(Markdown), null, null, CancellationToken.None);
        await Assert.That(denied.StructuredContent!.Value.GetProperty("writeOutcome").GetString()).IsEqualTo("Rejected");
        await Assert.That(app.Catalogs.Catalog().Documents).HasSingleItem();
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
        await Assert.That(documents.Catalogs.Catalog().Documents.Count).IsEqualTo(2);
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
        await Assert.That(documents.Catalogs.Catalog().Documents).IsEmpty();
    }

    private static string Encode(string markdown) => Convert.ToBase64String(Encoding.UTF8.GetBytes(markdown));

    private static async Task<(string Path, Guid Workspace, Guid Folder, IndexTestApplication Documents)> PrepareAsync(TemporaryDirectory directory)
    {
        var path = Path.Combine(directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var workspace = Guid.NewGuid();
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        db.InsertWorkspace(workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "uploads", "Uploads");
        var documents = new IndexTestApplication(new IndexTestStore(path, new SqliteWorkspaceCatalogQueryService(path)));
        documents.Catalogs.CreateIndex(workspace, "research", "Research", "", CancellationToken.None);
        return (path, workspace, documents.Catalogs.CreateFolder(workspace, "research", "Sources").Id, documents);
    }
}
