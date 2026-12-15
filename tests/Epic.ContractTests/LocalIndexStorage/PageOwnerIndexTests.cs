using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.ContractTests.LocalIndexStorage;

/// <summary>
/// Holds the local SQL storage to keeping each page in one dossier of a workspace, also for a write that claims a page
/// without the rule of the application.
/// </summary>
/// <remarks>
/// A dossier claims a page through the storage port: the write adds the dossier with the page as a new page, which is
/// what the application does only after it found no other owner. The rows are read back with SQL.
/// </remarks>
[Property("Requirement", "module-data-sql")]
public sealed class PageOwnerIndexTests : IDisposable
{
    private const string Index = "research";
    private const string Migration = "_KeepEachPageInOneDossier";

    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000aa");
    private static readonly Guid s_otherWorkspace = new("40000000-0000-0000-0000-0000000000bb");
    private static readonly Guid s_dossier = new("60000000-0000-0000-0000-000000000001");
    private static readonly Guid s_revision = new("60000000-0000-0000-0000-000000000002");
    private static readonly Guid s_otherDossier = new("60000000-0000-0000-0000-000000000003");
    private static readonly Guid s_otherRevision = new("60000000-0000-0000-0000-000000000004");
    private static readonly Guid s_page = new("60000000-0000-0000-0000-000000000005");
    private static readonly Guid s_otherPage = new("60000000-0000-0000-0000-000000000006");
    private static readonly DateTimeOffset s_savedAt = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);

    private readonly TemporaryDirectory _directory = new();
    private string Database => Path.Combine(_directory.Path, "epic.db");
    private IndexTestStore Sut => new(Database, new SqliteWorkspaceCatalogQueryService(Database));

    public void Dispose() => _directory.Dispose();

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task Claim_PageOfAnotherDossierOfTheWorkspace_IsRefusedAsTheRuleAndKeepsOnePageRow(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(cancellationToken);
        await ClaimAsync(s_workspace, s_dossier, s_revision, s_page, cancellationToken);

        // Act
        Func<Task> act = () => ClaimAsync(s_workspace, s_otherDossier, s_otherRevision, s_page, cancellationToken);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Message).IsEqualTo("Choose pages in this dossier.");
        await Assert.That(await PageRowsAsync(cancellationToken)).IsEquivalentTo(
            ["60000000-0000-0000-0000-000000000005 60000000-0000-0000-0000-000000000001 40000000-0000-0000-0000-0000000000aa"],
            CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task Claim_PageOfADossierOfAnotherWorkspace_KeepsThePageInBothWorkspaces(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(cancellationToken);
        await ClaimAsync(s_workspace, s_dossier, s_revision, s_page, cancellationToken);

        // Act
        await ClaimAsync(s_otherWorkspace, s_otherDossier, s_otherRevision, s_page, cancellationToken);

        // Assert
        await Assert.That(await PageRowsAsync(cancellationToken)).IsEquivalentTo(
        [
            "60000000-0000-0000-0000-000000000005 60000000-0000-0000-0000-000000000001 40000000-0000-0000-0000-0000000000aa",
            "60000000-0000-0000-0000-000000000005 60000000-0000-0000-0000-000000000003 40000000-0000-0000-0000-0000000000bb",
        ], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Another unique index of the dossiers keeps its answer: a revision ID that the workspace already uses is a storage
    /// failure, and not the rule of the pages.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task Claim_RevisionIdThatTheWorkspaceUses_IsAStorageFailure(CancellationToken cancellationToken)
    {
        // Arrange
        await PrepareAsync(cancellationToken);
        await ClaimAsync(s_workspace, s_dossier, s_revision, s_page, cancellationToken);

        // Act
        Func<Task> act = () => ClaimAsync(s_workspace, s_otherDossier, s_revision, s_otherPage, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    /// <summary>
    /// A database as the build before the workspace of a page left it gives each retained page the workspace of its
    /// dossier when it is prepared.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task Prepare_DatabaseFromBeforeTheWorkspaceOfAPage_GivesEachPageTheWorkspaceOfItsDossier(CancellationToken cancellationToken)
    {
        // Arrange: a dossier in each workspace holds the same page, and the database goes back to the migration before the column.
        await PrepareAsync(cancellationToken);
        await ClaimAsync(s_workspace, s_dossier, s_revision, s_page, cancellationToken);
        await ClaimAsync(s_otherWorkspace, s_otherDossier, s_otherRevision, s_page, cancellationToken);
        await using (EpicDbContext db = EpicDbContextFactory.Create(Database))
        {
            string[] migrations = [.. db.Database.GetMigrations()];
            int own = Array.FindIndex(migrations, id => id.EndsWith(Migration, StringComparison.Ordinal));
            await db.GetService<IMigrator>().MigrateAsync(migrations[own - 1], cancellationToken);
        }

        // Act
        await EpicDatabaseMigrator.ApplyAsync(Database, cancellationToken);

        // Assert
        await Assert.That(await PageRowsAsync(cancellationToken)).IsEquivalentTo(
        [
            "60000000-0000-0000-0000-000000000005 60000000-0000-0000-0000-000000000001 40000000-0000-0000-0000-0000000000aa",
            "60000000-0000-0000-0000-000000000005 60000000-0000-0000-0000-000000000003 40000000-0000-0000-0000-0000000000bb",
        ], CollectionOrdering.Matching);
    }

    // Two workspaces, each with the index of the test.
    private async Task PrepareAsync(CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await using (EpicDbContext db = EpicDbContextFactory.Create(Database))
        {
            db.InsertWorkspace(s_workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "formats", "Formats");
            db.InsertWorkspace(s_otherWorkspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "other", "Other");
        }

        await Sut.CreateIndexAsync(new KnowledgeIndex(s_workspace, Index, "Research", ""), cancellationToken);
        await Sut.CreateIndexAsync(new KnowledgeIndex(s_otherWorkspace, Index, "Research", ""), cancellationToken);
    }

    // Adds a new dossier whose main page is the given page, pinned as a page that no dossier has yet.
    private Task<bool> ClaimAsync(Guid workspace, Guid dossierId, Guid revisionId, Guid pageId, CancellationToken cancellationToken)
    {
        var page = new DossierPage(pageId, "Main", "Main body");
        DossierRevision revision = Dossier.Create(dossierId, "Dossier", "", "Summary").Compose(revisionId, null, page, [], [], [], s_savedAt);
        var plan = new DossierRevisionPlan(revision, null, "request", [], new DossierPagePin(page, IsNewPage: true, RetainedRevisionId: null), []);
        return Sut.WriteAsync(new IndexScope(workspace), "The claim of the page is unconfirmed.", session =>
        {
            session.Dossiers.Add(Index, plan);
            return Task.FromResult(new IndexWrite<bool>(true, HasWrite: true));
        }, cancellationToken);
    }

    // Each page row as its page, the public ID of its dossier and its workspace, in the order of the dossiers.
    private async Task<List<string>> PageRowsAsync(CancellationToken cancellationToken)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(Database);
        return await db.Database.SqlQueryRaw<string>("""
                SELECT lower(page.RecordingId) || ' ' || lower(dossier.PublicId) || ' ' || lower(page.WorkspaceId) AS Value
                FROM IndexRecordings AS page JOIN IndexDossiers AS dossier ON dossier.DossierId = page.DossierId
                ORDER BY dossier.PublicId
                """)
            .ToListAsync(cancellationToken);
    }
}
