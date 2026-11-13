using System.Text;
using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Domain;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "index-domain")]
[Trait("Requirement", "knowledge-index")]
public sealed class IndexAdmissionTests
{
    [Theory]
    [InlineData("invalid")]
    [InlineData("ABCDEFGH")]
    public void CitationMapping_ReportsTheDocumentInputField(string documentId)
    {
        var source = new SourceReferenceDraft("Report", "report.md", "Passage", DateTimeOffset.UtcNow, DocumentId: documentId);
        Assert.Equal("documentId", Assert.Throws<ArgumentException>(() => source.ToDomain()).ParamName);
    }

    [Fact]
    public void CitationMapping_RoundTripsTheExistingJsonShapeWithATypedDomainIdentity()
    {
        const string json = """
            {"title":"Report","locator":"report.md","exactPassage":"  Passage\r\n","retrievedAt":"2026-11-03T09:00:00+00:00","documentId":"abcdefgh"}
            """;
        SourceReferenceDraft draft = JsonSerializer.Deserialize<SourceReferenceDraft>(json, JsonSerializerOptions.Web)!;
        SourceReference domain = draft.ToDomain();
        Assert.Equal(new DocumentId("abcdefgh"), domain.DocumentId);
        Assert.Equal(draft, SourceReferenceDraft.FromDomain(domain));
        JsonElement result = JsonSerializer.SerializeToElement(SourceReferenceDraft.FromDomain(domain), JsonSerializerOptions.Web);
        Assert.Equal(JsonValueKind.String, result.GetProperty("documentId").ValueKind);
        Assert.Equal("abcdefgh", result.GetProperty("documentId").GetString());
        Assert.Equal(new[] { "title", "publication", "publishedOn", "locator", "documentId", "passageLocation", "exactPassage", "retrievedAt" },
            result.EnumerateObject().Select(property => property.Name));
    }

    [Fact]
    public async Task RetainedIndexAdmission_RejectsConflictsAfterRestartAndLeavesNoPartialWrites()
    {
        using var directory = new TemporaryDirectory();
        (string path, Guid workspace, IndexTestApplication documents) = await PrepareAsync(directory);
        IndexFolder folder = documents.Catalogs.CreateFolder(workspace, "research", "Reports");
        documents.Documents.Upload(new(Guid.NewGuid(), new(workspace, "research"), folder.Id, "Report.md", Encode("Passage"), null, null), CancellationToken.None);
        var restarted = new IndexTestApplication(new SqliteIndexStorageService(path, new SqliteWorkspaceCatalogQueryService(path)));

        Assert.Throws<InvalidOperationException>(() => restarted.Catalogs.CreateFolder(workspace, "research", "REPORTS"));
        Assert.Throws<InvalidOperationException>(() => restarted.Documents.Upload(new(Guid.NewGuid(), new(workspace, "research"), folder.Id, "REPORT.MD", Encode("Other"), null, null), CancellationToken.None));
        Assert.Throws<ArgumentException>(() => restarted.Documents.Upload(new(Guid.NewGuid(), new(workspace, "research"), Guid.NewGuid(), "Other.md", Encode("Other"), null, null), CancellationToken.None));
        Assert.Single(restarted.Catalogs.Catalog().Folders);
        Assert.Single(restarted.Catalogs.Catalog().Documents);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        Assert.Equal(1, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexUploadReceipts").SingleAsync());
    }

    [Fact]
    public async Task DossierSave_AdmitsDomainCompositionAndRetainsTypedCitationsAcrossRestart()
    {
        using var directory = new TemporaryDirectory();
        (string path, Guid workspace, IndexTestApplication documents) = await PrepareAsync(directory);
        IndexFolder folder = documents.Catalogs.CreateFolder(workspace, "research", "Reports");
        UploadReceipt upload = documents.Documents.Upload(new(Guid.NewGuid(), new(workspace, "research"), folder.Id, "Report.md", Encode("Exact passage."), null, null), CancellationToken.None).Receipt;
        var statement = new DossierStatementDraft(Guid.NewGuid(), Guid.NewGuid(), "Claim",
            [new("Report", "report.md", "Exact passage.", DateTimeOffset.UtcNow, DocumentId: upload.DocumentId)]);
        var page = new DossierPageDraft(Guid.NewGuid(), " Main ", "Context\r\n", [new(statement.RevisionId, 0)]);
        var draft = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, " Dossier ", null, " Summary ",
            page, [], [upload.DocumentId], [statement]);
        DossierEntry saved = documents.Dossiers.SaveDossier(workspace, "research", draft, CancellationToken.None);
        var restarted = new IndexTestApplication(new SqliteIndexStorageService(path, new SqliteWorkspaceCatalogQueryService(path)));
        DossierDraft edited = restarted.Dossiers.EditDossier(workspace, "research", saved.Id);
        Assert.Equal("Dossier", edited.Title);
        Assert.Equal("Main", edited.MainPage.Title);
        Assert.Equal("Context\r\n", edited.MainPage.Markdown);
        Assert.Equal(upload.DocumentId, Assert.Single(Assert.Single(edited.Statements!).Sources).DocumentId);
        Assert.Equal(saved, restarted.Dossiers.SaveDossier(workspace, "research", draft, CancellationToken.None));
    }

    [Theory]
    [InlineData("cycle")]
    [InlineData("duplicatePage")]
    [InlineData("unusedStatement")]
    [InlineData("unattachedSource")]
    public async Task DossierSave_RejectsDomainViolationsBeforeRetainingRows(string defect)
    {
        using var directory = new TemporaryDirectory();
        (string path, Guid workspace, IndexTestApplication documents) = await PrepareAsync(directory);
        var main = new DossierPageDraft(Guid.NewGuid(), "Main", "");
        var child = new DossierPageDraft(Guid.NewGuid(), "Child", "");
        var statement = new DossierStatementDraft(Guid.NewGuid(), Guid.NewGuid(), "Claim",
            defect == "unattachedSource" ? [new("Report", "report.md", "Passage", DateTimeOffset.UtcNow, DocumentId: "abcdefgh")] : []);
        var draft = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "", "Summary", main,
            defect == "cycle" ? [new(child, ParentPageId: child.Id)] :
            defect == "duplicatePage" ? [new(main)] : [], [],
            defect is "unusedStatement" or "unattachedSource" ? [statement] : []);
        Assert.Throws<ArgumentException>(() => documents.Dossiers.SaveDossier(workspace, "research", draft, CancellationToken.None));
        Assert.Empty(documents.Dossiers.ListDossiers(workspace, "research"));
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexDossierRevisions").SingleAsync());
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexStatementRevisions").SingleAsync());
    }

    private static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    private static async Task<(string Path, Guid Workspace, IndexTestApplication Documents)> PrepareAsync(TemporaryDirectory directory)
    {
        string path = System.IO.Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        Guid workspace = Guid.NewGuid();
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        db.InsertWorkspace(workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "admission", "Admission");
        var documents = new IndexTestApplication(new SqliteIndexStorageService(path, new SqliteWorkspaceCatalogQueryService(path)));
        documents.Catalogs.CreateIndex(workspace, "research", "Research", "", CancellationToken.None);
        return (path, workspace, documents);
    }
}

