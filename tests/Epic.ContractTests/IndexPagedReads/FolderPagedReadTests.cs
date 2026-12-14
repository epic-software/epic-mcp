using Epic.Index;
using Epic.Infra.Sqlite;
using Epic.Testing;
using Microsoft.Data.Sqlite;

namespace Epic.ContractTests.IndexPagedReads;

/// <summary>
/// Pins how the SQLite storage pages the folders of an index: by identity, behind a key, bounded, and only in that index.
/// </summary>
public sealed class FolderPagedReadTests
{
    // An index of the workspace of the arrangement that holds only the folders a test adds to it.
    private const string GuidKey = "guids";

    [Test]
    [EpicRequirement("index-domain")]
    public async Task ListAsync_FromTheStart_ListsTheFirstFoldersInIdentityOrder()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexFolder> folders = await ListAsync(arranged, null, 2);

        // Assert
        await Assert.That(folders).IsEquivalentTo(PagedReadArrangement.Folders[..2], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task ListAsync_BehindAKey_ListsTheNextFolderAndNoneBefore()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexFolder> folders = await ListAsync(arranged, PagedReadArrangement.FolderA, 1);

        // Assert
        await Assert.That(folders).IsEquivalentTo(PagedReadArrangement.Folders[1..2], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task ListAsync_BehindTheLastKey_ListsNothing()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexFolder> folders = await ListAsync(arranged, PagedReadArrangement.FolderC, 2);

        // Assert
        await Assert.That(folders).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task ListAsync_CountLargerThanTheRest_ListsTheRest()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexFolder> folders = await ListAsync(arranged, PagedReadArrangement.FolderA, 10);

        // Assert
        await Assert.That(folders).IsEquivalentTo(PagedReadArrangement.Folders[1..], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task ListAsync_KeyThatNoFolderHas_StartsBehindWhereItWouldBe()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexFolder> folders = await ListAsync(arranged, new Guid("18000000-0000-0000-0000-000000000000"), 10);

        // Assert
        await Assert.That(folders).IsEquivalentTo(PagedReadArrangement.Folders[1..], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task ListAsync_FoldersOfAnotherIndexAndOfAnotherWorkspace_ListsOnlyTheFoldersOfTheIndex()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act
        IReadOnlyList<IndexFolder> folders = await ListAsync(arranged, null, 10);

        // Assert
        await Assert.That(folders).IsEquivalentTo(PagedReadArrangement.Folders, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task ListAsync_CountZero_ThrowsArgumentOutOfRange()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();

        // Act and assert
        Func<Task> act = () => ListAsync(arranged, null, 0);
        await Assert.That(act).ThrowsExactly<ArgumentOutOfRangeException>();
    }

    [Test]
    [EpicRequirement("index-domain")]
    public async Task ListAsync_OnSqlite_SeeksBehindTheKeyInKeyOrderWithALimit()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();
        using var commands = new SqliteQueryPlan.Commands(arranged.Database);
        // A plain > on the key and an order by the key, so the database seeks the page on the key of workspace, index and folder.
        const string expected = """
            SELECT "i"."FolderId", "i"."WorkspaceId", "i"."IndexKey", "i"."Name"
            FROM "IndexFolders" AS "i"
            WHERE "i"."WorkspaceId" = @workspace AND "i"."IndexKey" = @shortKey AND "i"."FolderId" > @last
            ORDER BY "i"."FolderId"
            LIMIT @p
            """;

        // Act
        await ListAsync(arranged, PagedReadArrangement.FolderA, 2);

        // Assert
        SqliteQueryPlan.CapturedCommand list = await Assert.That(commands.Executed
            .Where(command => command.Sql.Contains("FROM \"IndexFolders\"", StringComparison.Ordinal))).HasSingleItem();
        await Assert.That(list!.Sql.ReplaceLineEndings("\n")).IsEqualTo(expected.ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// The identities are compared as the text of their "D" form, as SQLite stores them: neither by the bytes of the
    /// last six, which an order that reads the node first would compare first, nor by the sign of the first field.
    /// </summary>
    [Test]
    [EpicRequirement("index-domain")]
    public async Task ListAsync_PagesOfOneOverIdentitiesThatDifferInTheLastSixBytesOrAcrossTheHighBit_ListsEachFolderOnceInTextOrder()
    {
        // Arrange
        using PagedReadArrangement arranged = await PagedReadArrangement.CreateAsync();
        IndexFolder[] expected =
        [
            new(new Guid("7fffffff-ffff-ffff-ffff-ffffffffffff"), PagedReadArrangement.Workspace, GuidKey, "Delta"),
            new(new Guid("80000000-0000-0000-0000-000000000000"), PagedReadArrangement.Workspace, GuidKey, "Alpha"),
            new(new Guid("90000000-0000-0000-0000-000000000002"), PagedReadArrangement.Workspace, GuidKey, "Charlie"),
            new(new Guid("90000000-0000-0000-0000-010000000001"), PagedReadArrangement.Workspace, GuidKey, "Bravo"),
        ];
        await new IndexTestApplication(arranged.Store()).Catalogs.CreateIndexAsync(PagedReadArrangement.Workspace, GuidKey, "Guids", "",
            CancellationToken.None);
        await AddFoldersAsync(arranged, expected[3], expected[1], expected[2], expected[0]);

        // Act
        IReadOnlyList<IndexFolder> folders = await ListInPagesOfOneAsync(arranged, GuidKey);

        // Assert
        await Assert.That(folders).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    private static Task<IReadOnlyList<IndexFolder>> ListAsync(PagedReadArrangement arranged, Guid? after, int count) =>
        arranged.ReadAsync(session => session.Folders.ListAsync(PagedReadArrangement.Key, after, count, CancellationToken.None));

    // Reads the folders of an index one page of one at a time until a page is empty, and at most ten pages.
    private static async Task<IReadOnlyList<IndexFolder>> ListInPagesOfOneAsync(PagedReadArrangement arranged, string shortKey)
    {
        var folders = new List<IndexFolder>();
        Guid? after = null;
        for (int page = 0; page < 10; page++)
        {
            IReadOnlyList<IndexFolder> read = await arranged.ReadAsync(session => session.Folders.ListAsync(shortKey, after, 1, CancellationToken.None));
            if (read.Count == 0)
            {
                break;
            }

            folders.AddRange(read);
            after = read[^1].Id;
        }

        return folders;
    }

    // Adds folders in the given order under their fixed identities, by SQL as the arrangement adds its own.
    private static async Task AddFoldersAsync(PagedReadArrangement arranged, params IndexFolder[] folders)
    {
        await using var connection = new SqliteConnection(EpicDatabase.ConnectionString(arranged.Database));
        await connection.OpenAsync();
        foreach (IndexFolder folder in folders)
        {
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO IndexFolders (FolderId, WorkspaceId, IndexKey, Name, NameKey)
                VALUES ($folder, $workspace, $shortKey, $name, $nameKey);
                """;
            command.Parameters.AddWithValue("$folder", folder.Id.ToString("D"));
            command.Parameters.AddWithValue("$workspace", folder.WorkspaceId.ToString("D"));
            command.Parameters.AddWithValue("$shortKey", folder.IndexKey);
            command.Parameters.AddWithValue("$name", folder.Name);
            command.Parameters.AddWithValue("$nameKey", folder.Name.ToUpperInvariant());
            await command.ExecuteNonQueryAsync();
        }
    }
}
