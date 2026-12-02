using System.Text;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Xunit;

namespace Epic.ContractTests;

/// <summary>
/// Pins what the Index adapter stores and how it reports a conflict or a damaged row.
/// </summary>
/// <remarks>
/// The golden texts are the stored form of retained rows. A test that fails on one of them means the
/// stored form changed, which needs a migration of the retained rows, not a new golden text.
/// </remarks>
[Trait("Requirement", "module-data-sql")]
public sealed class IndexStorageContractTests
{
    private const string Index = "research";
    private const string Document = "abcdefgh";
    private const string Evidence = "An exact passage.";
    private const string GoldenEmbeds = """[{"statementRevisionId":"30000000-0000-0000-0000-0000000000cc","offset":4}]""";
    private const string GoldenSources = """[{"title":"Report \u00E9","publication":"Journal","publishedOn":"2026-01-02","locator":"https://example.test/report","documentId":"abcdefgh","passageLocation":"Page 3","exactPassage":"An exact passage.","retrievedAt":"2026-01-03T04:05:06+01:00"},{"title":"Web page","publication":null,"publishedOn":null,"locator":"https://example.test/page","documentId":null,"passageLocation":null,"exactPassage":"Another passage.","retrievedAt":"2026-01-04T00:00:00+00:00"}]""";
    private const string GoldenReceipt = """{"uploadId":"50000000-0000-0000-0000-0000000000dd","destination":{"workspaceId":"40000000-0000-0000-0000-0000000000aa","shortKey":"research"},"documentId":"abcdefgh","folderId":"FOLDER","originalFileName":"Evidence.md","size":17}""";

    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000aa");
    private static readonly Guid s_statementRevision = new("30000000-0000-0000-0000-0000000000cc");
    private static readonly Guid s_upload = new("50000000-0000-0000-0000-0000000000dd");

