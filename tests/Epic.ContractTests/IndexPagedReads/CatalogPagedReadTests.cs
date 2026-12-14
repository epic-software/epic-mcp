using Epic.Index;
using Epic.Index.Lists;
using Epic.Testing;
using Epic.Workspace.Contracts;

namespace Epic.ContractTests.IndexPagedReads;

/// <summary>
/// Pins how the SQLite storage pages the catalog: the indexes by workspace identity and then by key, the workspaces by
/// identity, behind a key, bounded, and only within the workspace limit of the host.
/// </summary>
public sealed class CatalogPagedReadTests
{
    private static readonly IndexEntry s_notes = new(PagedReadArrangement.FirstWorkspace, PagedReadArrangement.NotesKey, "Notes", "");
    private static readonly IndexEntry s_archive = new(PagedReadArrangement.Workspace, PagedReadArrangement.OtherKey, "Zeta", "");
    private static readonly IndexEntry s_research = new(PagedReadArrangement.Workspace, PagedReadArrangement.Key, "Alpha", "");
    private static readonly IndexEntry s_otherResearch = new(PagedReadArrangement.OtherWorkspace, PagedReadArrangement.Key, "Middle", "");
    private static readonly IndexWorkspace s_first = new(PagedReadArrangement.FirstWorkspace, "charlie", "Charlie");
    private static readonly IndexWorkspace s_workspace = new(PagedReadArrangement.Workspace, "alpha", "Alpha");
    private static readonly IndexWorkspace s_other = new(PagedReadArrangement.OtherWorkspace, "bravo", "Bravo");

    [Test]
    [EpicRequirement("index-module")]
    public async Task IndexesAsync_FromTheStart_ListsTheFirstIndexesInKeyOrder()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexEntry> indexes = await arranged.Store().IndexesAsync(null, 2, CancellationToken.None);

