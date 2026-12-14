using System.Text;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Requests;
using Epic.Requests;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.ContractTests.LocalIndexStorage;

/// <summary>
/// Holds the local SQL storage to keeping the account that made a write on the rows the write adds: a document, the
/// receipt of its upload and a dossier revision.
/// </summary>
/// <remarks>
/// The use cases run on the registered ports, and the columns are read back with SQL, because nothing else reads them.
/// </remarks>
[Property("Requirement", "module-data-sql")]
public sealed class IndexWriteActorTests : IDisposable
{
    private const string Actor = "person-4417@example.test";
    private const string Index = "research";
    private const string Folder = "Sources";
    private const string Document = "abcdefgh";
    private const string Migration = "_RecordWhoWrote";

    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000aa");
    private static readonly Guid s_upload = new("50000000-0000-0000-0000-0000000000dd");
    private static readonly Guid s_request = new("50000000-0000-0000-0000-0000000000ee");
    private static readonly Guid s_dossier = new("60000000-0000-0000-0000-000000000001");
    private static readonly Guid s_revision = new("60000000-0000-0000-0000-000000000002");
    private static readonly Guid s_sourceRevision = new("60000000-0000-0000-0000-000000000003");
    private static readonly Guid s_page = new("60000000-0000-0000-0000-000000000004");
    private static readonly Guid s_statement = new("60000000-0000-0000-0000-000000000005");
    private static readonly Guid s_statementRevision = new("60000000-0000-0000-0000-000000000006");
    private static readonly string s_content = Convert.ToBase64String(Encoding.UTF8.GetBytes("An exact passage."));

    private readonly TemporaryDirectory _directory = new();
    private string Database => Path.Combine(_directory.Path, "epic.db");
    private IndexTestStore Store => new(Database, new SqliteWorkspaceCatalogQueryService(Database));

