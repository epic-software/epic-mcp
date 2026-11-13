using System.Text;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Domain;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "index-upload-replay")]
public sealed class IndexUploadTests
{
    private const string Markdown = "# Evidence\r\nExact bytes.\n";

    [Fact]
    public async Task Upload_ReplaysTheOriginalReceiptAfterRestartSummaryEditsAndConcurrentRetries()
    {
        using var directory = new TemporaryDirectory();
        (string? path, Guid workspace, Guid folder, IndexTestApplication? documents) = await PrepareAsync(directory);
        var operation = Guid.NewGuid();
        UploadResult result = documents.Documents.Upload(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None);
        Assert.True(result.Created);
        UploadReceipt saved = result.Receipt;
        IndexSummaryReservation request = documents.Summaries.RequestSummary(workspace, "research", saved.DocumentId, true);
        documents.Summaries.SaveSummary(request.RequestId, ["New summary."], "New title");

        var restarted = new IndexTestApplication(new SqliteIndexStorageService(path, new SqliteWorkspaceCatalogQueryService(path)));
        UploadResult[] retries = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
            restarted.Documents.Upload(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None))));
        Assert.All(retries, retry => { Assert.Equal(saved, retry.Receipt); Assert.False(retry.Created); });
        Assert.Equal(Markdown, restarted.Documents.ReadMarkdown(workspace, "research", saved.DocumentId));
        Assert.Equal("New title", Assert.Single(restarted.Catalogs.Catalog().Documents).Title);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        Assert.Equal(1, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexDocuments").SingleAsync());
        Assert.Equal(1, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexUploadReceipts").SingleAsync());
    }

    [Theory]
    [InlineData("workspace")]
    [InlineData("index")]
    [InlineData("folder")]
    [InlineData("filename")]
    [InlineData("title")]
    [InlineData("description")]
    [InlineData("bytes")]
    public async Task Upload_RejectsReusingAnOperationForADifferentRequest(string field)
    {
        using var directory = new TemporaryDirectory();
        (string? path, Guid workspace, Guid folder, IndexTestApplication? documents) = await PrepareAsync(directory);
        var operation = Guid.NewGuid();
        UploadReceipt saved = documents.Documents.Upload(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None).Receipt;
        var otherWorkspace = Guid.NewGuid();
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        db.InsertWorkspace(otherWorkspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "other", "Other");
        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() =>
            documents.Documents.Upload(new(operation, new(field == "workspace" ? otherWorkspace : workspace, field == "index" ? "other" : "research"), field == "folder" ? Guid.NewGuid() : folder, field == "filename" ? "Other.md" : "Evidence.md", Encode(field == "bytes" ? "Changed" : Markdown), field == "title" ? "Other" : null, field == "description" ? "Other" : null), CancellationToken.None));
        Assert.Contains("different request", failure.Message);
        Assert.Equal(saved.DocumentId, Assert.Single(documents.Catalogs.Catalog().Documents).Id);
        Assert.Equal(1, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexUploadReceipts").SingleAsync());
    }

    [Fact]
    public async Task Upload_ReceiptFailureRollsBackMetadataAndPayloadAndTheSameOperationCanRetry()
    {
        using var directory = new TemporaryDirectory();
        (string? path, Guid workspace, Guid folder, IndexTestApplication? documents) = await PrepareAsync(directory);
        var operation = Guid.NewGuid();
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER fail_receipt BEFORE INSERT ON IndexUploadReceipts
            BEGIN SELECT RAISE(ABORT, 'receipt unavailable'); END;
            """);
        Assert.Throws<IndexStorageException>(() =>
            documents.Documents.Upload(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None));
        Assert.Empty(documents.Catalogs.Catalog().Documents);
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexDocumentPayloads").SingleAsync());
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexUploadReceipts").SingleAsync());
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_receipt");
        UploadReceipt saved = documents.Documents.Upload(new(operation, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None).Receipt;
        Assert.Equal(saved.DocumentId, Assert.Single(documents.Catalogs.Catalog().Documents).Id);
    }

    [Fact]
    public async Task Upload_DocumentIdentityCollisionDoesNotReserveTheOperation()
    {
        using var directory = new TemporaryDirectory();
        (string? path, Guid workspace, Guid folder, IndexTestApplication? documents) = await PrepareAsync(directory);
        UploadReceipt saved = documents.Documents.Upload(new(Guid.NewGuid(), new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None).Receipt;
        var operation = Guid.NewGuid();
        var store = new SqliteIndexStorageService(path, new SqliteWorkspaceCatalogQueryService(path));
        var bytes = Encoding.UTF8.GetBytes("Other");
        var index = new KnowledgeIndex(workspace, "research", "Research", "");
        Folder candidateFolder = index.CreateFolder("Candidates");
        MarkdownDocument candidate = index.RegisterDocument(candidateFolder.Id, new DocumentId(saved.DocumentId), "Other.md", bytes.Length, null, null);
        AdmittedUpload admitted = AdmittedUpload.Create(new(operation, new(workspace, "research"), folder,
            candidate.OriginalFileName, Convert.ToBase64String(bytes), null, null), candidate.Id);
        Assert.IsType<UploadStoreResult.IdentityCollision>(store.Upload(admitted, CancellationToken.None));
        UploadReceipt retried = documents.Documents.Upload(new(operation, new(workspace, "research"), folder, "Other.md", Encode("Other"), null, null), CancellationToken.None).Receipt;
        Assert.NotEqual(saved.DocumentId, retried.DocumentId);
        Assert.Equal(2, documents.Catalogs.Catalog().Documents.Count);
    }

    [Fact]
    public async Task Upload_RejectsAnEmptyOperationIdBeforeWriting()
    {
        using var directory = new TemporaryDirectory();
        (string _, Guid workspace, Guid folder, IndexTestApplication? documents) = await PrepareAsync(directory);
        Assert.Throws<ArgumentException>(() =>
            documents.Documents.Upload(new(Guid.Empty, new(workspace, "research"), folder, "Evidence.md", Encode(Markdown), null, null), CancellationToken.None));
        Assert.Empty(documents.Catalogs.Catalog().Documents);
    }

    [Fact]
    public async Task Migration_AddsReceiptsWithoutChangingExistingDocuments()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await db.GetService<IMigrator>().MigrateAsync("20261112170526_IsolateModulePersistence");
        var workspace = Guid.NewGuid().ToString("D");
        var folder = Guid.NewGuid().ToString("D");
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(new byte[] { 97 }));
        db.InsertWorkspace(workspace, WorkspaceCatalogScope.OrganizationId.ToString("D"), "existing", "Existing");
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO Indexes (WorkspaceId, IndexKey, Title, Description) VALUES ({workspace}, 'research', 'Research', '');
            INSERT INTO IndexFolders (FolderId, WorkspaceId, IndexKey, Name, NameKey) VALUES ({folder}, {workspace}, 'research', 'Sources', 'SOURCES');
            INSERT INTO IndexDocuments (WorkspaceId, IndexKey, DocumentId, FolderId, OriginalFileName, FileNameKey, Title, Description, Size, Digest)
            VALUES ({workspace}, 'research', 'abcdefgh', {folder}, 'Evidence.md', 'EVIDENCE.MD', 'Evidence', '', 1, {digest});
            INSERT INTO IndexDocumentPayloads (WorkspaceId, IndexKey, DocumentId, MarkdownBytes) VALUES ({workspace}, 'research', 'abcdefgh', X'61');
            """);
        await EpicDatabaseMigrator.ApplyAsync(path);
        var migrated = new IndexDocuments(new SqliteIndexStorageService(path, new SqliteWorkspaceCatalogQueryService(path)));
        Assert.Equal("a", migrated.ReadMarkdown(Guid.Parse(workspace), "research", "abcdefgh"));
        Assert.Equal("Evidence", await db.Database.SqlQueryRaw<string>("SELECT Title AS Value FROM IndexDocuments").SingleAsync());
        Assert.Equal(new byte[] { 97 }, await db.Database.SqlQueryRaw<byte[]>("SELECT MarkdownBytes AS Value FROM IndexDocumentPayloads").SingleAsync());
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexUploadReceipts").SingleAsync());
    }

    private static string Encode(string markdown) => Convert.ToBase64String(Encoding.UTF8.GetBytes(markdown));

    private static async Task<(string Path, Guid Workspace, Guid Folder, IndexTestApplication Documents)> PrepareAsync(TemporaryDirectory directory)
    {
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var workspace = Guid.NewGuid();
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        db.InsertWorkspace(workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "uploads", "Uploads");
        var documents = new IndexTestApplication(new SqliteIndexStorageService(path, new SqliteWorkspaceCatalogQueryService(path)));
        documents.Catalogs.CreateIndex(workspace, "research", "Research", "", CancellationToken.None);
        return (path, workspace, documents.Catalogs.CreateFolder(workspace, "research", "Sources").Id, documents);
    }
}
