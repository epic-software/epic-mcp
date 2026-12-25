using System.Text;
using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Domain;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;

namespace Epic.ContractTests;

/// <summary>
/// Exercises Index admission against a temporary SQLite database to detect writes from rejected requests.
/// </summary>
[Property("Requirement", "index-domain")]
[Property("Requirement", "knowledge-index")]
public sealed class IndexAdmissionTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private string Database => Path.Combine(_directory.Path, "epic.db");
    private IndexTestApplication Sut => new(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));

    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// Identifies the document field when a citation contains an invalid document identity.
    /// </summary>
    [Test]
    [Arguments("invalid")]
    [Arguments("ABCDEFGH")]
    public async Task CitationMapping_ReportsTheDocumentInputField(string documentId)
    {
        // Arrange

        // Act
        var source = new SourceReferenceDraft("Report", "report.md", "Passage", DateTimeOffset.UtcNow, DocumentId: documentId);

        // Assert
        await Assert.That(((await Assert.That(() => source.ToDomain()).ThrowsExactly<IndexRuleException>())!).Member).IsEqualTo("documentId");
    }

    [Test]
    public async Task CitationMapping_RoundTripsTheExistingJsonShapeWithATypedDomainIdentity()
    {
        // Arrange
        const string json = """
            {"title":"Report","locator":"report.md","exactPassage":"  Passage\r\n","retrievedAt":"2026-11-03T09:00:00+00:00","documentId":"abcdefgh"}
            """;
        SourceReferenceDraft draft = JsonSerializer.Deserialize<SourceReferenceDraft>(json, JsonSerializerOptions.Web)!;

        // Act
        SourceReference domain = draft.ToDomain();

        // Assert
        await Assert.That(domain.DocumentId).IsEqualTo(new DocumentId("abcdefgh"));
        await Assert.That(SourceReferenceDraft.FromDomain(domain)).IsEqualTo(draft);
        JsonElement result = JsonSerializer.SerializeToElement(SourceReferenceDraft.FromDomain(domain), JsonSerializerOptions.Web);
        await Assert.That(result.GetProperty("documentId").ValueKind).IsEqualTo(JsonValueKind.String);
        await Assert.That(result.GetProperty("documentId").GetString()).IsEqualTo("abcdefgh");
        await Assert.That(result.EnumerateObject().Select(property => property.Name)).IsEquivalentTo(new[] { "title", "publication", "publishedOn", "locator", "documentId", "passageLocation", "exactPassage", "retrievedAt" }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task RetainedIndexAdmission_RejectsConflictsAfterRestartAndLeavesNoPartialWrites()
    {
        // Arrange
        (string path, Guid workspace, IndexTestApplication documents) = await PrepareAsync(_directory);
        IndexFolder folder = await documents.Catalogs.CreateFolderAsync(workspace, "research", "Reports", CancellationToken.None);
        await documents.Documents.UploadAsync(new(Guid.NewGuid(), new(workspace, "research"), folder.Id, "Report.md", Encode("Passage"), null, null), CancellationToken.None);
        IndexTestApplication restarted = Sut;

        // Act
        Func<Task> act = () => restarted.Catalogs.CreateFolderAsync(workspace, "research", "REPORTS", CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexConflictException>();
        await Assert.That(() => restarted.Documents.UploadAsync(new(Guid.NewGuid(), new(workspace, "research"), folder.Id, "REPORT.MD", Encode("Other"), null, null), CancellationToken.None)).ThrowsExactly<UploadConflictException>();
        await Assert.That(() => restarted.Documents.UploadAsync(new(Guid.NewGuid(), new(workspace, "research"), Guid.NewGuid(), "Other.md", Encode("Other"), null, null), CancellationToken.None)).ThrowsExactly<UploadDestinationNotFoundException>();
        await Assert.That((await restarted.Catalogs.SourcesAsync(workspace, "research", CancellationToken.None)).Folders).HasSingleItem();
        await Assert.That((await restarted.Catalogs.SourcesAsync(workspace, "research", CancellationToken.None)).Documents).HasSingleItem();
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexUploadReceipts").SingleAsync()).IsEqualTo(1);
    }

    [Test]
    public async Task DossierSave_AdmitsDomainCompositionAndRetainsTypedCitationsAcrossRestart()
    {
        // Arrange
        (string path, Guid workspace, IndexTestApplication documents) = await PrepareAsync(_directory);
        IndexFolder folder = await documents.Catalogs.CreateFolderAsync(workspace, "research", "Reports", CancellationToken.None);
        UploadReceipt upload = (await documents.Documents.UploadAsync(new(Guid.NewGuid(), new(workspace, "research"), folder.Id, "Report.md", Encode("Exact passage."), null, null), CancellationToken.None)).Receipt;
        var statement = new DossierStatementDraft(Guid.NewGuid(), Guid.NewGuid(), "Claim",
            [new("Report", "report.md", "Exact passage.", DateTimeOffset.UtcNow, DocumentId: upload.DocumentId)]);
        var page = new DossierPageDraft(Guid.NewGuid(), " Main ", "Context\r\n", [new(statement.RevisionId, 0)]);
        var draft = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, " Dossier ", null, " Summary ",
            page, [], [upload.DocumentId], [statement]);
        DossierEntry saved = await documents.Dossiers.SaveDossierAsync(workspace, "research", draft, CancellationToken.None);
        IndexTestApplication restarted = Sut;

        // Act
        DossierDraft edited = await restarted.Dossiers.EditDossierAsync(workspace, "research", saved.Id, CancellationToken.None);

        // Assert
        await Assert.That(edited.Title).IsEqualTo("Dossier");
        await Assert.That(edited.MainPage.Title).IsEqualTo("Main");
        await Assert.That(edited.MainPage.Markdown).IsEqualTo("Context\r\n");
        await Assert.That(((edited.Statements!.Single()).Sources.Single()).DocumentId).IsEqualTo(upload.DocumentId);
        await Assert.That(await restarted.Dossiers.SaveDossierAsync(workspace, "research", draft, CancellationToken.None)).IsEqualTo(saved);
    }

    /// <summary>
    /// Rejects invalid dossier compositions before the SQLite adapter retains revision or statement rows.
    /// </summary>
    [Test]
    [Arguments("cycle")]
    [Arguments("duplicatePage")]
    [Arguments("unusedStatement")]
    [Arguments("unattachedSource")]
    public async Task DossierSave_RejectsDomainViolationsBeforeRetainingRows(string defect)
    {
        // Arrange
        (string path, Guid workspace, IndexTestApplication documents) = await PrepareAsync(_directory);
        var main = new DossierPageDraft(Guid.NewGuid(), "Main", "");
        var child = new DossierPageDraft(Guid.NewGuid(), "Child", "");
        var statement = new DossierStatementDraft(Guid.NewGuid(), Guid.NewGuid(), "Claim",
            defect == "unattachedSource" ? [new("Report", "report.md", "Passage", DateTimeOffset.UtcNow, DocumentId: "abcdefgh")] : []);
        var draft = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "", "Summary", main,
            defect == "cycle" ? [new(child, ParentPageId: child.Id)] :
            defect == "duplicatePage" ? [new(main)] : [], [],
            defect is "unusedStatement" or "unattachedSource" ? [statement] : []);

        // Act
        Func<Task> act = () => documents.Dossiers.SaveDossierAsync(workspace, "research", draft, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexRuleException>();
        await Assert.That(await documents.Dossiers.ListDossiersAsync(workspace, "research", CancellationToken.None)).IsEmpty();
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexDossierRevisions").SingleAsync()).IsEqualTo(0);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM IndexStatementRevisions").SingleAsync()).IsEqualTo(0);
    }

    /// <summary>
    /// A revision that was saved before the bounds of a save is a fact: the repeat of its request gets the first answer.
    /// The same composition as a new request is refused.
    /// </summary>
    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task DossierSave_RepeatOfARevisionOverTheBounds_AnswersTheSavedEntry()
    {
        // Arrange
        (string path, Guid workspace, IndexTestApplication documents) = await PrepareAsync(_directory);
        var draft = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "", "Summary", new(Guid.NewGuid(), "Main", "Body"), [], [], []);
        DossierEntry saved = await documents.Dossiers.SaveDossierAsync(workspace, "research", draft, CancellationToken.None);
        DossierDraft large = draft with
        {
            Subpages = [.. Enumerable.Range(0, DossierRevision.MaximumSubpages + 1)
                .Select(static number => new DossierLinkDraft(new(Guid.NewGuid(), $"Page {number}", "")))]
        };
        string hash = IndexRequestFingerprint.Dossier(DossierMapping.ToDomain(large, DateTimeOffset.UtcNow));
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            await db.Database.ExecuteSqlAsync($"UPDATE IndexDossierRevisions SET RequestHash = {hash}");
        }

        // Act
        DossierEntry repeated = await documents.Dossiers.SaveDossierAsync(workspace, "research", large, CancellationToken.None);
        Func<Task> another = () => documents.Dossiers.SaveDossierAsync(workspace, "research",
            large with { RevisionId = Guid.NewGuid(), ExpectedRevisionId = draft.RevisionId }, CancellationToken.None);

        // Assert
        await Assert.That(repeated).IsEqualTo(saved);
        await Assert.That(another).ThrowsExactly<IndexRuleException>();
    }

    /// <summary>
    /// A batch of the history ends before its titles grow past what one answer of a host may hold. The continuation then
    /// starts behind the last revision that was given, so following it gives every revision once.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task DossierActivity_WithLongTitles_ComesInSmallerBatchesThatTogetherHoldEveryRevision(CancellationToken cancellationToken)
    {
        // Arrange
        (_, Guid workspace, IndexTestApplication documents) = await PrepareAsync(_directory);
        var dossier = Guid.NewGuid();
        var page = new DossierPageDraft(Guid.NewGuid(), "Main", "Body");
        Guid? head = null;
        const int Saves = 6;
        for (int save = 0; save < Saves; save++)
        {
            var revision = Guid.NewGuid();
            await documents.Dossiers.SaveDossierAsync(workspace, "research",
                new(dossier, revision, head, new string((char)('a' + save), 400_000), "", "Summary", page, [], []), cancellationToken);
            head = revision;
        }

        // Act
        List<DossierActivityResult> batches = [];
        do
        {
            batches.Add(await documents.Dossiers.ReadDossierActivityAsync(workspace, "research", dossier,
                batches.LastOrDefault()?.NextBeforeSequence, cancellationToken));
        }
        while (batches[^1].NextBeforeSequence is not null);

        // Assert
        await Assert.That(batches.SelectMany(batch => batch.Revisions).Select(revision => revision.Sequence))
            .IsEquivalentTo(new[] { 6, 5, 4, 3, 2, 1 }, CollectionOrdering.Matching);
        await Assert.That(batches.Select(batch => batch.Revisions.Length)).IsEquivalentTo(new[] { 2, 2, 2 }, CollectionOrdering.Matching);
        await Assert.That(batches.SkipLast(1).All(batch => batch.NextBeforeSequence == batch.Revisions[^1].Sequence)).IsTrue();
    }

    /// <summary>
    /// A list of the dossiers of an index that does not exist is refused in the words of a list of its sources. An
    /// empty list would say that the index is there and holds no dossier.
    /// </summary>
    [Test]
    public async Task ListDossiers_OfAnIndexThatDoesNotExist_IsRefusedAsAListOfItsSourcesIs()
    {
        // Arrange
        (string _, Guid workspace, IndexTestApplication documents) = await PrepareAsync(_directory);

        // Act
        Func<Task> dossiers = () => documents.Dossiers.ListDossiersAsync(workspace, "absent", CancellationToken.None);
        Func<Task> sources = () => documents.Catalogs.SourcesAsync(workspace, "absent", CancellationToken.None);

        // Assert
        IndexNotFoundException refused = (await Assert.That(dossiers).ThrowsExactly<IndexNotFoundException>())!;
        IndexNotFoundException expected = (await Assert.That(sources).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(refused.Message).IsEqualTo(expected.Message);
    }

    /// <summary>
    /// Separates a dossier request that addresses an index or a dossier the workspace does not hold from a draft
    /// that cites a document the index does not hold: the first is not found, the second breaks a rule of the draft.
    /// </summary>
    [Test]
    public async Task Dossier_MissingScopeIsNotFoundAndMissingCitedDocumentBreaksARule()
    {
        // Arrange
        (string _, Guid workspace, IndexTestApplication documents) = await PrepareAsync(_directory);
        var plain = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "", "Summary",
            new DossierPageDraft(Guid.NewGuid(), "Main", ""), [], [], []);
        var statementRevision = Guid.NewGuid();
        var citing = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "", "Summary",
            new DossierPageDraft(Guid.NewGuid(), "Main", "Body", [new DossierEmbedDraft(statementRevision, 4)]), [], ["abcdefgh"],
            [new DossierStatementDraft(Guid.NewGuid(), statementRevision, "Claim",
                [new("Report", "report.md", "Passage", DateTimeOffset.UtcNow, DocumentId: "abcdefgh")])]);

        // Act
        Func<Task> missingIndex = () => documents.Dossiers.SaveDossierAsync(workspace, "absent", plain, CancellationToken.None);
        Func<Task> missingCitation = () => documents.Dossiers.SaveDossierAsync(workspace, "research", citing, CancellationToken.None);

        // Assert
        await Assert.That(missingIndex).ThrowsExactly<IndexNotFoundException>();
        IndexRuleException rule = (await Assert.That(missingCitation).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(rule.Message)
            .IsEqualTo($"Statement {citing.Statements!.Single().Id} cites document abcdefgh, which is unavailable in this index.");
        await Assert.That(() => documents.Dossiers.ReadDossierAsync(workspace, "research", plain.DossierId, null, CancellationToken.None))
            .ThrowsExactly<IndexNotFoundException>();
        await Assert.That(await documents.Dossiers.ListDossiersAsync(workspace, "research", CancellationToken.None)).IsEmpty();
    }

    private static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    private static async Task<(string Path, Guid Workspace, IndexTestApplication Documents)> PrepareAsync(TemporaryDirectory directory)
    {
        string path = System.IO.Path.Combine(directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var workspace = Guid.NewGuid();
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        db.InsertWorkspace(workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "admission", "Admission");
        var documents = new IndexTestApplication(new IndexTestStore(path, new SqliteWorkspaceCatalogQueryService(path)));
        await documents.Catalogs.CreateIndexAsync(workspace, "research", "Research", "", CancellationToken.None);
        return (path, workspace, documents);
    }
}