    public void Dispose() => _directory.Dispose();

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Upload_UseCaseWithAnActor_StoresTheActorOnTheDocumentAndItsReceipt(CancellationToken cancellationToken)
    {
        // Arrange
        Guid folder = await PrepareAsync(cancellationToken);
        var documents = new IndexDocuments(Store, Store, new FixedActor(Actor));

        // Act
        await documents.UploadAsync(Upload(folder), cancellationToken);

        // Assert
        await Assert.That(await CreatedByAsync("IndexDocuments", cancellationToken)).IsEqualTo(Actor);
        await Assert.That(await CreatedByAsync("IndexUploadReceipts", cancellationToken)).IsEqualTo(Actor);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task Upload_UseCaseWithoutAnActor_StoresNoActorOnTheDocumentAndItsReceipt(CancellationToken cancellationToken)
    {
        // Arrange
        Guid folder = await PrepareAsync(cancellationToken);
        var documents = new IndexDocuments(Store, Store);

        // Act
        await documents.UploadAsync(Upload(folder), cancellationToken);

        // Assert
        await Assert.That(await CreatedByAsync("IndexDocuments", cancellationToken)).IsNull();
        await Assert.That(await CreatedByAsync("IndexUploadReceipts", cancellationToken)).IsNull();
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task AdmitDocument_UseCaseWithAnActor_StoresTheActorOnTheDocument(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(cancellationToken);
        var documents = new IndexDocuments(Store, Store, new FixedActor(Actor));
        var command = new AdmitDocumentCommand(new(s_workspace, Index), Document, Folder, "Evidence.md", null, null, s_content);

        // Act
        await documents.AdmitDocumentAsync(command, cancellationToken);

        // Assert
        await Assert.That(await CreatedByAsync("IndexDocuments", cancellationToken)).IsEqualTo(Actor);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task AddDocument_RequestThatNamesItsAsker_StoresTheAskerOnTheDocumentAndItsUpload(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(cancellationToken);
        var document = AdmittedDocument.Create(s_request, new(s_workspace, Index), Folder, "Evidence.md", "An exact passage.", null, null,
            new DocumentId(Document));
        var entry = new RequestEntry(s_request, AddDocumentRequest.TypeName, 1, "fingerprint", "epic://index",
            new(RequestDoor.ModelTool, Actor), Confirmed: false);

        // Act
        Store.AddDocument(document, new(entry, RequestBudget.None), cancellationToken);

        // Assert
        await Assert.That(await CreatedByAsync("IndexDocuments", cancellationToken)).IsEqualTo(Actor);
        await Assert.That(await CreatedByAsync("IndexUploadReceipts", cancellationToken)).IsEqualTo(Actor);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SaveDossier_UseCaseWithAnActor_StoresTheActorOnTheRevision(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(cancellationToken);
        var dossiers = new IndexDossiers(Store, Store, actor: new FixedActor(Actor));

        // Act
        await dossiers.SaveDossierAsync(s_workspace, Index, Draft(), cancellationToken);

        // Assert
        await Assert.That(await CreatedByAsync("IndexDossierRevisions", cancellationToken)).IsEqualTo(Actor);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SaveDossier_UseCaseWithoutAnActor_StoresNoActorOnTheRevision(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(cancellationToken);
        var dossiers = new IndexDossiers(Store, Store);

        // Act
        await dossiers.SaveDossierAsync(s_workspace, Index, Draft(), cancellationToken);

        // Assert
        await Assert.That(await CreatedByAsync("IndexDossierRevisions", cancellationToken)).IsNull();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task UploadDossierSource_UseCaseWithAnActor_StoresTheActorOnTheDocumentAndOnlyOnTheNewRevision(
        CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(cancellationToken);
        await new IndexDossiers(Store, Store).SaveDossierAsync(s_workspace, Index, Draft(), cancellationToken);
        var dossiers = new IndexDossiers(Store, Store, actor: new FixedActor(Actor));

        // Act
        await dossiers.UploadDossierSourceAsync(s_workspace, Index, s_dossier, s_sourceRevision, null, "Evidence.md", s_content, null, null,
            null, cancellationToken);

        // Assert
        await Assert.That(await CreatedByAsync("IndexDocuments", cancellationToken)).IsEqualTo(Actor);
        await Assert.That(await StoredAsync($"SELECT CreatedBy AS Value FROM IndexDossierRevisions WHERE lower(PublicId) = '{s_sourceRevision:D}'",
            cancellationToken)).IsEqualTo(Actor);
        await Assert.That(await StoredAsync($"SELECT CreatedBy AS Value FROM IndexDossierRevisions WHERE lower(PublicId) = '{s_revision:D}'",
            cancellationToken)).IsNull();
    }

    /// <summary>
    /// A database as the build before the actor columns left it keeps its documents, receipts and revisions when it is
    /// prepared, and they name no actor.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("index-upload")]
    public async Task Prepare_DatabaseFromBeforeTheActorColumns_KeepsItsRowsWithNoActor(CancellationToken cancellationToken)
    {
        // Arrange: an upload and a dossier are stored, and the database goes back to the migration before the columns.
        Guid folder = await PrepareAsync(cancellationToken);
        UploadResult uploaded = await new IndexDocuments(Store, Store).UploadAsync(Upload(folder), cancellationToken);
        await new IndexDossiers(Store, Store).SaveDossierAsync(s_workspace, Index, Draft(), cancellationToken);
        await using (EpicDbContext db = EpicDbContextFactory.Create(Database))
        {
            string[] migrations = [.. db.Database.GetMigrations()];
            int own = Array.FindIndex(migrations, id => id.EndsWith(Migration, StringComparison.Ordinal));
            await db.GetService<IMigrator>().MigrateAsync(migrations[own - 1], cancellationToken);
        }

        // Act
        await EpicDatabaseMigrator.ApplyAsync(Database, cancellationToken);

        // Assert
        await Assert.That(await StoredAsync("SELECT DocumentId AS Value FROM IndexDocuments", cancellationToken))
            .IsEqualTo(uploaded.Receipt.DocumentId);
        await Assert.That(await StoredAsync("SELECT lower(RequestId) AS Value FROM IndexUploadReceipts", cancellationToken))
            .IsEqualTo(s_upload.ToString("D"));
        await Assert.That(await StoredAsync("SELECT lower(PublicId) AS Value FROM IndexDossierRevisions", cancellationToken))
            .IsEqualTo(s_revision.ToString("D"));
        await Assert.That(await CreatedByAsync("IndexDocuments", cancellationToken)).IsNull();
        await Assert.That(await CreatedByAsync("IndexUploadReceipts", cancellationToken)).IsNull();
        await Assert.That(await CreatedByAsync("IndexDossierRevisions", cancellationToken)).IsNull();
    }

    // The workspace, its index and the folder for uploads. Returns the identity of the folder.
    private async Task<Guid> PrepareAsync(CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await using (EpicDbContext db = EpicDbContextFactory.Create(Database))
        {
            db.InsertWorkspace(s_workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "formats", "Formats");
        }

        await Store.CreateIndexAsync(new KnowledgeIndex(s_workspace, Index, "Research", ""), cancellationToken);
        return (await Store.CreateFolderAsync(s_workspace, Index, Folder, cancellationToken)).Id;
    }

    private static UploadCommand Upload(Guid folder) => new(s_upload, new(s_workspace, Index), folder, "Evidence.md", s_content, null, null);

    // One page that embeds one statement with one source that cites no upload.
    private static DossierDraft Draft()
    {
        var statement = new DossierStatementDraft(s_statement, s_statementRevision, "Claim",
            [new("Web page", "https://example.test/page", "A passage.", new DateTimeOffset(2026, 1, 4, 0, 0, 0, TimeSpan.Zero))]);
        return new(s_dossier, s_revision, null, "Dossier", "Description", "Summary",
            new(s_page, "Main", "Main body", [new(statement.RevisionId, 4)]), [], [], [statement]);
    }

    // The account kept on the one row of a table.
    private Task<string?> CreatedByAsync(string table, CancellationToken cancellationToken) =>
        StoredAsync($"SELECT CreatedBy AS Value FROM {table}", cancellationToken);

    private async Task<string?> StoredAsync(string query, CancellationToken cancellationToken)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(Database);
        return await db.Database.SqlQueryRaw<string?>(query).SingleAsync(cancellationToken);
    }

    /// <summary>
    /// Names one fixed account, or none, as the host would.
    /// </summary>
    private sealed class FixedActor(string? current) : IIndexActor
    {
        /// <inheritdoc />
        public string? Current => current;
    }
}
