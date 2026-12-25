using System.Data;
using System.Text;
using Epic.ContractTests.Pairing;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Domain;
using Epic.Index.Pairing;
using Epic.Infra.Sqlite;
using Epic.Modules.Index.Pairing;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;

namespace Epic.ContractTests;

[Property("Requirement", "module-data-sql")]
public sealed class IndexQueryTests : IDisposable
{
    private static readonly DateTimeOffset s_savedAt = new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);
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
        await store.CreateIndexAsync(new KnowledgeIndex(workspace, "research", "Research", ""), CancellationToken.None);
        DossierStatementDraft[] statements = Enumerable.Range(0, count).Select(number => new DossierStatementDraft(Guid.NewGuid(), Guid.NewGuid(), "Claim " + number, [])).ToArray();
        DossierLinkDraft[] links = statements.Select((statement, number) => new DossierLinkDraft(new(Guid.NewGuid(), "Page " + number, "", [new(statement.RevisionId, 0)]))).ToArray();
        var draft = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "Description", "Summary",
            new(Guid.NewGuid(), "Main", "Main body"), links, [], statements);
        await new IndexDossiers(store, store).SaveDossierAsync(workspace, "research", draft, CancellationToken.None);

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

    /// <summary>
    /// A save holds the write of its workspace while it looks up its pages, so the number of queries is the same for few
    /// and for many. The save restores half of the pages from history, keeps the rest, and gives the two pages that
    /// swapped their texts a new revision.
    /// </summary>
    /// <param name="count">The number of subpages, at least four and even.</param>
    [Test]
    [EpicRequirement("index-dossier-revisions")]
    [Arguments(4)]
    [Arguments(60)]
    public async Task SaveDossier_LooksUpItsPagesInQueriesThatDoNotGrowWithThem(int count)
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
        var dossiers = new IndexDossiers(store, store);
        await store.CreateIndexAsync(new KnowledgeIndex(workspace, "research", "Research", ""), CancellationToken.None);
        DossierLinkDraft[] links = [.. Enumerable.Range(0, count).Select(static number =>
            new DossierLinkDraft(new(Guid.NewGuid(), "Page", $"Text {number}")))];
        var first = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "Description", "Summary",
            new(Guid.NewGuid(), "Main", "Main body"), links, [], []);
        await dossiers.SaveDossierAsync(workspace, "research", first, CancellationToken.None);
        Dictionary<Guid, Guid> original = await PinsAsync();
        DossierDraft second = first with
        {
            RevisionId = Guid.NewGuid(),
            ExpectedRevisionId = first.RevisionId,
            Subpages = [.. links.Select((link, number) => number < count / 2 ? link with { Page = link.Page with { Markdown = "Changed" } } : link)]
        };
        await dossiers.SaveDossierAsync(workspace, "research", second, CancellationToken.None);
        DossierLinkDraft[] swapped = [.. links];
        swapped[^1] = links[^1] with { Page = links[^1].Page with { Markdown = links[^2].Page.Markdown } };
        swapped[^2] = links[^2] with { Page = links[^2].Page with { Markdown = links[^1].Page.Markdown } };
        DossierDraft third = first with { RevisionId = Guid.NewGuid(), ExpectedRevisionId = second.RevisionId, Subpages = swapped };
        using var commands = new SqliteQueryPlan.Commands(path);

        // Act
        await dossiers.SaveDossierAsync(workspace, "research", third, CancellationToken.None);

        // Assert
        // The owners, the rows with the texts, the pinned bodies, the bodies from history, and their order.
        await Assert.That(commands.Executed.Count(static command => command.Sql.TrimStart().StartsWith("SELECT", StringComparison.Ordinal)
            && command.Sql.Contains("\"IndexRecording", StringComparison.Ordinal))).IsEqualTo(5);
        Dictionary<Guid, Guid> saved = await PinsAsync();
        Guid[] renewed = [.. saved.Where(pin => original[pin.Key] != pin.Value).Select(static pin => pin.Key)];
        await Assert.That(renewed).IsEquivalentTo(new[] { links[^1].Page.Id, links[^2].Page.Id });

        async Task<Dictionary<Guid, Guid>> PinsAsync()
        {
            DossierOutline outline = await store.ReadDossierAsync(workspace, "research", first.DossierId, null, CancellationToken.None);
            return outline.Subpages.Append(new(outline.MainPage.Id, outline.MainPage.RevisionId, "", "", null))
                .ToDictionary(static link => link.PageId, static link => link.RevisionId);
        }
    }

    /// <summary>
    /// The storage keeps the sources of each revision in filename order and finds them through the revision.
    /// </summary>
    [Test]
    [Arguments(null, 26, new[] { "3 [First.md, Second.md]", "2 [Second.md]", "1 []" }, 1)]
    [Arguments(null, 1, new[] { "3 [First.md, Second.md]" }, 1)]
    [Arguments(3, 1, new[] { "2 [Second.md]" }, 1)]
    [Arguments(2, 26, new[] { "1 []" }, 1)]
    [Arguments(1, 26, new string[0], 0)]
    public async Task ReadDossierActivity_ListsTheSourcesOfEachRevisionAndSearchesThemByRevision(int? beforeSequence, int limit, string[] expected, int sourceReads)
    {
        // Arrange
        (string path, IndexTestStore store, Guid workspace, Guid subject) = await ArrangeActivityAsync();
        using var commands = new SqliteQueryPlan.Commands(path);

        // Act
        DossierActivitySnapshot[] activity = await store.ReadDossierActivityAsync(workspace, "research", subject, beforeSequence, limit, CancellationToken.None);

        // Assert
        await Assert.That(activity.Select(revision => $"{revision.Sequence} [{string.Join(", ", revision.Sources.Select(source => source.FileName))}]"))
            .IsEquivalentTo(expected, CollectionOrdering.Matching);
        // Entering through the revision keeps the cost with the revisions shown, not with every source of the index.
        await Assert.That(commands.Executed.Where(command => command.Sql.Contains("\"IndexDossierSources\"", StringComparison.Ordinal))
            .Select(command => SqliteQueryPlan.Plan(path, command).Any(step => step.Contains("IndexDossierSources", StringComparison.Ordinal) && step.Contains("RevisionId=?", StringComparison.Ordinal))))
            .IsEquivalentTo(Enumerable.Repeat(true, sourceReads), CollectionOrdering.Matching);
    }

    /// <summary>
    /// The local adapter must use the batch lookup when comparing an index, even with a host that only
    /// supports individual revision reads. Both host heads are older revisions of their local dossiers.
    /// </summary>
    [Test]
    public async Task Compare_DifferingHeadsUseOneLocalMembershipQuery(CancellationToken cancellationToken)
    {
        // Arrange
        (string path, IndexTestStore store, Guid workspace, _) = await ArrangeActivityAsync();
        var index = new IndexDestination(workspace, "research");
        var local = new IndexTestApplication(store);
        var host = new InMemoryPlace();
        host.HasWorkspace(workspace);
        host.HasIndex(index);
        foreach (DossierEntry head in await local.Dossiers.ListDossiersAsync(workspace, index.ShortKey, cancellationToken))
        {
            DossierActivitySnapshot[] history = await store.ReadDossierActivityAsync(workspace, index.ShortKey, head.Id, null, 3, cancellationToken);
            host.HasRevision(index, PairedPlaces.Draft(head.Id, history[^1].RevisionId, null));
        }

        var pairing = new IndexPairing(new StoragePlace(new(local.Catalogs, local.Documents, local.Dossiers, Offer: null)), host);
        using var commands = new SqliteQueryPlan.Commands(path);

        // Act
        IndexComparison comparison = await pairing.CompareAsync(index, null, cancellationToken);

        // Assert
        await Assert.That(comparison.Things.Where(thing => thing.Kind == PairedKind.Dossier).Select(thing => thing.State))
            .IsEquivalentTo([PairedState.LocalAhead, PairedState.LocalAhead]);
        // One query lists the heads. The second checks membership for both host revisions.
        await Assert.That(commands.Executed.Count(command => command.Sql.Contains("IndexDossierRevisions", StringComparison.Ordinal))).IsEqualTo(2);
        await Assert.That(commands.Executed.Any(command => command.Sql.Contains("Markdown", StringComparison.Ordinal))).IsFalse();
    }

    /// <summary>
    /// Comparing heads must not materialize page bodies or confuse a revision of another dossier with a match.
    /// </summary>
    [Test]
    [Arguments(1, 1)]
    [Arguments(100, 1)]
    [Arguments(501, 2)]
    public async Task Retained_RevisionsAreScopedAndReadInBatches(int count, int batches, CancellationToken cancellationToken)
    {
        (string path, IndexTestStore store, Guid workspace, Guid subject) = await ArrangeActivityAsync();
        var dossiers = new IndexDossiers(store, store);
        DossierActivitySnapshot[] history = await store.ReadDossierActivityAsync(workspace, "research", subject, null, 3, cancellationToken);
        var saved = new DossierVersion(subject, history[^1].RevisionId);
        DossierVersion[] versions = [saved, new(Guid.NewGuid(), saved.RevisionId),
            .. Enumerable.Range(1, count - 1).Select(_ => new DossierVersion(subject, Guid.NewGuid()))];
        using var commands = new SqliteQueryPlan.Commands(path);

        IReadOnlySet<DossierVersion> retained = await dossiers.RetainedAsync(new(workspace, "research"), versions, cancellationToken);

        await Assert.That(retained).IsEquivalentTo([saved]);
        await Assert.That(commands.Executed.Count(command => command.Sql.Contains("IndexDossierRevisions", StringComparison.Ordinal))).IsEqualTo(batches);
        await Assert.That(commands.Executed.Any(command => command.Sql.Contains("Markdown", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    [Arguments(null, new[] { 3, 2, 1 }, 5)]
    [Arguments(3, new[] { 2, 1 }, 5)]
    [Arguments(1, new int[0], 2)]
    public async Task ReadDossierActivity_ThroughTheUseCase_TakesOneRoundTripForEachPartOfTheRead(int? beforeSequence, int[] expectedSequences, int expectedCommands)
    {
        // Arrange
        (string path, IndexTestStore store, Guid workspace, Guid subject) = await ArrangeActivityAsync();
        var dossiers = new IndexDossiers(store, store);
        using var commands = new SqliteQueryPlan.Commands(path);

        // Act
        DossierActivityResult activity = await dossiers.ReadDossierActivityAsync(workspace, "research", subject, beforeSequence, CancellationToken.None);

        // Assert
        await Assert.That(activity.Revisions.Select(revision => revision.Sequence)).IsEquivalentTo(expectedSequences, CollectionOrdering.Matching);
        // One round trip each for the workspace, the newest revision, the window, the page links and the sources; an
        // empty window needs only the first two.
        await Assert.That(commands.Executed.Count).IsEqualTo(expectedCommands);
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
        await store.CreateIndexAsync(new KnowledgeIndex(workspace, "research", "Research", ""), CancellationToken.None);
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
        await new IndexDossiers(store, store).SaveDossierAsync(workspace, "research", draft, CancellationToken.None);

        // Act
        DossierRead read = await new IndexDossiers(store, store).ReadDossierAsync(workspace, "research", draft.DossierId, null, CancellationToken.None);

        // Assert
        await Assert.That(read.Subpages.Select(link => link.Title)).IsEquivalentTo(new[] { "Written", "Empty", "Blank", "Claim only" }, CollectionOrdering.Matching);
        await Assert.That(read.Subpages.Select(link => link.HasContent)).IsEquivalentTo(new[] { true, false, false, true }, CollectionOrdering.Matching);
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

    // A dossier with three revisions, whose sources sort one way by identity and the other way by filename, beside another dossier with a source.
    private async Task<(string Path, IndexTestStore Store, Guid Workspace, Guid Subject)> ArrangeActivityAsync()
    {
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var workspace = Guid.NewGuid();
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertWorkspace(workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "activity", "Activity");
        }
        IndexTestStore store = Sut;
        await store.CreateIndexAsync(new KnowledgeIndex(workspace, "research", "Research", ""), CancellationToken.None);
        Guid folder = (await store.CreateFolderAsync(workspace, "research", "Sources", CancellationToken.None)).Id;
        var dossiers = new IndexDossiers(store, store);
        DossierDraft subject = WithoutSources();
        DossierDraft other = WithoutSources();
        await dossiers.SaveDossierAsync(workspace, "research", subject, CancellationToken.None);
        await dossiers.SaveDossierAsync(workspace, "research", other, CancellationToken.None);
        // The identities sort the other way round than the filenames, so the order below is the filename order.
        await AttachAsync(store, workspace, folder, subject.DossierId, "bcdefghj", "Second.md");
        await AttachAsync(store, workspace, folder, subject.DossierId, "cdefghjk", "First.md");
        await AttachAsync(store, workspace, folder, other.DossierId, "defghjkm", "Other.md");
        return (path, store, workspace, subject.DossierId);
    }

    // Attaches a source under a chosen identity, as a source upload does. An upload through the use case gets a new identity every time.
    private static Task<bool> AttachAsync(IndexTestStore store, Guid workspace, Guid folder, Guid dossierId, string documentId, string fileName)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(fileName);
        var document = MarkdownDocument.Create(new DocumentId(documentId), fileName, bytes.Length);
        return store.WriteAsync(new(workspace), "The source of the fixture could not be confirmed.", async session =>
        {
            ISavedDossier head = await session.Dossiers.FindAsync("research", dossierId, null, CancellationToken.None)
                ?? throw new InvalidOperationException("The query fixture has no dossier to attach its source to.");
            session.Documents.Add("research", folder, document, IndexRequestFingerprint.Digest(bytes), bytes);
            await session.Dossiers.AddSuccessorAsync("research", head, new(Guid.NewGuid(), head.ExecutiveSummary, "fixture-" + documentId,
                s_savedAt, documentId), CancellationToken.None);
            return new IndexWrite<bool>(true, HasWrite: true);
        }, CancellationToken.None);
    }
}
