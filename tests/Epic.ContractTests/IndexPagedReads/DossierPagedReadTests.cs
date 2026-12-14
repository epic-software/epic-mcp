using Epic.Index;
using Epic.Testing;

namespace Epic.ContractTests.IndexPagedReads;

/// <summary>
/// Pins how the SQLite storage pages the current revisions of the dossiers of an index: by dossier identity, behind a key,
/// bounded, once per dossier, and only in that index.
/// </summary>
public sealed class DossierPagedReadTests
{
    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task ListHeadsAsync_DossierWithTwoRevisions_ListsItOnceWithItsHead()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<DossierEntry> heads = await ListHeadsAsync(arranged, null, 1);

        // Assert
        await Assert.That(heads).IsEquivalentTo([new DossierEntry(PagedReadArrangement.DossierA, PagedReadArrangement.DossierAHead, "Charlie", "")],
            CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task ListHeadsAsync_FromTheStart_ListsTheFirstDossiersInIdentityOrder()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<DossierEntry> heads = await ListHeadsAsync(arranged, null, 2);

        // Assert
        await Assert.That(heads).IsEquivalentTo(PagedReadArrangement.Heads[..2], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task ListHeadsAsync_BehindAKey_ListsTheNextDossierAndNoneBefore()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<DossierEntry> heads = await ListHeadsAsync(arranged, PagedReadArrangement.DossierA, 1);

        // Assert
        await Assert.That(heads).IsEquivalentTo(PagedReadArrangement.Heads[1..2], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task ListHeadsAsync_BehindTheLastKey_ListsNothing()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<DossierEntry> heads = await ListHeadsAsync(arranged, PagedReadArrangement.DossierC, 2);

        // Assert
        await Assert.That(heads).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task ListHeadsAsync_CountLargerThanTheRest_ListsTheRest()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<DossierEntry> heads = await ListHeadsAsync(arranged, PagedReadArrangement.DossierA, 10);

        // Assert
        await Assert.That(heads).IsEquivalentTo(PagedReadArrangement.Heads[1..], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task ListHeadsAsync_KeyThatNoDossierHas_StartsBehindWhereItWouldBe()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<DossierEntry> heads = await ListHeadsAsync(arranged, new Guid("4a400000-0000-0000-0000-000000000000"), 10);

        // Assert
        await Assert.That(heads).IsEquivalentTo(PagedReadArrangement.Heads[1..], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task ListHeadsAsync_DossiersOfAnotherIndexAndOfAnotherWorkspace_ListsOnlyTheDossiersOfTheIndex()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<DossierEntry> heads = await ListHeadsAsync(arranged, null, 10);

        // Assert
        await Assert.That(heads).IsEquivalentTo(PagedReadArrangement.Heads, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task ListHeadsAsync_CountZero_ThrowsArgumentOutOfRange()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act and assert
        Func<Task> act = () => ListHeadsAsync(arranged, null, 0);
        await Assert.That(act).ThrowsExactly<ArgumentOutOfRangeException>();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task ListHeadsAsync_OnSqlite_SeeksBehindTheKeyInKeyOrderWithALimit()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();
        using var commands = new SqliteQueryPlan.Commands(arranged.Database);
        // The dossiers of the page are limited before their heads are joined, so no revision of another dossier is read.
        const string expected = """
            SELECT "i1"."PublicId", "i0"."PublicId", "i0"."Title", "i0"."Description"
            FROM (
                SELECT "i"."DossierId", "i"."PublicId"
                FROM "IndexDossiers" AS "i"
                WHERE "i"."WorkspaceId" = @workspace AND "i"."IndexKey" = @shortKey AND "i"."PublicId" > @last
                ORDER BY "i"."PublicId"
                LIMIT @p
            ) AS "i1"
            INNER JOIN "IndexDossierRevisions" AS "i0" ON "i1"."DossierId" = "i0"."DossierId"
            WHERE "i0"."Sequence" = (
                SELECT MAX("i2"."Sequence")
                FROM "IndexDossierRevisions" AS "i2"
                WHERE "i2"."DossierId" = "i1"."DossierId")
            ORDER BY "i1"."PublicId"
            """;

        // Act
        await ListHeadsAsync(arranged, PagedReadArrangement.DossierA, 2);

        // Assert
        SqliteQueryPlan.CapturedCommand list = await Assert.That(commands.Executed
            .Where(command => command.Sql.Contains("FROM \"IndexDossiers\"", StringComparison.Ordinal))).HasSingleItem();
        await Assert.That(list!.Sql.ReplaceLineEndings("\n")).IsEqualTo(expected.ReplaceLineEndings("\n"));
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task ListHeadsAsync_OnSqlite_FindsThePageOnOneIndexSearch()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();
        using var commands = new SqliteQueryPlan.Commands(arranged.Database);
        // The workspace, the index and the key are the columns of one index, in that order: the page is one search that
        // reads no dossier of another index and none before the key, in the order of the page, so no step sorts. Each
        // head is then sought on dossier and sequence.
        string[] expected =
        [
            "CO-ROUTINE i1",
            "SEARCH i USING INDEX IX_IndexDossiers_WorkspaceId_IndexKey_PublicId (WorkspaceId=? AND IndexKey=? AND PublicId>?)",
            "SCAN i1",
            "SEARCH i0 USING INDEX IX_IndexDossierRevisions_DossierId_Sequence (DossierId=? AND Sequence=?)",
            "CORRELATED SCALAR SUBQUERY 2",
            "SEARCH i2 USING COVERING INDEX IX_IndexDossierRevisions_DossierId_Sequence (DossierId=?)",
        ];

        // Act
        await ListHeadsAsync(arranged, PagedReadArrangement.DossierA, 2);

        // Assert
        SqliteQueryPlan.CapturedCommand list = await Assert.That(commands.Executed
            .Where(command => command.Sql.Contains("FROM \"IndexDossiers\"", StringComparison.Ordinal))).HasSingleItem();
        await Assert.That(SqliteQueryPlan.Plan(arranged.Database, list!)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    private static Task<IReadOnlyList<DossierEntry>> ListHeadsAsync(PagedReadArrangement arranged, Guid? after, int count) =>
        arranged.ReadAsync(session => session.Dossiers.ListHeadsAsync(PagedReadArrangement.Key, after, count, CancellationToken.None));
}
