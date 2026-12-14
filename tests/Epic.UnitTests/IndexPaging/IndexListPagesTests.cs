using System.Text.Json;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Lists;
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
    public async Task Cut_DossiersInPagesOfOneByte_GivesOneEntryAPageInTheOrderOfTheIds()
    {
        // Arrange
        DossierEntry[] dossiers = [new(s_folderTwo, s_workspace, "Analysis", ""), new(s_folderOne, s_workspace, "Plan", "")];

        // Act
        List<string> pages = Walk(after => IndexListPages.Cut(dossiers, Page("1", after)),
            static page => (Describe(page.Dossiers.Select(static dossier => dossier.Title), []), page.Next));

        // Assert
        await Assert.That(pages).IsEquivalentTo(["Plan||more", "Analysis||end"], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Cut_RenamedSourceAndReorderedTies_ReturnEachIdentityOnce()
    {
        IndexDocument first = new("0123abcd", s_folderOne, "Alpha", "", 10, "a.md");
        IndexDocument second = new("4567efgh", s_folderOne, "Beta", "", 20, "b.md");
        IndexSourcesPage start = IndexListPages.Cut(new IndexSources([], [first, second]), Page("1"));
        IndexSourcesPage end = IndexListPages.Cut(new IndexSources([], [second, first with { Title = "Zulu" }]), Page("1", start.Next));

        await Assert.That(start.Documents).IsEquivalentTo([first]);
        await Assert.That(end.Documents).IsEquivalentTo([second]);
        await Assert.That(end.Next).IsNull();

        IndexEntry one = Index("research");
        IndexEntry two = one with { WorkspaceId = s_otherWorkspace };
        IndexCatalogPage before = IndexListPages.Cut(new IndexCatalog([], [one, two]), Page("1"));
        IndexCatalogPage after = IndexListPages.Cut(new IndexCatalog([], [two, one]), Page("1", before.Next));
        await Assert.That(before.Indexes).IsEquivalentTo([one]);
        await Assert.That(after.Indexes).IsEquivalentTo([two]);
        await Assert.That(after.Next).IsNull();
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Cut_DossierThatGetsAnotherTitleBetweenTwoPages_LeavesOutNoOther()
    {
        // Arrange: in the order of the titles the renamed dossier moves from the first place to the last.
        DossierEntry first = new(s_folderOne, s_workspace, "A", "");
        DossierEntry second = new(s_folderTwo, s_workspace, "B", "");
        IndexDossiersPage before = IndexListPages.Cut([first, second], Page("1"));

        // Act
        IndexDossiersPage after = IndexListPages.Cut([second, first with { Title = "Z" }], Page("1", before.Next));

        // Assert
        await Assert.That(before.Dossiers).IsEquivalentTo([first]);
        await Assert.That(after.Dossiers).IsEquivalentTo([second]);
        await Assert.That(after.Next).IsNull();
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Cut_DossiersThatFitInThePage_AreAllOfThemWithoutANextPageAndWithinTheSizeAsked()
    {
        // Arrange
        DossierEntry[] dossiers = [new(s_folderOne, s_workspace, "Plan", ""), new(s_folderTwo, s_workspace, "Review", "")];
        const string Expected =
            """{"dossiers":[{"id":"40000000-0000-0000-0000-0000000000b1","revisionId":"40000000-0000-0000-0000-0000000000a1","title":"Plan","description":""},{"id":"40000000-0000-0000-0000-0000000000b2","revisionId":"40000000-0000-0000-0000-0000000000a1","title":"Review","description":""}],"next":null}""";
        string exactSize = Expected.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string oneLess = (Expected.Length - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

        // Act
        IndexDossiersPage whole = IndexListPages.Cut(dossiers, Page(exactSize));
        IndexDossiersPage first = IndexListPages.Cut(dossiers, Page(oneLess));

        // Assert
        await Assert.That(JsonSerializer.Serialize(whole, JsonSerializerOptions.Web)).IsEqualTo(Expected);
        await Assert.That((first.Dossiers.Count, first.Next is null)).IsEqualTo((1, false));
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

    /// <summary>
    /// For every size a caller can ask for and every page of the list, the page is the one a reader of the written
    /// body would cut: entries are added for as long as the body, with the cursor it then names, stays within the
    /// size. The catalog has both of its lists, so the pages cross from the indexes to the workspaces.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Cut_EverySizeAndEveryPageOfACatalog_IsThePageThatFillsTheWrittenBody()
    {
        // Arrange
        IndexEntry[] indexes =
        [
            new(s_workspace, "one", "Évidence", "d"), new(s_workspace, "three", "😀", ""), new(s_otherWorkspace, "two", "T", "A \"quoted\" word")
        ];
        IndexWorkspace[] workspaces = [new(s_workspace, "lab", "Laboratoire é"), new(s_otherWorkspace, "field", "Field work")];
        var catalog = new IndexCatalog(workspaces, indexes);

        // Act
        List<string> differences = Differences(indexes.Length + workspaces.Length,
            (from, to, next) => Json(new IndexCatalogPage(Part(workspaces, from - indexes.Length, to - indexes.Length), Part(indexes, from, to), next)),
            request => IndexListPages.Cut(catalog, request) is var page ? (Json(page), page.Next) : default);

        // Assert
        await Assert.That(differences).IsEmpty();
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Cut_EverySizeAndEveryPageOfSources_IsThePageThatFillsTheWrittenBody()
    {
        // Arrange
        IndexDocument[] documents =
        [
            new("0123abcd", s_folderOne, "Évidence", "What was seen", 10, "evidence.md"), new("4567efgh", s_folderTwo, "Plan", "", 20, "plan.md"),
            new("89abijkl", s_folderOne, "😀", "A \"quoted\" word", 30, "é.md")
        ];
        IndexFolder[] folders = [new(s_folderOne, s_workspace, "research", "Sources"), new(s_folderTwo, s_workspace, "research", "Notes é")];
        var sources = new IndexSources(folders, documents);

        // Act
        List<string> differences = Differences(documents.Length + folders.Length,
            (from, to, next) => Json(new IndexSourcesPage(Part(folders, from - documents.Length, to - documents.Length), Part(documents, from, to), next)),
            request => IndexListPages.Cut(sources, request) is var page ? (Json(page), page.Next) : default);

        // Assert
        await Assert.That(differences).IsEmpty();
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
        var longer = new IndexCatalog([], [Index("one"), Index("two"), Index("z")]);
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
    [Arguments("i.40000000-0000-0000-0000-0000000000A1.one")]
    [Arguments("i.40000000-0000-0000-0000-0000000000a1.ONE")]
    [Arguments("W.40000000-0000-0000-0000-0000000000a1")]
    [Arguments("w.40000000-0000-0000-0000-0000000000A1")]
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
    [Arguments("d.0123ABCD")]
    [Arguments("f.40000000-0000-0000-0000-0000000000B1")]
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

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, JsonSerializerOptions.Web);

    // The entries of one list from one place up to another, where the places may lie outside the list.
    private static T[] Part<T>(T[] entries, int from, int to) => entries[Math.Clamp(from, 0, entries.Length)..Math.Clamp(to, 0, entries.Length)];

    // Walks a list of a number of entries at every size from one byte to one above the whole list, and names each
    // page that is not the page a reader of the written body would cut. The cursor of each entry is taken from pages
    // of one byte, so this says nothing about what a cursor looks like.
    private static List<string> Differences(int total, Func<int, int, string?, string> write,
        Func<IndexPageRequest, (string Json, string? Next)> cut)
    {
        List<string?> cursors = [];
        string? after = null;
        for (int place = 0; place < total; place++)
        {
            after = cut(Page("1", after)).Next;
            cursors.Add(after);
        }

        List<string> differences = cursors[^1] is null ? [] : ["the last page names a next page"];
        int whole = System.Text.Encoding.UTF8.GetByteCount(write(0, total, null));
        for (int maxBytes = 1; maxBytes <= whole + 1; maxBytes++)
        {
            int start = 0;
            after = null;
            while (start < total)
            {
                int end = start + 1;
                while (end < total && System.Text.Encoding.UTF8.GetByteCount(write(start, end + 1, cursors[end])) <= maxBytes)
                {
                    end++;
                }

                (string json, string? next) = cut(Page(maxBytes.ToString(System.Globalization.CultureInfo.InvariantCulture), after));
                if (json != write(start, end, cursors[end - 1]))
                {
                    differences.Add($"at {maxBytes} bytes, the page from entry {start}");
                    break;
                }

                start = end;
                after = next;
            }
        }

        return differences;
    }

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