    [Fact]
    public async Task SaveDossier_StoresPageEmbedsInTheirFrozenForm()
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);
        UploadEvidence(store);

        new IndexDossiers(store).SaveDossier(s_workspace, Index, GoldenDraft(), CancellationToken.None);

        Assert.Equal(GoldenEmbeds, await StoredAsync(path, "SELECT Embeds AS Value FROM IndexRecordingRevisions"));
    }

    [Fact]
    public async Task SaveDossier_StoresStatementSourcesInTheirFrozenForm()
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);
        UploadEvidence(store);

        new IndexDossiers(store).SaveDossier(s_workspace, Index, GoldenDraft(), CancellationToken.None);

        Assert.Equal(GoldenSources, await StoredAsync(path, "SELECT Sources AS Value FROM IndexStatementRevisions"));
    }

    [Fact]
    public async Task Upload_StoresItsReceiptInItsFrozenForm()
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);

        Guid folder = UploadEvidence(store);

        Assert.Equal(GoldenReceipt.Replace("FOLDER", folder.ToString("D"), StringComparison.Ordinal),
            await StoredAsync(path, "SELECT ReceiptJson AS Value FROM IndexUploadReceipts"));
    }

    [Fact]
    public async Task CreateFolder_StoresTheFolderIdentityInItsFrozenForm()
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);

        Folder folder = store.CreateFolder(s_workspace, Index, "Sources");

        // Lowercase and hyphenated. Retained rows hold this form, and queries compare it as text.
        Assert.Equal(folder.Id.ToString("D"), await StoredAsync(path, "SELECT FolderId AS Value FROM IndexFolders"));
    }

    [Fact]
    public async Task DeploymentModel_IdentityOfAnIndexRow_IsNeverGeneratedByTheStore()
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore _) = await PrepareAsync(directory);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);

        IProperty[] identities = db.Model.GetEntityTypes()
            .Where(entity => entity.ClrType.Assembly.GetName().Name == "Epic.Index.Data.Sql")
            .SelectMany(entity => entity.GetProperties())
            .Where(property => property.ClrType == typeof(Guid) || property.ClrType == typeof(Guid?))
            .ToArray();

        Assert.NotEmpty(identities);
        Assert.All(identities, identity => Assert.Equal(ValueGenerated.Never, identity.ValueGenerated));
    }

    [Fact]
    public async Task CreateIndex_KeyAlreadyInUse_IsAConflict()
    {
        using var directory = new TemporaryDirectory();
        (string _, IndexTestStore store) = await PrepareAsync(directory);

        IndexConflictException conflict = Assert.Throws<IndexConflictException>(() =>
            store.CreateIndex(new KnowledgeIndex(s_workspace, Index, "Again", ""), CancellationToken.None));

        Assert.Contains("already exists", conflict.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2026-01-04T00:00:00+00:00")]
    [InlineData("2026-01-04T00:00:00Z")]
    [InlineData("2026-01-03T19:00:00-05:00")]
    public async Task SaveDossier_LegacySourceTimestampPreservesTheSameStatement(string timestamp)
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);
        var dossiers = new IndexDossiers(store);
        DossierDraft draft = UncitedDraft();
        dossiers.SaveDossier(s_workspace, Index, draft, CancellationToken.None);
        // The stored form a row has when it was written before the optional member existed.
        string retained = await StoredAsync(path, "SELECT Sources AS Value FROM IndexStatementRevisions");
        string earlier = retained.Replace("\"documentId\":null,", "", StringComparison.Ordinal)
            .Replace("2026-01-04T00:00:00+00:00", timestamp, StringComparison.Ordinal);
        Assert.Contains(timestamp, earlier, StringComparison.Ordinal);
        Assert.NotEqual(retained, earlier);
        await ExecuteAsync(path, $"UPDATE IndexStatementRevisions SET Sources = {earlier}");
        var next = Guid.NewGuid();
        DossierDraft unchanged = store.EditDossier(s_workspace, Index, draft.DossierId) with { RevisionId = next };

        DossierEntry saved = dossiers.SaveDossier(s_workspace, Index, unchanged, CancellationToken.None);

        Assert.Equal(next, saved.RevisionId);
        Assert.Equal(earlier, await StoredAsync(path, "SELECT Sources AS Value FROM IndexStatementRevisions"));
    }

    [Fact]
    public async Task SaveDossier_RetainedStatementRevisionWithOtherSources_IsAConflict()
    {
        using var directory = new TemporaryDirectory();
        (string _, IndexTestStore store) = await PrepareAsync(directory);
        var dossiers = new IndexDossiers(store);
        DossierDraft draft = UncitedDraft();
        dossiers.SaveDossier(s_workspace, Index, draft, CancellationToken.None);
        DossierDraft retained = store.EditDossier(s_workspace, Index, draft.DossierId);
        DossierStatementDraft statement = Assert.Single(retained.Statements!);
        SourceReferenceDraft source = Assert.Single(statement.Sources);
        DossierDraft changed = retained with
        {
            RevisionId = Guid.NewGuid(),
            Statements = [statement with { Sources = [source with { ExactPassage = "Another passage." }] }]
        };

        Assert.Throws<IndexConflictException>(() => dossiers.SaveDossier(s_workspace, Index, changed, CancellationToken.None));
    }

    [Fact]
    public async Task SaveDossier_CompetingRevisionsWithTheSameExpectedHead_CommitOnlyOne()
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);
        var dossiers = new IndexDossiers(store);
        DossierEntry initial = dossiers.SaveDossier(s_workspace, Index, UncitedDraft(), CancellationToken.None);
        DossierDraft retained = dossiers.EditDossier(s_workspace, Index, initial.Id);
        DossierDraft[] drafts =
        [
            retained with { RevisionId = Guid.NewGuid(), Title = "First edit" },
            retained with { RevisionId = Guid.NewGuid(), Title = "Second edit" }
        ];
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<Exception?>[] writes = drafts.Select(async draft =>
        {
            await start.Task;
            return Record.Exception(() => dossiers.SaveDossier(s_workspace, Index, draft, CancellationToken.None));
        }).ToArray();

        start.SetResult();
        Exception?[] outcomes = await Task.WhenAll(writes);

        Assert.Single(outcomes, outcome => outcome is null);
        Assert.IsType<IndexConflictException>(Assert.Single(outcomes.OfType<Exception>()));
        DossierDraft winner = drafts[Array.IndexOf(outcomes, null)];
        Assert.Equal(winner.RevisionId, Assert.Single(dossiers.ListDossiers(s_workspace, Index)).RevisionId);
        Assert.Equal("2", await StoredAsync(path, "SELECT CAST(count(*) AS TEXT) AS Value FROM IndexDossierRevisions"));
        Assert.Equal(winner.RevisionId, dossiers.SaveDossier(s_workspace, Index, winner, CancellationToken.None).RevisionId);
    }

    [Fact]
    public async Task UploadDossierSource_AttachmentFailureRollsBackTheDefaultFolderAndAllowsRetry()
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);
        var dossiers = new IndexDossiers(store);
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

        Assert.Throws<IndexStorageException>(() => Upload());

        IndexCatalog catalog = store.Catalog();
        Assert.Empty(catalog.Folders);
        Assert.Empty(catalog.Documents);
        DossierRead retained = dossiers.ReadDossier(s_workspace, Index, initial.Id, null);
        Assert.Equal(initial, retained.Dossier);
        Assert.Empty(retained.Sources);
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_attachment");

        DossierEntry committed = Upload();
        Assert.Equal(uploadRevisionId, committed.RevisionId);
        Assert.Equal(committed, Upload());
        Assert.Equal("Dossier sources", Assert.Single(store.Catalog().Folders).Name);
        DossierSource source = Assert.Single(dossiers.ReadDossier(s_workspace, Index, initial.Id, null).Sources);
        Assert.Equal(Evidence, dossiers.ReadDossierSource(s_workspace, Index, initial.Id, uploadRevisionId, source.Id));
    }

    [Fact]
    public async Task SaveDossier_RetainedEmbedsInOtherText_KeepsThePageRevision()
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);
        var dossiers = new IndexDossiers(store);
        DossierDraft draft = UncitedDraft();
        dossiers.SaveDossier(s_workspace, Index, draft, CancellationToken.None);
        Guid pinned = store.ReadDossier(s_workspace, Index, draft.DossierId, null).MainPage.RevisionId;
        // The same JSON value, written with other spacing.
        string retained = await StoredAsync(path, "SELECT Embeds AS Value FROM IndexRecordingRevisions");
        string spaced = retained.Replace("\":", "\": ", StringComparison.Ordinal);
        Assert.NotEqual(retained, spaced);
        await ExecuteAsync(path, $"UPDATE IndexRecordingRevisions SET Embeds = {spaced}");
        DossierDraft unchanged = store.EditDossier(s_workspace, Index, draft.DossierId) with { RevisionId = Guid.NewGuid() };

        dossiers.SaveDossier(s_workspace, Index, unchanged, CancellationToken.None);

        Assert.Equal(pinned, store.ReadDossier(s_workspace, Index, draft.DossierId, null).MainPage.RevisionId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveDossier_DescriptionChangeIgnoresCorruptNoncurrentEmbedsAndKeepsThePinnedPage(bool subpage)
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);
        var dossiers = new IndexDossiers(store);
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
        DossierDraft current = store.EditDossier(s_workspace, Index, draft.DossierId);
        DossierPageDraft page = subpage ? Assert.Single(current.Subpages).Page : current.MainPage;
        DossierPageDraft withoutEmbeds = page with { Embeds = [] };
        current = subpage
            ? current with { Subpages = [new(withoutEmbeds)] }
            : current with { MainPage = withoutEmbeds };
        dossiers.SaveDossier(s_workspace, Index, current with { RevisionId = Guid.NewGuid(), Statements = [] },
            CancellationToken.None);
        Guid expected = PinnedPage();
        Assert.NotEqual(historical, expected);
        await ExecuteAsync(path, $"""
            UPDATE IndexRecordingRevisions SET Embeds = {"broken JSON"}
            WHERE RecordingRevisionId = {historical.ToString("D")}
            """);
        Assert.Equal(expected, PinnedPage());
        DossierDraft edit = store.EditDossier(s_workspace, Index, draft.DossierId) with
        {
            RevisionId = Guid.NewGuid(),
            Description = "Description only"
        };

        DossierEntry saved = dossiers.SaveDossier(s_workspace, Index, edit, CancellationToken.None);

        Assert.Equal("Description only", saved.Description);
        Assert.Equal(expected, PinnedPage());

        Guid PinnedPage()
        {
            DossierOutline outline = store.ReadDossier(s_workspace, Index, draft.DossierId, null);
            return subpage ? Assert.Single(outline.Subpages).RevisionId : outline.MainPage.RevisionId;
        }
    }

    [Theory]
    [InlineData("broken JSON")]
    [InlineData("[null]")]
    public async Task SaveDossier_OffsetChangeWithUnreadableHistoricalEmbeds_PersistsTheNewOffset(string damagedEmbeds)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);
        var dossiers = new IndexDossiers(store);
        DossierDraft draft = UncitedDraft();
        DossierEmbedDraft placement = Assert.Single(draft.MainPage.Embeds!);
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
            MainPage = edit.MainPage with { Embeds = [Assert.Single(edit.MainPage.Embeds!) with { Offset = 1 }] }
        };

        // Act
        dossiers.SaveDossier(s_workspace, Index, edit, CancellationToken.None);

        // Assert
        DossierDraft saved = store.EditDossier(s_workspace, Index, draft.DossierId);
        Assert.Equal(1, Assert.Single(saved.MainPage.Embeds!).Offset);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveDossier_OffsetChangeIgnoresUnreadableTimeOnNonmatchingHistoricalPage(bool hasEquivalentHistory)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);
        var dossiers = new IndexDossiers(store);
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
        Assert.Equal(1, Assert.Single(saved.MainPage.Embeds!).Offset);
        Guid pinned = reopened.ReadDossier(s_workspace, Index, draft.DossierId, null).MainPage.RevisionId;
        if (equivalent is { } retained)
        {
            Assert.Equal(retained, pinned);
        }
        else
        {
            Assert.NotEqual(historical, pinned);
        }

        DossierDraft WithOffset(int offset)
        {
            DossierDraft current = store.EditDossier(s_workspace, Index, draft.DossierId);
            DossierEmbedDraft placement = Assert.Single(current.MainPage.Embeds!);
            return current with
            {
                RevisionId = Guid.NewGuid(),
                MainPage = current.MainPage with { Embeds = [placement with { Offset = offset }] }
            };
        }
    }

    [Fact]
    public async Task SaveDossier_AResavedEmptySubpageWithSpacedJsonRemainsAFolder()
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);
        var dossiers = new IndexDossiers(store);
        var folder = new DossierPageDraft(Guid.NewGuid(), "Folder", "");
        DossierDraft draft = UncitedDraft() with { Subpages = [new(folder)] };
        dossiers.SaveDossier(s_workspace, Index, draft, CancellationToken.None);
        Guid pinned = Assert.Single(store.ReadDossier(s_workspace, Index, draft.DossierId, null).Subpages).RevisionId;
        await ExecuteAsync(path, $"""
            UPDATE IndexRecordingRevisions SET Embeds = {"[ ]"}
            WHERE RecordingRevisionId = {pinned.ToString("D")}
            """);
        DossierDraft edit = store.EditDossier(s_workspace, Index, draft.DossierId) with { RevisionId = Guid.NewGuid() };

        DossierEntry saved = dossiers.SaveDossier(s_workspace, Index, edit, CancellationToken.None);

        DossierLink folderLink = Assert.Single(store.ReadDossier(s_workspace, Index, saved.Id, saved.RevisionId).Subpages);
        Assert.Equal(pinned, folderLink.RevisionId);
        Assert.False(folderLink.HasContent);
    }

    [Fact]
    public async Task ReadDossier_CorruptEmbedsInAPinnedSubpage_IsAStorageFailure()
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);
        var subpage = new DossierPageDraft(Guid.NewGuid(), "Related", "");
        DossierDraft draft = UncitedDraft() with { Subpages = [new(subpage)] };
        new IndexDossiers(store).SaveDossier(s_workspace, Index, draft, CancellationToken.None);
        Guid pinned = Assert.Single(store.ReadDossier(s_workspace, Index, draft.DossierId, null).Subpages).RevisionId;
        await ExecuteAsync(path, $"""
            UPDATE IndexRecordingRevisions SET Embeds = {"[null]"}
            WHERE RecordingRevisionId = {pinned.ToString("D")}
            """);

        Assert.Throws<IndexStorageException>(() => store.ReadDossier(s_workspace, Index, draft.DossierId, null));
    }

    [Fact]
    public async Task CreateIndex_WhenWorkspaceLookupFails_ReportsUnavailableStorage()
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);
        await ExecuteAsync(path, $"ALTER TABLE Workspaces RENAME TO UnavailableWorkspaces");

        IndexStorageException failure = Assert.Throws<IndexStorageException>(() =>
            store.CreateIndex(new KnowledgeIndex(s_workspace, "new-index", "New index", ""), CancellationToken.None));

        Assert.IsType<WorkspaceStorageException>(failure.InnerException);
    }

    [Fact]
    public async Task Catalog_StoredFolderIdentityIsNotAGuid_IsAStorageFailure()
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);
        store.CreateFolder(s_workspace, Index, "Sources");
        await ExecuteAsync(path, $"UPDATE IndexFolders SET FolderId = {"not-a-guid"}");

        Assert.Throws<IndexStorageException>(() => store.Catalog());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[{\"offset\":4}]")]
    [InlineData("[{\"statementRevisionId\":\"30000000-0000-0000-0000-0000000000cc\",\"offset\":4}")]
    public async Task ReadDossier_DamagedStoredEmbeds_IsAStorageFailure(string embeds)
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);
        DossierDraft draft = UncitedDraft();
        new IndexDossiers(store).SaveDossier(s_workspace, Index, draft, CancellationToken.None);
        await ExecuteAsync(path, $"UPDATE IndexRecordingRevisions SET Embeds = {embeds}");

        Assert.Throws<IndexStorageException>(() => store.ReadDossier(s_workspace, Index, draft.DossierId, null));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[{\"title\":null,\"locator\":\"https://example.test/page\",\"exactPassage\":\"A passage.\",\"retrievedAt\":\"2026-01-04T00:00:00+00:00\"}]")]
    [InlineData("[{\"title\":\"Web page\",\"exactPassage\":\"A passage.\",\"retrievedAt\":\"2026-01-04T00:00:00+00:00\"}]")]
    public async Task ReadDossier_DamagedStoredSources_IsAStorageFailure(string sources)
    {
        using var directory = new TemporaryDirectory();
        (string path, IndexTestStore store) = await PrepareAsync(directory);
        DossierDraft draft = UncitedDraft();
        new IndexDossiers(store).SaveDossier(s_workspace, Index, draft, CancellationToken.None);
        await ExecuteAsync(path, $"UPDATE IndexStatementRevisions SET Sources = {sources}");

        Assert.Throws<IndexStorageException>(() => store.ReadDossier(s_workspace, Index, draft.DossierId, null));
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

    private static Guid UploadEvidence(IndexTestStore store)
    {
        Folder folder = store.CreateFolder(s_workspace, Index, "Sources");
        var command = new UploadCommand(s_upload, new(s_workspace, Index), folder.Id, "Evidence.md",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(Evidence)), null, null);
        var admitted = AdmittedUpload.Create(command, new DocumentId(Document));
        Assert.IsType<UploadStoreResult.Committed>(store.Upload(admitted, CancellationToken.None));
        return folder.Id;
    }

    private static async Task<(string Path, IndexTestStore Store)> PrepareAsync(TemporaryDirectory directory)
    {
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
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
