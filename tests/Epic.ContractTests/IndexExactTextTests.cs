using Epic.Index;
using Epic.Testing;
using Epic.Workspace.Data.Sql;

namespace Epic.ContractTests;

/// <summary>
/// Pins that the SQLite storage of the indexes compares the text a caller gives exactly, spaces at the end included,
/// and that it still compares a key with a plain <c>=</c>.
/// </summary>
public sealed class IndexExactTextTests : IDisposable
{
    private const string Key = "research";
    private const string KeyWithSpace = "research ";
    private const string MainBody = "Main body";

    private static readonly Guid s_upload = new("60000000-0000-0000-0000-000000000001");
    private static readonly Guid s_dossier = new("60000000-0000-0000-0000-000000000002");
    private static readonly Guid s_firstRevision = new("60000000-0000-0000-0000-000000000003");
    private static readonly Guid s_secondRevision = new("60000000-0000-0000-0000-000000000004");
    private static readonly Guid s_mainPage = new("60000000-0000-0000-0000-000000000005");

    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Removes the temporary directory of the test, with its database.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    [Test]
    [EpicRequirement("index-domain")]
    public async Task RequireIndexAsync_KeyWithSpaceAtTheEnd_FindsNoIndex()
    {
        // Arrange
        IndexTestApplication application = await PrepareAsync();

        // Act and assert
        Func<Task> act = () => application.Catalogs.RequireIndexAsync(CatalogSeed.Workspace, KeyWithSpace, CancellationToken.None);
        await Assert.That(act).ThrowsExactly<IndexNotFoundException>();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task SourcesAsync_KeyWithSpaceAtTheEnd_FindsNoSources()
    {
        // Arrange
        IndexTestApplication application = await PrepareAsync();

        // Act and assert
        Func<Task> act = () => application.Catalogs.SourcesAsync(CatalogSeed.Workspace, KeyWithSpace, CancellationToken.None);
        await Assert.That(act).ThrowsExactly<IndexNotFoundException>();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task ListDossiersAsync_KeyWithSpaceAtTheEnd_FindsNoDossier()
    {
        // Arrange
        IndexTestApplication application = await PrepareAsync();

        // Act and assert
        Func<Task> act = () => application.Dossiers.ListDossiersAsync(CatalogSeed.Workspace, KeyWithSpace, CancellationToken.None);
        await Assert.That(act).ThrowsExactly<IndexNotFoundException>();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task SourcesAsync_KeyWithoutSpace_FindsTheDocument()
    {
        // Arrange
        IndexTestApplication application = await PrepareAsync();

        // Act
        IndexSources sources = await application.Catalogs.SourcesAsync(CatalogSeed.Workspace, Key, CancellationToken.None);

        // Assert
        await Assert.That(sources.Documents.Select(document => document.OriginalFileName)).IsEquivalentTo(["evidence.md"]);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SaveDossierAsync_MainPageDiffersOnlyBySpaceAtTheEndOfItsMarkdown_PinsNewPageRevision()
    {
        // Arrange
        IndexTestApplication application = await PrepareAsync();
        Guid saved = (await application.Dossiers.ReadDossierAsync(CatalogSeed.Workspace, Key, s_dossier, null, CancellationToken.None))
            .MainPage.RevisionId;
        DossierDraft edited = await application.Dossiers.EditDossierAsync(CatalogSeed.Workspace, Key, s_dossier, CancellationToken.None);
        DossierDraft spaced = edited with { RevisionId = s_secondRevision, MainPage = edited.MainPage with { Markdown = MainBody + " " } };

        // Act
        await application.Dossiers.SaveDossierAsync(CatalogSeed.Workspace, Key, spaced, CancellationToken.None);

        // Assert
        DossierRead read = await application.Dossiers.ReadDossierAsync(CatalogSeed.Workspace, Key, s_dossier, null, CancellationToken.None);
        await Assert.That(read.MainPage.RevisionId).IsNotEqualTo(saved);
        await Assert.That(read.MainPage.Markdown).IsEqualTo(MainBody + " ");
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task RequireIndexAsync_OnSqlite_ComparesTheKeyWithPlainEquals()
    {
        // Arrange
        IndexTestApplication application = await PrepareAsync();
        using var commands = new SqliteQueryPlan.Commands(Database);
        // No function around the column, so the database seeks the key on its index.
        const string expected = """
            SELECT "i"."WorkspaceId", "i"."IndexKey", "i"."Title", "i"."Description"
            FROM "Indexes" AS "i"
            WHERE "i"."WorkspaceId" = @workspace AND "i"."IndexKey" = @shortKey
            LIMIT 2
            """;

        // Act
        await application.Catalogs.RequireIndexAsync(CatalogSeed.Workspace, Key, CancellationToken.None);

        // Assert
        SqliteQueryPlan.CapturedCommand lookup = await Assert.That(commands.Executed
            .Where(command => command.Sql.Contains("FROM \"Indexes\"", StringComparison.Ordinal))).HasSingleItem();
        await Assert.That(lookup!.Sql.ReplaceLineEndings("\n")).IsEqualTo(expected.ReplaceLineEndings("\n"));
    }

    // One index with a folder, a document and a dossier whose main page is plain text.
    private async Task<IndexTestApplication> PrepareAsync()
    {
        await TestDatabase.CreateAsync(Database);
        await CatalogSeed.EnsureRepositoryAsync(Database);
        var application = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));
        await application.Catalogs.CreateIndexAsync(CatalogSeed.Workspace, Key, "Research", "", CancellationToken.None);
        IndexFolder folder = await application.Catalogs.CreateFolderAsync(CatalogSeed.Workspace, Key, "Sources", CancellationToken.None);
        await application.Documents.UploadAsync(new(s_upload, new(CatalogSeed.Workspace, Key), folder.Id, "evidence.md", null,
            "Evidence", null, "# Evidence"), CancellationToken.None);
        await application.Dossiers.SaveDossierAsync(CatalogSeed.Workspace, Key, new DossierDraft(s_dossier, s_firstRevision, null,
            "Dossier", "", "Summary", new(s_mainPage, "Main", MainBody), [], [], []), CancellationToken.None);
        return application;
    }
}
