using System.Text.Json;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Modules.Index.Paging;
using Epic.Testing;

namespace Epic.UnitTests.IndexPaging;

/// <summary>
/// Checks the function that cuts one page out of a whole list: what a page holds, how large it is in the JSON form of
/// the Index API, where the next page starts and which cursors are refused.
/// </summary>
public sealed class IndexListPagesTests
{
    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_otherWorkspace = new("40000000-0000-0000-0000-0000000000a2");
    private static readonly Guid s_folderOne = new("40000000-0000-0000-0000-0000000000b1");
    private static readonly Guid s_folderTwo = new("40000000-0000-0000-0000-0000000000b2");

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Cut_CatalogThatFitsInThePage_IsTheWholeCatalogWithoutANextPage()
    {
        // Arrange
        var catalog = new IndexCatalog([new(s_workspace, "lab", "Laboratory")], [Index("one"), Index("two")]);

        // Act
        IndexCatalogPage page = IndexListPages.Cut(catalog, Page("4096"));

        // Assert
        await Assert.That(JsonSerializer.Serialize(page, JsonSerializerOptions.Web)).IsEqualTo(
            """{"workspaces":[{"id":"40000000-0000-0000-0000-0000000000a1","code":"lab","name":"Laboratory"}],"indexes":[{"workspaceId":"40000000-0000-0000-0000-0000000000a1","shortKey":"one","title":"T","description":"d"},{"workspaceId":"40000000-0000-0000-0000-0000000000a1","shortKey":"two","title":"T","description":"d"}],"next":null}""");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Cut_CatalogInPagesOfOneByte_GivesOneEntryAPageAndTheIndexesBeforeTheWorkspaces()
    {
        // Arrange
        var catalog = new IndexCatalog([new(s_workspace, "lab", "Laboratory"), new(s_otherWorkspace, "field", "Field work")],
            [Index("one"), Index("two")]);

        // Act
        List<string> pages = Walk(after => IndexListPages.Cut(catalog, Page("1", after)),
            static page => (Describe(page.Indexes.Select(static index => index.ShortKey), page.Workspaces.Select(static workspace => workspace.Code)), page.Next));

        // Assert
        await Assert.That(pages).IsEquivalentTo(["one||more", "two||more", "|lab|more", "|field|end"]);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Cut_SourcesInPagesOfOneByte_GivesOneEntryAPageAndTheDocumentsBeforeTheFolders()
    {
        // Arrange
        var sources = new IndexSources([new(s_folderOne, s_workspace, "research", "Sources"), new(s_folderTwo, s_workspace, "research", "Notes")],
            [new("0123abcd", s_folderOne, "Evidence", "What was seen", 10, "evidence.md"), new("4567efgh", s_folderTwo, "Plan", "", 20, "plan.md")]);

        // Act
        List<string> pages = Walk(after => IndexListPages.Cut(sources, Page("1", after)),
            static page => (Describe(page.Documents.Select(static document => document.Id), page.Folders.Select(static folder => folder.Name)), page.Next));

        // Assert
        await Assert.That(pages).IsEquivalentTo(["0123abcd||more", "4567efgh||more", "|Sources|more", "|Notes|end"]);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Cut_SourcesThatFitInThePage_AreTheWholeSourcesWithoutANextPage()
    {
        // Arrange
        var sources = new IndexSources([new(s_folderOne, s_workspace, "research", "Sources")],
            [new("0123abcd", s_folderOne, "Evidence", "What was seen", 10, "evidence.md")]);

        // Act
        IndexSourcesPage page = IndexListPages.Cut(sources, Page("4096"));

        // Assert
        await Assert.That(JsonSerializer.Serialize(page, JsonSerializerOptions.Web)).IsEqualTo(
            """{"folders":[{"id":"40000000-0000-0000-0000-0000000000b1","workspaceId":"40000000-0000-0000-0000-0000000000a1","indexKey":"research","name":"Sources"}],"documents":[{"id":"0123abcd","folderId":"40000000-0000-0000-0000-0000000000b1","title":"Evidence","description":"What was seen","size":10,"originalFileName":"evidence.md"}],"next":null}""");
    }

    /// <summary>
    /// For every size a caller can ask for, a page with more than one entry is no larger than was asked, and a page
    /// that names a next page could not have held the entry that follows. The sizes are those of the body as it is
    /// written, so text outside ASCII counts with its escapes.
    /// </summary>
    /// <param name="text">The character or pair that every description repeats.</param>
    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments("d")]
    [Arguments("é")]
    [Arguments("😀")]
    public async Task Cut_EverySizeACallerAsksFor_FillsThePageToThatSizeAndNotBeyond(string text)
    {
        // Arrange
        string description = string.Concat(Enumerable.Repeat(text, 150));
        var catalog = new IndexCatalog([], [.. new[] { "k1", "k2", "k3", "k4", "k5" }.Select(key => new IndexEntry(s_workspace, key, "T", description))]);
        int entry = Bytes(catalog.Indexes[0]);

        // Act
        int[] broken = [.. Enumerable.Range(1, (entry * 4) + 600).Where(maxBytes =>
        {
            IndexCatalogPage page = IndexListPages.Cut(catalog, Page(maxBytes.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            int size = Bytes(page);
            bool withinTheSize = page.Indexes.Count == 1 || size <= maxBytes;
            bool full = page.Next is null || size + 1 + entry > maxBytes;
            return page.Indexes.Count == 0 || !withinTheSize || !full;
        })];

        // Assert
        await Assert.That(broken).IsEmpty();
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Cut_MoreAskedThanTheLargestPage_GivesAFullPageOfTheLargestSize()
    {
        // Arrange
        string description = new('é', KnowledgeIndex.MaximumDescriptionLength);
        var catalog = new IndexCatalog([],
            [.. Enumerable.Range(0, 400).Select(number => new IndexEntry(s_workspace, $"k{number:D3}", "T", description))]);
        int entry = Bytes(catalog.Indexes[0]);

        // Act
        IndexCatalogPage page = IndexListPages.Cut(catalog, Page("2147483647"));

        // Assert
        int size = Bytes(page);
        await Assert.That((size <= 4 * 1024 * 1024, size + 1 + entry > 4 * 1024 * 1024, page.Next is null)).IsEqualTo((true, true, false));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Cut_AfterTheLastEntry_IsAnEmptyLastPage()
    {
        // Arrange
        var longer = new IndexCatalog([], [Index("one"), Index("two"), Index("three")]);
        string? afterOne = IndexListPages.Cut(longer, Page("1")).Next;
        string? afterTwo = IndexListPages.Cut(longer, Page("1", afterOne)).Next;

        // Act
        IndexCatalogPage page = IndexListPages.Cut(new IndexCatalog([], [Index("one"), Index("two")]), Page("4096", afterTwo));

        // Assert
        await Assert.That((afterTwo is null, page.Workspaces.Count, page.Indexes.Count, page.Next)).IsEqualTo((false, 0, 0, null));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Cut_EntryCreatedBeforeTheCursorBetweenTwoPages_ListsNoEntryTwiceAndSkipsNone()
    {
        // Arrange
        IndexCatalogPage first = IndexListPages.Cut(new IndexCatalog([], [Index("b"), Index("c")]), Page("1"));

        // Act
        IndexCatalogPage second = IndexListPages.Cut(new IndexCatalog([], [Index("a"), Index("b"), Index("c")]), Page("4096", first.Next));

        // Assert
        await Assert.That(first.Indexes.Concat(second.Indexes).Select(static index => index.ShortKey)).IsEquivalentTo(["b", "c"]);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments("x")]
    [Arguments("i")]
    [Arguments("i.")]
    [Arguments("i.40000000-0000-0000-0000-0000000000a1.absent")]
    [Arguments("i.40000000-0000-0000-0000-0000000000a1")]
    [Arguments("I.40000000-0000-0000-0000-0000000000a1.one")]
    [Arguments("w.40000000-0000-0000-0000-0000000000a2")]
    [Arguments("d.0123abcd")]
    [Arguments("f.40000000-0000-0000-0000-0000000000b1")]
    public async Task Cut_CatalogCursorThatNamesNoEntryOfTheCatalog_IsRefusedAsTheValueOfAfter(string after)
    {
        // Arrange
        var catalog = new IndexCatalog([new(s_workspace, "lab", "Laboratory")], [Index("one")]);

        // Act
        Action act = () => IndexListPages.Cut(catalog, Page("4096", after));

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Member).IsEqualTo("after");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments("d.absent00")]
    [Arguments("f.40000000-0000-0000-0000-0000000000b2")]
    [Arguments("i.40000000-0000-0000-0000-0000000000a1.research")]
    [Arguments("w.40000000-0000-0000-0000-0000000000a1")]
    public async Task Cut_SourcesCursorThatNamesNoEntryOfTheSources_IsRefusedAsTheValueOfAfter(string after)
    {
        // Arrange
        var sources = new IndexSources([new(s_folderOne, s_workspace, "research", "Sources")],
            [new("0123abcd", s_folderOne, "Evidence", "", 10, "evidence.md")]);

        // Act
        Action act = () => IndexListPages.Cut(sources, Page("4096", after));

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Member).IsEqualTo("after");
    }

    private static IndexEntry Index(string key) => new(s_workspace, key, "T", "d");

    private static IndexPageRequest Page(string maxBytes, string? after = null) => IndexPageRequest.Read([maxBytes], after is null ? [] : [after]);

    private static int Bytes<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web).Length;

    private static string Describe(IEnumerable<string> first, IEnumerable<string> second) => $"{string.Join(',', first)}|{string.Join(',', second)}";

    // Follows the cursors from the first page to the last. A list that does not end within fifty pages fails the test
    // that walks it, by the page it then lacks.
    private static List<string> Walk<TPage>(Func<string?, TPage> cut, Func<TPage, (string Content, string? Next)> read)
    {
        List<string> pages = [];
        string? after = null;
        for (int number = 0; number < 50; number++)
        {
            (string content, string? next) = read(cut(after));
            pages.Add($"{content}|{(next is null ? "end" : "more")}");
            if (next is null)
            {
                break;
            }

            after = next;
        }

        return pages;
    }
}