        // Assert
        await Assert.That(indexes).IsEquivalentTo([s_notes, s_archive], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task IndexesAsync_BehindAKeyOfTheSameWorkspace_ListsTheNextIndexAndNoneBefore()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexEntry> indexes = await arranged.Store().IndexesAsync(
            new CatalogIndexKey(PagedReadArrangement.Workspace, PagedReadArrangement.OtherKey), 1, CancellationToken.None);

        // Assert
        await Assert.That(indexes).IsEquivalentTo([s_research], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task IndexesAsync_BehindTheLastKeyOfAWorkspace_ListsTheFirstIndexOfTheNextWorkspace()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexEntry> indexes = await arranged.Store().IndexesAsync(
            new CatalogIndexKey(PagedReadArrangement.FirstWorkspace, PagedReadArrangement.NotesKey), 1, CancellationToken.None);

        // Assert
        await Assert.That(indexes).IsEquivalentTo([s_archive], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task IndexesAsync_BehindTheLastKey_ListsNothing()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexEntry> indexes = await arranged.Store().IndexesAsync(
            new CatalogIndexKey(PagedReadArrangement.OtherWorkspace, PagedReadArrangement.Key), 2, CancellationToken.None);

        // Assert
        await Assert.That(indexes).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task IndexesAsync_CountLargerThanTheRest_ListsTheRest()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexEntry> indexes = await arranged.Store().IndexesAsync(
            new CatalogIndexKey(PagedReadArrangement.Workspace, PagedReadArrangement.OtherKey), 10, CancellationToken.None);

        // Assert
        await Assert.That(indexes).IsEquivalentTo([s_research, s_otherResearch], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task IndexesAsync_KeyThatNoIndexHas_StartsBehindWhereItWouldBe()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexEntry> indexes = await arranged.Store().IndexesAsync(
            new CatalogIndexKey(PagedReadArrangement.Workspace, "brief"), 10, CancellationToken.None);

        // Assert
        await Assert.That(indexes).IsEquivalentTo([s_research, s_otherResearch], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task IndexesAsync_HostLimitedToTwoWorkspaces_ListsOnlyTheirIndexes()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();
        IndexTestStore limited = arranged.Store(WorkspaceAccess.Only(PagedReadArrangement.Workspace, PagedReadArrangement.OtherWorkspace));

        // Act
        IReadOnlyList<IndexEntry> indexes = await limited.IndexesAsync(null, 10, CancellationToken.None);

        // Assert
        await Assert.That(indexes).IsEquivalentTo([s_archive, s_research, s_otherResearch], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task IndexesAsync_HostLimitedToTwoWorkspacesCountOne_ListsTheFirstIndexWithinTheLimit()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();
        // The first index in key order, of the first workspace, lies outside the limit: a limit applied after the count
        // would list nothing.
        IndexTestStore limited = arranged.Store(WorkspaceAccess.Only(PagedReadArrangement.Workspace, PagedReadArrangement.OtherWorkspace));

        // Act
        IReadOnlyList<IndexEntry> indexes = await limited.IndexesAsync(null, 1, CancellationToken.None);

        // Assert
        await Assert.That(indexes).IsEquivalentTo([s_archive], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task IndexesAsync_CountZero_ThrowsArgumentOutOfRange()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act and assert
        Func<Task> act = () => arranged.Store().IndexesAsync(null, 0, CancellationToken.None);
        await Assert.That(act).ThrowsExactly<ArgumentOutOfRangeException>();
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task IndexesAsync_OnSqlite_SeeksBehindTheKeyInKeyOrderWithALimit()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();
        using var commands = new SqliteQueryPlan.Commands(arranged.Database);
        // A range on the workspace, the leading column of the key, and an order by the columns of the key, so the database seeks
        // the page on the key of the indexes.
        const string expected = """
            SELECT "i"."WorkspaceId", "i"."IndexKey", "i"."Title", "i"."Description"
            FROM "Indexes" AS "i"
            WHERE "i"."WorkspaceId" >= @lastWorkspace AND ("i"."WorkspaceId" > @lastWorkspace OR "i"."IndexKey" > @lastKey)
            ORDER BY "i"."WorkspaceId", "i"."IndexKey"
            LIMIT @p
            """;

        // Act
        await arranged.Store().IndexesAsync(new CatalogIndexKey(PagedReadArrangement.Workspace, PagedReadArrangement.OtherKey), 2,
            CancellationToken.None);

        // Assert
        SqliteQueryPlan.CapturedCommand list = await Assert.That(commands.Executed
            .Where(command => command.Sql.Contains("FROM \"Indexes\"", StringComparison.Ordinal))).HasSingleItem();
        await Assert.That(list!.Sql.ReplaceLineEndings("\n")).IsEqualTo(expected.ReplaceLineEndings("\n"));
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task IndexesAsync_OnSqliteBehindAKey_SearchesThePrimaryKeyOnARangeOfTheWorkspace()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();
        using var commands = new SqliteQueryPlan.Commands(arranged.Database);
        // The page is one search of the key of the indexes from the workspace of the key on, in the order of the page, so no
        // step sorts. SQLite plans the form of the predicate that compares the workspace twice the same way.
        string[] expected = ["SEARCH i USING INDEX sqlite_autoindex_Indexes_1 (WorkspaceId>?)"];

        // Act
        await arranged.Store().IndexesAsync(new CatalogIndexKey(PagedReadArrangement.Workspace, PagedReadArrangement.OtherKey), 2,
            CancellationToken.None);

        // Assert
        SqliteQueryPlan.CapturedCommand list = await Assert.That(commands.Executed
            .Where(command => command.Sql.Contains("FROM \"Indexes\"", StringComparison.Ordinal))).HasSingleItem();
        await Assert.That(SqliteQueryPlan.Plan(arranged.Database, list!)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task IndexesAsync_OnSqliteBehindAKeyForAHostLimitedToTwoWorkspaces_SearchesThePrimaryKeyOnEachWorkspaceOfTheLimit()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();
        IndexTestStore limited = arranged.Store(WorkspaceAccess.Only(PagedReadArrangement.Workspace, PagedReadArrangement.OtherWorkspace));
        using var commands = new SqliteQueryPlan.Commands(arranged.Database);
        // With a limit, SQLite seeks the key of the indexes on each workspace of the limit, in the order of the page, so no
        // step sorts and no index of a workspace outside the limit is read; the range on the workspace filters what it finds.
        string[] expected = ["SEARCH i USING INDEX sqlite_autoindex_Indexes_1 (WorkspaceId=?)"];

        // Act
        await limited.IndexesAsync(new CatalogIndexKey(PagedReadArrangement.Workspace, PagedReadArrangement.OtherKey), 2,
            CancellationToken.None);

        // Assert
        SqliteQueryPlan.CapturedCommand list = await Assert.That(commands.Executed
            .Where(command => command.Sql.Contains("FROM \"Indexes\"", StringComparison.Ordinal))).HasSingleItem();
        await Assert.That(SqliteQueryPlan.Plan(arranged.Database, list!)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task WorkspacesAsync_FromTheStart_ListsTheFirstWorkspacesInIdentityOrder()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexWorkspace> workspaces = await arranged.Store().WorkspacesAsync(null, 2, CancellationToken.None);

        // Assert
        await Assert.That(workspaces).IsEquivalentTo([s_first, s_workspace], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task WorkspacesAsync_BehindAKey_ListsTheNextWorkspaceAndNoneBefore()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexWorkspace> workspaces = await arranged.Store().WorkspacesAsync(PagedReadArrangement.FirstWorkspace, 1,
            CancellationToken.None);

        // Assert
        await Assert.That(workspaces).IsEquivalentTo([s_workspace], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task WorkspacesAsync_BehindTheLastKey_ListsNothing()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexWorkspace> workspaces = await arranged.Store().WorkspacesAsync(PagedReadArrangement.OtherWorkspace, 2,
            CancellationToken.None);

        // Assert
        await Assert.That(workspaces).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task WorkspacesAsync_CountLargerThanTheRest_ListsTheRest()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexWorkspace> workspaces = await arranged.Store().WorkspacesAsync(PagedReadArrangement.FirstWorkspace, 10,
            CancellationToken.None);

        // Assert
        await Assert.That(workspaces).IsEquivalentTo([s_workspace, s_other], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task WorkspacesAsync_KeyThatNoWorkspaceHas_StartsBehindWhereItWouldBe()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexWorkspace> workspaces = await arranged.Store().WorkspacesAsync(new Guid("81800000-0000-0000-0000-000000000000"), 10,
            CancellationToken.None);

        // Assert
        await Assert.That(workspaces).IsEquivalentTo([s_workspace, s_other], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task WorkspacesAsync_HostLimitedToTwoWorkspaces_ListsOnlyThem()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();
        IndexTestStore limited = arranged.Store(WorkspaceAccess.Only(PagedReadArrangement.FirstWorkspace, PagedReadArrangement.OtherWorkspace));

        // Act
        IReadOnlyList<IndexWorkspace> workspaces = await limited.WorkspacesAsync(null, 10, CancellationToken.None);

        // Assert
        await Assert.That(workspaces).IsEquivalentTo([s_first, s_other], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task WorkspacesAsync_HostLimitedToTwoWorkspacesCountOne_ListsTheFirstWorkspaceWithinTheLimit()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();
        // The first workspace by identity lies outside the limit: a limit applied after the count would list nothing.
        IndexTestStore limited = arranged.Store(WorkspaceAccess.Only(PagedReadArrangement.Workspace, PagedReadArrangement.OtherWorkspace));

        // Act
        IReadOnlyList<IndexWorkspace> workspaces = await limited.WorkspacesAsync(null, 1, CancellationToken.None);

        // Assert
        await Assert.That(workspaces).IsEquivalentTo([s_workspace], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task WorkspacesAsync_HostLimitedToTwoWorkspacesCountOneBehindTheFirstWithinTheLimit_ListsTheNextWorkspaceWithinTheLimit()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();
        // The workspace that follows the first by identity lies outside the limit: a limit applied after the count would
        // list nothing.
        IndexTestStore limited = arranged.Store(WorkspaceAccess.Only(PagedReadArrangement.FirstWorkspace, PagedReadArrangement.OtherWorkspace));

        // Act
        IReadOnlyList<IndexWorkspace> workspaces = await limited.WorkspacesAsync(PagedReadArrangement.FirstWorkspace, 1,
            CancellationToken.None);

        // Assert
        await Assert.That(workspaces).IsEquivalentTo([s_other], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task WorkspacesAsync_CountZero_ThrowsArgumentOutOfRange()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act and assert
        Func<Task> act = () => arranged.Store().WorkspacesAsync(null, 0, CancellationToken.None);
        await Assert.That(act).ThrowsExactly<ArgumentOutOfRangeException>();
    }
}
