using System.Data;
using System.Text;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Domain;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;

namespace Epic.ContractTests;

[Property("Requirement", "module-data-sql")]
public sealed class IndexQueryTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private IndexTestStore Sut => new IndexTestStore(Path.Combine(_directory.Path, "epic.db"), new SqliteWorkspaceCatalogQueryService(Path.Combine(_directory.Path, "epic.db")));

    public void Dispose() => _directory.Dispose();

    [Test]
    [Arguments(1)]
    [Arguments(25)]
    public async Task EditDossier_BatchesPinnedPagesAndStatementsAndUsesTheirIdentityIndexes(int count)
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var workspace = Guid.NewGuid();
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertWorkspace(workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "queries", "Queries");
        }
        IndexTestStore store = Sut;
        store.CreateIndex(new KnowledgeIndex(workspace, "research", "Research", ""), CancellationToken.None);
        DossierStatementDraft[] statements = Enumerable.Range(0, count).Select(number => new DossierStatementDraft(Guid.NewGuid(), Guid.NewGuid(), "Claim " + number, [])).ToArray();
        DossierLinkDraft[] links = statements.Select((statement, number) => new DossierLinkDraft(new(Guid.NewGuid(), "Page " + number, "", [new(statement.RevisionId, 0)]))).ToArray();
        var draft = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "Description", "Summary",
            new(Guid.NewGuid(), "Main", "Main body"), links, [], statements);
        new IndexDossiers(store).SaveDossier(workspace, "research", draft, CancellationToken.None);

        using var commands = new SqliteQueryPlan.Commands(path);

        // Act
        DossierDraft edited = await store.EditDossierAsync(workspace, "research", draft.DossierId, CancellationToken.None);

        // Assert
        await Assert.That(edited.Subpages.Length).IsEqualTo(count);
        await Assert.That(edited.Statements!.Select(statement => statement.RevisionId)).IsEquivalentTo(statements.Select(statement => statement.RevisionId), CollectionOrdering.Matching);
        // One round trip each for the workspace, the revision, the main page, the subpages, the sources and the statements.
        await Assert.That(commands.Executed.Count).IsEqualTo(6);
        await Assert.That(commands.Executed.Where(command => command.Sql.Contains("FROM \"Workspaces\"", StringComparison.Ordinal))).HasSingleItem();
        SqliteQueryPlan.CapturedCommand statementRead = await Assert.That(commands.Executed.Where(command => command.Sql.Contains("FROM \"IndexStatementRevisions\"", StringComparison.Ordinal))).HasSingleItem();
        List<string> plan = SqliteQueryPlan.Plan(path, statementRead);
        await Assert.That(plan).Contains(step => step.Contains("SEARCH", StringComparison.Ordinal) && step.Contains("IndexStatementRevisions", StringComparison.Ordinal));
    }

    [Test]
    [Arguments(null, 26, new[] { 3, 2, 1 })]
    [Arguments(null, 1, new[] { 3 })]
    [Arguments(3, 1, new[] { 2 })]
    [Arguments(2, 26, new[] { 1 })]
    [Arguments(1, 26, new int[0])]
    public async Task ReadDossierActivity_ListsTheSourcesOfEachRevisionAndSearchesThemByRevision(int? beforeSequence, int limit, int[] expectedSequences)
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var workspace = Guid.NewGuid();
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertWorkspace(workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "activity", "Activity");
        }
        IndexTestStore store = Sut;
        store.CreateIndex(new KnowledgeIndex(workspace, "research", "Research", ""), CancellationToken.None);
        var dossiers = new IndexDossiers(store);
        DossierDraft subject = WithoutSources();
        DossierDraft other = WithoutSources();
        dossiers.SaveDossier(workspace, "research", subject, CancellationToken.None);
        dossiers.SaveDossier(workspace, "research", other, CancellationToken.None);
        // The identities sort the other way round than the filenames, so the order below is the filename order.
        Attach(store, workspace, subject.DossierId, "bcdefghj", "Second.md");
        Attach(store, workspace, subject.DossierId, "cdefghjk", "First.md");
        Attach(store, workspace, other.DossierId, "defghjkm", "Other.md");

        using var commands = new SqliteQueryPlan.Commands(path);

        // Act
        DossierActivitySnapshot[] activity = await store.ReadDossierActivityAsync(workspace, "research", subject.DossierId, beforeSequence, limit, CancellationToken.None);

        // Assert
        await Assert.That(activity.Select(revision => revision.Sequence)).IsEquivalentTo(expectedSequences, CollectionOrdering.Matching);
        string[][] expectedSources = [[], ["Second.md"], ["First.md", "Second.md"]];
        foreach (DossierActivitySnapshot revision in activity)
        {
            await Assert.That(revision.Sources.Select(source => source.FileName)).IsEquivalentTo(expectedSources[revision.Sequence - 1], CollectionOrdering.Matching);
        }
        if (expectedSequences.Length == 0)
        {
            await Assert.That(commands.Executed.Count).IsEqualTo(2);
            return;
        }
        // One round trip each for the workspace, the newest revision, the window, the page links and the sources.
        await Assert.That(commands.Executed.Count).IsEqualTo(5);
        SqliteQueryPlan.CapturedCommand sourceRead = await Assert.That(commands.Executed.Where(command => command.Sql.Contains("\"IndexDossierSources\"", StringComparison.Ordinal))).HasSingleItem();
        // Entering through the revision keeps the cost with the revisions shown, not with every source of the index.
        await Assert.That(SqliteQueryPlan.Plan(path, sourceRead)).Contains(step => step.Contains("IndexDossierSources", StringComparison.Ordinal) && step.Contains("RevisionId=?", StringComparison.Ordinal));
    }

    [Test]
    public async Task ReadDossier_FlagsSubpagesWithContentAndTreatsWhitespaceAsEmpty()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var workspace = Guid.NewGuid();
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertWorkspace(workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "outline", "Outline");
        }
        IndexTestStore store = Sut;
        store.CreateIndex(new KnowledgeIndex(workspace, "research", "Research", ""), CancellationToken.None);
        var claim = new DossierStatementDraft(Guid.NewGuid(), Guid.NewGuid(), "Claim", []);
        DossierLinkDraft[] links =
        [
            new(new(Guid.NewGuid(), "Written", "Body")),
            new(new(Guid.NewGuid(), "Empty", "")),
            new(new(Guid.NewGuid(), "Blank", " \t\r\n")),
            new(new(Guid.NewGuid(), "Claim only", "", [new(claim.RevisionId, 0)]))
        ];
        var draft = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "Description", "Summary",
            new(Guid.NewGuid(), "Main", "Main body"), links, [], [claim]);
        new IndexDossiers(store).SaveDossier(workspace, "research", draft, CancellationToken.None);

        // Act
        DossierOutline outline = await store.ReadDossierAsync(workspace, "research", draft.DossierId, null, CancellationToken.None);

        // Assert
        await Assert.That(outline.Subpages.Select(link => link.Title)).IsEquivalentTo(new[] { "Written", "Empty", "Blank", "Claim only" }, CollectionOrdering.Matching);
        await Assert.That(outline.Subpages.Select(link => link.HasContent)).IsEquivalentTo(new[] { true, false, false, true }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Catalog_OpenCallerTransaction_PreservesCallerConnectionAndTransaction()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        using var connection = new SqliteConnection(EpicDatabase.ConnectionString(path));
        connection.Open();
        using SqliteTransaction transaction = connection.BeginTransaction(deferred: false);
        IndexTestStore store = Sut;

        // Act
        IReadOnlyList<IndexEntry> actual = (await store.CatalogAsync(CancellationToken.None)).Indexes;

        // Assert
        await Assert.That(actual).IsEmpty();

        await Assert.That(connection.State).IsEqualTo(ConnectionState.Open);
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1";
        await Assert.That(command.ExecuteScalar()).IsEqualTo(1L);
        transaction.Rollback();
    }

    private static DossierDraft WithoutSources() => new(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "Description", "Summary",
        new(Guid.NewGuid(), "Main", "Main body"), [], [], []);

    private static void Attach(IndexTestStore store, Guid workspace, Guid dossierId, string documentId, string fileName)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(fileName);
        var document = MarkdownDocument.Create(new DocumentId(documentId), fileName, bytes.Length, null, null);
        if (store.UploadDossierSource(workspace, "research", dossierId, Guid.NewGuid(), null, document, bytes, null, CancellationToken.None)
            is not UploadStoreResult<DossierEntry>.Committed)
        {
            throw new InvalidOperationException("The query fixture could not attach its draft source.");
        }
    }
}
