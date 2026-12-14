using Epic.Index;
using Epic.Testing;

namespace Epic.ContractTests.IndexPagedReads;

/// <summary>
/// Pins how the SQLite storage pages the documents of an index: by identity, behind a key, bounded, and only in that index.
/// </summary>
public sealed class DocumentPagedReadTests
{
    [Test]
    [EpicRequirement("index-upload")]
    public async Task ListAsync_FromTheStart_ListsTheFirstDocumentsInIdentityOrder()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexDocument> documents = await ListAsync(arranged, null, 2);

        // Assert
        await Assert.That(documents).IsEquivalentTo(PagedReadArrangement.Documents[..2], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task ListAsync_BehindAKey_ListsTheNextDocumentAndNoneBefore()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexDocument> documents = await ListAsync(arranged, PagedReadArrangement.DocumentA, 1);

        // Assert
        await Assert.That(documents).IsEquivalentTo(PagedReadArrangement.Documents[1..2], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task ListAsync_BehindTheLastKey_ListsNothing()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexDocument> documents = await ListAsync(arranged, PagedReadArrangement.DocumentC, 2);

        // Assert
        await Assert.That(documents).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task ListAsync_CountLargerThanTheRest_ListsTheRest()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexDocument> documents = await ListAsync(arranged, PagedReadArrangement.DocumentA, 10);

        // Assert
        await Assert.That(documents).IsEquivalentTo(PagedReadArrangement.Documents[1..], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task ListAsync_KeyThatNoDocumentHas_StartsBehindWhereItWouldBe()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexDocument> documents = await ListAsync(arranged, "a9000000", 10);

        // Assert
        await Assert.That(documents).IsEquivalentTo(PagedReadArrangement.Documents[1..], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task ListAsync_DocumentsOfAnotherIndexAndOfAnotherWorkspace_ListsOnlyTheDocumentsOfTheIndex()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexDocument> documents = await ListAsync(arranged, null, 10);

        // Assert
        await Assert.That(documents).IsEquivalentTo(PagedReadArrangement.Documents, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task ListAsync_CountZero_ThrowsArgumentOutOfRange()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act and assert
        Func<Task> act = () => ListAsync(arranged, null, 0);
        await Assert.That(act).ThrowsExactly<ArgumentOutOfRangeException>();
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task ListAsync_OnSqlite_SeeksBehindTheKeyInKeyOrderWithALimit()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();
        using var commands = new SqliteQueryPlan.Commands(arranged.Database);
        // A plain > on the key and an order by the key, so the database seeks the page on the key of workspace, index and document.
        const string expected = """
            SELECT "i"."DocumentId", "i"."FolderId", "i"."Title", "i"."Description", "i"."Size", "i"."OriginalFileName"
            FROM "IndexDocuments" AS "i"
            WHERE "i"."WorkspaceId" = @workspace AND "i"."IndexKey" = @shortKey AND "i"."DocumentId" > @after
            ORDER BY "i"."DocumentId"
            LIMIT @p
            """;

        // Act
        await ListAsync(arranged, PagedReadArrangement.DocumentA, 2);

        // Assert
        SqliteQueryPlan.CapturedCommand list = await Assert.That(commands.Executed
            .Where(command => command.Sql.Contains("FROM \"IndexDocuments\"", StringComparison.Ordinal))).HasSingleItem();
        await Assert.That(list!.Sql.ReplaceLineEndings("\n")).IsEqualTo(expected.ReplaceLineEndings("\n"));
    }

    private static Task<IReadOnlyList<IndexDocument>> ListAsync(PagedReadArrangement arranged, string? after, int count) =>
        arranged.ReadAsync(session => session.Documents.ListAsync(PagedReadArrangement.Key, after, count, CancellationToken.None));
}
