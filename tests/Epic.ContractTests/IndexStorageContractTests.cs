using System.Text;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Mcp.Host;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Pins what the Index adapter stores and how it reports a conflict or a damaged row.
/// </summary>
/// <remarks>
/// The golden texts are the stored form of retained rows. A test that fails on one of them means the
/// stored form changed, which needs a migration of the retained rows, not a new golden text.
/// </remarks>
[Property("Requirement", "module-data-sql")]
public sealed class IndexStorageContractTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private string Database => Path.Combine(_directory.Path, "epic.db");
    private IndexDossiers Sut => new(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));

    private const string Index = "research";
    private const string Document = "abcdefgh";
    private const string Evidence = "An exact passage.";
    private const string GoldenEmbeds = """[{"statementRevisionId":"30000000-0000-0000-0000-0000000000cc","offset":4}]""";
    private const string GoldenSources = """[{"title":"Report \u00E9","publication":"Journal","publishedOn":"2026-01-02","locator":"https://example.test/report","documentId":"abcdefgh","passageLocation":"Page 3","exactPassage":"An exact passage.","retrievedAt":"2026-01-03T04:05:06+01:00"},{"title":"Web page","publication":null,"publishedOn":null,"locator":"https://example.test/page","documentId":null,"passageLocation":null,"exactPassage":"Another passage.","retrievedAt":"2026-01-04T00:00:00+00:00"}]""";
    private const string GoldenReceipt = """{"uploadId":"50000000-0000-0000-0000-0000000000dd","destination":{"workspaceId":"40000000-0000-0000-0000-0000000000aa","shortKey":"research"},"documentId":"abcdefgh","folderId":"FOLDER","originalFileName":"Evidence.md","size":17}""";

    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000aa");
    private static readonly Guid s_statementRevision = new("30000000-0000-0000-0000-0000000000cc");
    private static readonly Guid s_upload = new("50000000-0000-0000-0000-0000000000dd");

    public void Dispose() => _directory.Dispose();

    [Test]
    public async Task SaveDossier_StoresPageEmbedsInTheirFrozenForm()
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);
        await UploadEvidence(store);

        Sut.SaveDossier(s_workspace, Index, GoldenDraft(), CancellationToken.None);

        // Act
        var actual = await StoredAsync(path, "SELECT Embeds AS Value FROM IndexRecordingRevisions");

        // Assert
        await Assert.That(actual).IsEqualTo(GoldenEmbeds);
    }

    [Test]
    public async Task SaveDossier_StoresStatementSourcesInTheirFrozenForm()
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);
        await UploadEvidence(store);

        Sut.SaveDossier(s_workspace, Index, GoldenDraft(), CancellationToken.None);

        // Act
        var actual = await StoredAsync(path, "SELECT Sources AS Value FROM IndexStatementRevisions");

        // Assert
        await Assert.That(actual).IsEqualTo(GoldenSources);
    }

    [Test]
    public async Task Upload_StoresItsReceiptInItsFrozenForm()
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);

        Guid folder = await UploadEvidence(store);

        // Act
        var actual = await StoredAsync(path, "SELECT ReceiptJson AS Value FROM IndexUploadReceipts");

        // Assert
        await Assert.That(actual).IsEqualTo(GoldenReceipt.Replace("FOLDER", folder.ToString("D"), StringComparison.Ordinal));
    }

    [Test]
    public async Task CreateFolder_StoresTheFolderIdentityInItsFrozenForm()
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);

        Folder folder = store.CreateFolder(s_workspace, Index, "Sources");

        // Act
        // Lowercase and hyphenated. Retained rows hold this form, and queries compare it as text.
        var actual = await StoredAsync(path, "SELECT FolderId AS Value FROM IndexFolders");

        // Assert
        await Assert.That(actual).IsEqualTo(folder.Id.ToString("D"));
    }

    [Test]
    public async Task DeploymentModel_IdentityOfAnIndexRow_IsNeverGeneratedByTheStore()
    {
        // Arrange
        (string path, IndexTestStore _) = await PrepareAsync(_directory);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);

        // Act
        IProperty[] identities = db.Model.GetEntityTypes()
            .Where(entity => entity.ClrType.Assembly.GetName().Name == "Epic.Index.Data.Sql")
            .SelectMany(entity => entity.GetProperties())
            .Where(property => property.ClrType == typeof(Guid) || property.ClrType == typeof(Guid?))
            .ToArray();

        // Assert
        await Assert.That(identities).IsNotEmpty();
        foreach (IProperty identity in identities)
        {
            await Assert.That(identity.ValueGenerated).IsEqualTo(ValueGenerated.Never);
        }
    }

    [Test]
    public async Task CreateIndex_KeyAlreadyInUse_IsAConflict()
    {
        // Arrange
        (string _, IndexTestStore store) = await PrepareAsync(_directory);

        // Act
        Action act = () =>
            store.CreateIndex(new KnowledgeIndex(s_workspace, Index, "Again", ""), CancellationToken.None);

        // Assert
        IndexConflictException conflict = (await Assert.That(act).ThrowsExactly<IndexConflictException>())!;

        await Assert.That(conflict.Message).Contains("already exists", StringComparison.Ordinal);
    }

    [Test]
    [Arguments("2026-01-04T00:00:00+00:00")]
    [Arguments("2026-01-04T00:00:00Z")]
    [Arguments("2026-01-03T19:00:00-05:00")]
    public async Task SaveDossier_LegacySourceTimestampPreservesTheSameStatement(string timestamp)
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);
        IndexDossiers dossiers = Sut;
        DossierDraft draft = UncitedDraft();
        dossiers.SaveDossier(s_workspace, Index, draft, CancellationToken.None);
        // The stored form a row has when it was written before the optional member existed.
        string retained = await StoredAsync(path, "SELECT Sources AS Value FROM IndexStatementRevisions");

        // Act
        string earlier = retained.Replace("\"documentId\":null,", "", StringComparison.Ordinal)
            .Replace("2026-01-04T00:00:00+00:00", timestamp, StringComparison.Ordinal);

        // Assert
        await Assert.That(earlier).Contains(timestamp, StringComparison.Ordinal);
        await Assert.That(earlier).IsNotEqualTo(retained);
        await ExecuteAsync(path, $"UPDATE IndexStatementRevisions SET Sources = {earlier}");
        var next = Guid.NewGuid();
        DossierDraft unchanged = store.EditDossier(s_workspace, Index, draft.DossierId) with { RevisionId = next };

        DossierEntry saved = dossiers.SaveDossier(s_workspace, Index, unchanged, CancellationToken.None);

        await Assert.That(saved.RevisionId).IsEqualTo(next);
        await Assert.That(await StoredAsync(path, "SELECT Sources AS Value FROM IndexStatementRevisions")).IsEqualTo(earlier);
    }

    [Test]
    public async Task SaveDossier_RetainedStatementRevisionWithOtherSources_IsAConflict()
    {
        // Arrange
        (string _, IndexTestStore store) = await PrepareAsync(_directory);
        IndexDossiers dossiers = Sut;
        DossierDraft draft = UncitedDraft();
        dossiers.SaveDossier(s_workspace, Index, draft, CancellationToken.None);

        // Act
        DossierDraft retained = store.EditDossier(s_workspace, Index, draft.DossierId);

        // Assert
        DossierStatementDraft statement = await Assert.That(retained.Statements!).HasSingleItem();
        SourceReferenceDraft source = await Assert.That(statement.Sources).HasSingleItem();
        DossierDraft changed = retained with
        {
            RevisionId = Guid.NewGuid(),
            Statements = [statement with { Sources = [source with { ExactPassage = "Another passage." }] }]
        };

        await Assert.That(() => dossiers.SaveDossier(s_workspace, Index, changed, CancellationToken.None)).ThrowsExactly<IndexConflictException>();
    }

    [Test]
    public async Task SaveDossier_CompetingRevisionsWithTheSameExpectedHead_CommitOnlyOne()
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);
        IndexDossiers dossiers = Sut;
        DossierEntry initial = dossiers.SaveDossier(s_workspace, Index, UncitedDraft(), CancellationToken.None);
        DossierDraft retained = dossiers.EditDossier(s_workspace, Index, initial.Id);
        DossierDraft[] drafts =
        [
            retained with { RevisionId = Guid.NewGuid(), Title = "First edit" },
            retained with { RevisionId = Guid.NewGuid(), Title = "Second edit" }
        ];
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<IndexConflictException?>[] writes = drafts.Select(async draft =>
        {
            await start.Task;
            try
            {
                dossiers.SaveDossier(s_workspace, Index, draft, CancellationToken.None);
                return null;
            }
            catch (IndexConflictException conflict)
            {
                return conflict;
            }
        }).ToArray();

        start.SetResult();
        Exception?[] outcomes = await Task.WhenAll(writes);

        // Act
        IEnumerable<Exception?> actual = outcomes.Where(outcome => outcome is null);

        // Assert
        await Assert.That(actual).HasSingleItem();
        await Assert.That(outcomes.OfType<Exception>().Single()).IsTypeOf<IndexConflictException>();
        DossierDraft winner = drafts[Array.IndexOf(outcomes, null)];
        await Assert.That((dossiers.ListDossiers(s_workspace, Index).Single()).RevisionId).IsEqualTo(winner.RevisionId);
        await Assert.That(await StoredAsync(path, "SELECT CAST(count(*) AS TEXT) AS Value FROM IndexDossierRevisions")).IsEqualTo("2");
        await Assert.That(dossiers.SaveDossier(s_workspace, Index, winner, CancellationToken.None).RevisionId).IsEqualTo(winner.RevisionId);
    }

    [Test]
    public async Task UploadDossierSource_AttachmentFailureRollsBackTheDefaultFolderAndAllowsRetry()
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);
        IndexDossiers dossiers = Sut;
        DossierEntry initial = dossiers.SaveDossier(s_workspace, Index, UncitedDraft(), CancellationToken.None);
        var uploadRevisionId = Guid.NewGuid();
        var content = Convert.ToBase64String(Encoding.UTF8.GetBytes(Evidence));
        DossierEntry Upload() => dossiers.UploadDossierSource(s_workspace, Index, initial.Id, uploadRevisionId,
            null, "Evidence.md", content, null, null, CancellationToken.None);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER fail_attachment BEFORE INSERT ON IndexDossierSources
            WHEN EXISTS (SELECT 1 FROM IndexFolders WHERE Name = 'Dossier sources')
            BEGIN SELECT RAISE(ABORT, 'attachment unavailable'); END;
            """);

        // Act
        Func<DossierEntry> act = () => Upload();

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
        var app = new IndexTestApplication(store);
        IndexTestApplication.IndexToolCalls tools = app.Tools(new CapabilityAuthorization(null));
        CallToolResult uncertain = tools.UploadDossierSource(s_workspace, Index, initial.Id, uploadRevisionId, "Evidence.md", content);
        await Assert.That(uncertain.IsError).IsTrue();
        await Assert.That(uncertain.StructuredContent).IsNull();

        IndexCatalog catalog = store.Catalog();
        await Assert.That(catalog.Folders).IsEmpty();
        await Assert.That(catalog.Documents).IsEmpty();
        DossierRead retained = dossiers.ReadDossier(s_workspace, Index, initial.Id, null);
        await Assert.That(retained.Dossier).IsEqualTo(initial);
        await Assert.That(retained.Sources).IsEmpty();
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_attachment");

        DossierEntry committed = Upload();
        await Assert.That(committed.RevisionId).IsEqualTo(uploadRevisionId);
        await Assert.That(Upload()).IsEqualTo(committed);
        CallToolResult acknowledged = tools.UploadDossierSource(s_workspace, Index, initial.Id, uploadRevisionId, "Evidence.md", content);
        await Assert.That(acknowledged.IsError).IsNotEqualTo(true);
        await Assert.That(acknowledged.StructuredContent!.Value.GetProperty("revisionId").GetGuid()).IsEqualTo(uploadRevisionId);
        var competingRevisionId = Guid.NewGuid();
        CallToolResult duplicate = tools.UploadDossierSource(s_workspace, Index, initial.Id, competingRevisionId, "Evidence.md", content);
        await Assert.That(duplicate.IsError).IsTrue();
        await Assert.That(duplicate.StructuredContent!.Value.GetProperty("writeOutcome").GetString()).IsEqualTo("NotCommitted");
        CallToolResult duplicateRetry = tools.UploadDossierSource(s_workspace, Index, initial.Id, competingRevisionId, "Evidence.md", content);
        await Assert.That(duplicateRetry.StructuredContent!.Value.GetProperty("writeOutcome").GetString()).IsEqualTo("NotCommitted");
        CallToolResult denied = app.Tools(new CapabilityAuthorization("index.read"))
            .UploadDossierSource(s_workspace, Index, initial.Id, uploadRevisionId, "Evidence.md", content);
        await Assert.That(denied.IsError).IsTrue();
        await Assert.That(denied.StructuredContent!.Value.GetProperty("writeOutcome").GetString()).IsEqualTo("Rejected");
        await Assert.That((store.Catalog().Folders.Single()).Name).IsEqualTo("Dossier sources");
        DossierSource source = await Assert.That(dossiers.ReadDossier(s_workspace, Index, initial.Id, null).Sources).HasSingleItem();
        await Assert.That(dossiers.ReadDossierSource(s_workspace, Index, initial.Id, uploadRevisionId, source.Id)).IsEqualTo(Evidence);
    }

    [Test]
    public async Task SaveDossier_RetainedEmbedsInOtherText_KeepsThePageRevision()
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);
        IndexDossiers dossiers = Sut;
        DossierDraft draft = UncitedDraft();
        dossiers.SaveDossier(s_workspace, Index, draft, CancellationToken.None);
        Guid pinned = store.ReadDossier(s_workspace, Index, draft.DossierId, null).MainPage.RevisionId;
        // The same JSON value, written with other spacing.
        string retained = await StoredAsync(path, "SELECT Embeds AS Value FROM IndexRecordingRevisions");

        // Act
        string spaced = retained.Replace("\":", "\": ", StringComparison.Ordinal);

        // Assert
        await Assert.That(spaced).IsNotEqualTo(retained);
        await ExecuteAsync(path, $"UPDATE IndexRecordingRevisions SET Embeds = {spaced}");
        DossierDraft unchanged = store.EditDossier(s_workspace, Index, draft.DossierId) with { RevisionId = Guid.NewGuid() };

        dossiers.SaveDossier(s_workspace, Index, unchanged, CancellationToken.None);

        await Assert.That(store.ReadDossier(s_workspace, Index, draft.DossierId, null).MainPage.RevisionId).IsEqualTo(pinned);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SaveDossier_DescriptionChangeIgnoresCorruptNoncurrentEmbedsAndKeepsThePinnedPage(bool subpage)
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);
        IndexDossiers dossiers = Sut;
        DossierDraft draft = UncitedDraft();
        if (subpage)
        {
            draft = draft with
            {
                MainPage = new DossierPageDraft(Guid.NewGuid(), "Main", "Main body"),
                Subpages = [new(draft.MainPage)]
            };
        }

        dossiers.SaveDossier(s_workspace, Index, draft, CancellationToken.None);
        Guid historical = PinnedPage();

        // Act
        DossierDraft current = store.EditDossier(s_workspace, Index, draft.DossierId);

        // Assert
        DossierPageDraft page = subpage ? (await Assert.That(current.Subpages).HasSingleItem()).Page : current.MainPage;
        DossierPageDraft withoutEmbeds = page with { Embeds = [] };
        current = subpage
            ? current with { Subpages = [new(withoutEmbeds)] }
            : current with { MainPage = withoutEmbeds };
        dossiers.SaveDossier(s_workspace, Index, current with { RevisionId = Guid.NewGuid(), Statements = [] },
            CancellationToken.None);
        Guid expected = PinnedPage();
        await Assert.That(expected).IsNotEqualTo(historical);
        await ExecuteAsync(path, $"""
            UPDATE IndexRecordingRevisions SET Embeds = {"broken JSON"}
            WHERE RecordingRevisionId = {historical.ToString("D")}
            """);
        await Assert.That(PinnedPage()).IsEqualTo(expected);
        DossierDraft edit = store.EditDossier(s_workspace, Index, draft.DossierId) with
        {
            RevisionId = Guid.NewGuid(),
            Description = "Description only"
        };

        DossierEntry saved = dossiers.SaveDossier(s_workspace, Index, edit, CancellationToken.None);

        await Assert.That(saved.Description).IsEqualTo("Description only");
        await Assert.That(PinnedPage()).IsEqualTo(expected);

        Guid PinnedPage()
        {
            DossierOutline outline = store.ReadDossier(s_workspace, Index, draft.DossierId, null);
            return subpage ? outline.Subpages.Single().RevisionId : outline.MainPage.RevisionId;
        }
    }

    [Test]
    [Arguments("broken JSON")]
    [Arguments("[null]")]
    public async Task SaveDossier_OffsetChangeWithUnreadableHistoricalEmbeds_PersistsTheNewOffset(string damagedEmbeds)
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);
        IndexDossiers dossiers = Sut;
        DossierDraft draft = UncitedDraft();
        DossierEmbedDraft placement = await Assert.That(draft.MainPage.Embeds!).HasSingleItem();
        draft = draft with { MainPage = draft.MainPage with { Embeds = [placement with { Offset = 1 }] } };
        dossiers.SaveDossier(s_workspace, Index, draft, CancellationToken.None);
        Guid historical = store.ReadDossier(s_workspace, Index, draft.DossierId, null).MainPage.RevisionId;

        DossierDraft current = store.EditDossier(s_workspace, Index, draft.DossierId);
        dossiers.SaveDossier(s_workspace, Index, current with
        {
            RevisionId = Guid.NewGuid(),
            MainPage = current.MainPage with { Embeds = [placement with { Offset = 0 }] }
        }, CancellationToken.None);
        await ExecuteAsync(path, $"""
            UPDATE IndexRecordingRevisions SET Embeds = {damagedEmbeds}
            WHERE RecordingRevisionId = {historical.ToString("D")}
            """);

        DossierDraft edit = store.EditDossier(s_workspace, Index, draft.DossierId);
        edit = edit with
        {
            RevisionId = Guid.NewGuid(),
            MainPage = edit.MainPage with { Embeds = [await Assert.That(edit.MainPage.Embeds!).HasSingleItem() with { Offset = 1 }] }
        };

        // Act
        dossiers.SaveDossier(s_workspace, Index, edit, CancellationToken.None);

        // Assert
        DossierDraft saved = store.EditDossier(s_workspace, Index, draft.DossierId);
        await Assert.That((saved.MainPage.Embeds!.Single()).Offset).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SaveDossier_OffsetChangeIgnoresUnreadableTimeOnNonmatchingHistoricalPage(bool hasEquivalentHistory)
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);
        IndexDossiers dossiers = Sut;
        DossierDraft draft = UncitedDraft();
        dossiers.SaveDossier(s_workspace, Index, draft, CancellationToken.None);
        Guid historical = store.ReadDossier(s_workspace, Index, draft.DossierId, null).MainPage.RevisionId;

        Guid? equivalent = null;
        if (hasEquivalentHistory)
        {
            dossiers.SaveDossier(s_workspace, Index, WithOffset(1), CancellationToken.None);
            equivalent = store.ReadDossier(s_workspace, Index, draft.DossierId, null).MainPage.RevisionId;
        }

        dossiers.SaveDossier(s_workspace, Index, WithOffset(0), CancellationToken.None);
        await ExecuteAsync(path, $"""
            UPDATE IndexRecordingRevisions SET CreatedAtUtc = {"not a timestamp"}
            WHERE RecordingRevisionId = {historical.ToString("D")}
            """);
        DossierDraft edit = WithOffset(1);

        // Act
        dossiers.SaveDossier(s_workspace, Index, edit, CancellationToken.None);

        // Assert
        var reopened = new IndexTestStore(path, new SqliteWorkspaceCatalogQueryService(path));
        DossierDraft saved = reopened.EditDossier(s_workspace, Index, draft.DossierId);
        await Assert.That((saved.MainPage.Embeds!.Single()).Offset).IsEqualTo(1);
        Guid pinned = reopened.ReadDossier(s_workspace, Index, draft.DossierId, null).MainPage.RevisionId;
        if (equivalent is { } retained)
        {
            await Assert.That(pinned).IsEqualTo(retained);
        }
        else
        {
            await Assert.That(pinned).IsNotEqualTo(historical);
        }

        DossierDraft WithOffset(int offset)
        {
            DossierDraft current = store.EditDossier(s_workspace, Index, draft.DossierId);
            DossierEmbedDraft placement = current.MainPage.Embeds!.Single();
            return current with
            {
                RevisionId = Guid.NewGuid(),
                MainPage = current.MainPage with { Embeds = [placement with { Offset = offset }] }
            };
        }
    }

    [Test]
    public async Task SaveDossier_AResavedEmptySubpageWithSpacedJsonRemainsAFolder()
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);
        IndexDossiers dossiers = Sut;
        var folder = new DossierPageDraft(Guid.NewGuid(), "Folder", "");
        DossierDraft draft = UncitedDraft() with { Subpages = [new(folder)] };
        dossiers.SaveDossier(s_workspace, Index, draft, CancellationToken.None);

        // Act
        DossierLink[] actual = store.ReadDossier(s_workspace, Index, draft.DossierId, null).Subpages;

        // Assert
        Guid pinned = (await Assert.That(actual).HasSingleItem()).RevisionId;
        await ExecuteAsync(path, $"""
            UPDATE IndexRecordingRevisions SET Embeds = {"[ ]"}
            WHERE RecordingRevisionId = {pinned.ToString("D")}
            """);
        DossierDraft edit = store.EditDossier(s_workspace, Index, draft.DossierId) with { RevisionId = Guid.NewGuid() };

        DossierEntry saved = dossiers.SaveDossier(s_workspace, Index, edit, CancellationToken.None);

        DossierLink folderLink = await Assert.That(store.ReadDossier(s_workspace, Index, saved.Id, saved.RevisionId).Subpages).HasSingleItem();
        await Assert.That(folderLink.RevisionId).IsEqualTo(pinned);
        await Assert.That(folderLink.HasContent).IsFalse();
    }

    [Test]
    public async Task ReadDossier_CorruptEmbedsInAPinnedSubpage_IsAStorageFailure()
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);
        var subpage = new DossierPageDraft(Guid.NewGuid(), "Related", "");
        DossierDraft draft = UncitedDraft() with { Subpages = [new(subpage)] };
        Sut.SaveDossier(s_workspace, Index, draft, CancellationToken.None);

        // Act
        DossierLink[] actual = store.ReadDossier(s_workspace, Index, draft.DossierId, null).Subpages;

        // Assert
        Guid pinned = (await Assert.That(actual).HasSingleItem()).RevisionId;
        await ExecuteAsync(path, $"""
            UPDATE IndexRecordingRevisions SET Embeds = {"[null]"}
            WHERE RecordingRevisionId = {pinned.ToString("D")}
            """);

        await Assert.That(() => store.ReadDossier(s_workspace, Index, draft.DossierId, null)).ThrowsExactly<IndexStorageException>();
    }

    [Test]
    public async Task CreateIndex_WhenWorkspaceLookupFails_ReportsUnavailableStorage()
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);
        await ExecuteAsync(path, $"ALTER TABLE Workspaces RENAME TO UnavailableWorkspaces");

        // Act
        Action act = () =>
            store.CreateIndex(new KnowledgeIndex(s_workspace, "new-index", "New index", ""), CancellationToken.None);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;

        await Assert.That(failure.InnerException).IsTypeOf<WorkspaceStorageException>();
    }

    [Test]
    public async Task Catalog_StoredFolderIdentityIsNotAGuid_IsAStorageFailure()
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);
        store.CreateFolder(s_workspace, Index, "Sources");
        await ExecuteAsync(path, $"UPDATE IndexFolders SET FolderId = {"not-a-guid"}");

        // Act
        Func<IndexCatalog> act = () => store.Catalog();

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    [Test]
    [Arguments("null")]
    [Arguments("[null]")]
    [Arguments("[{\"offset\":4}]")]
    [Arguments("[{\"statementRevisionId\":\"30000000-0000-0000-0000-0000000000cc\",\"offset\":4}")]
    public async Task ReadDossier_DamagedStoredEmbeds_IsAStorageFailure(string embeds)
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);
        DossierDraft draft = UncitedDraft();
        Sut.SaveDossier(s_workspace, Index, draft, CancellationToken.None);
        await ExecuteAsync(path, $"UPDATE IndexRecordingRevisions SET Embeds = {embeds}");

        // Act
        Func<DossierOutline> act = () => store.ReadDossier(s_workspace, Index, draft.DossierId, null);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    [Test]
    [Arguments("null")]
    [Arguments("[null]")]
    [Arguments("[{\"title\":null,\"locator\":\"https://example.test/page\",\"exactPassage\":\"A passage.\",\"retrievedAt\":\"2026-01-04T00:00:00+00:00\"}]")]
    [Arguments("[{\"title\":\"Web page\",\"exactPassage\":\"A passage.\",\"retrievedAt\":\"2026-01-04T00:00:00+00:00\"}]")]
    public async Task ReadDossier_DamagedStoredSources_IsAStorageFailure(string sources)
    {
        // Arrange
        (string path, IndexTestStore store) = await PrepareAsync(_directory);
        DossierDraft draft = UncitedDraft();
        Sut.SaveDossier(s_workspace, Index, draft, CancellationToken.None);
        await ExecuteAsync(path, $"UPDATE IndexStatementRevisions SET Sources = {sources}");

        // Act
        Func<DossierOutline> act = () => store.ReadDossier(s_workspace, Index, draft.DossierId, null);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    // One page that embeds one statement, whose two sources fill every stored member between them.
    private static DossierDraft GoldenDraft() => new(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "Description", "Summary",
        new(Guid.NewGuid(), "Main", "Main body", [new(s_statementRevision, 4)]), [], [Document],
        [
            new(Guid.NewGuid(), s_statementRevision, "Claim",
            [
                new("Report \u00E9", "https://example.test/report", Evidence, new DateTimeOffset(2026, 1, 3, 4, 5, 6, TimeSpan.FromHours(1)),
                    "Journal", new DateOnly(2026, 1, 2), "Page 3", Document),
                new("Web page", "https://example.test/page", "Another passage.", new DateTimeOffset(2026, 1, 4, 0, 0, 0, TimeSpan.Zero))
            ])
        ]);

    // One page that embeds one statement with one source that cites no upload.
    private static DossierDraft UncitedDraft()
    {
        var statement = new DossierStatementDraft(Guid.NewGuid(), Guid.NewGuid(), "Claim",
            [new("Web page", "https://example.test/page", "A passage.", new DateTimeOffset(2026, 1, 4, 0, 0, 0, TimeSpan.Zero))]);
        return new(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "Description", "Summary",
            new(Guid.NewGuid(), "Main", "Main body", [new(statement.RevisionId, 4)]), [], [], [statement]);
    }

    private static async Task<Guid> UploadEvidence(IndexTestStore store)
    {
        Folder folder = store.CreateFolder(s_workspace, Index, "Sources");
        var command = new UploadCommand(s_upload, new(s_workspace, Index), folder.Id, "Evidence.md",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(Evidence)), null, null);
        var admitted = AdmittedUpload.Create(command, new DocumentId(Document));
        await Assert.That(store.Upload(admitted, CancellationToken.None)).IsTypeOf<UploadStoreResult.Committed>();
        return folder.Id;
    }

    private static async Task<(string Path, IndexTestStore Store)> PrepareAsync(TemporaryDirectory directory)
    {
        var path = Path.Combine(directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertWorkspace(s_workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "formats", "Formats");
        }

        var store = new IndexTestStore(path, new SqliteWorkspaceCatalogQueryService(path));
        store.CreateIndex(new KnowledgeIndex(s_workspace, Index, "Research", ""), CancellationToken.None);
        return (path, store);
    }

    private static async Task<string> StoredAsync(string path, string query)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        return await db.Database.SqlQueryRaw<string>(query).SingleAsync();
    }

    private static async Task ExecuteAsync(string path, FormattableString statement)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await db.Database.ExecuteSqlAsync(statement);
    }
}
