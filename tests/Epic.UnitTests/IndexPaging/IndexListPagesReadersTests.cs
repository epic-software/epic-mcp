using System.Text.Json;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Lists;
using Epic.Testing;

namespace Epic.UnitTests.IndexPaging;

/// <summary>
/// Checks the function that cuts one page and reads from the storage only the entries that the page needs: what a
/// page holds, that it is the page the whole list would give, how much it reads and which cursors are refused.
/// </summary>
public sealed class IndexListPagesReadersTests
{
    private const string Refusal = "The list cannot be continued from this place. Read it again from the start.";

    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_otherWorkspace = new("40000000-0000-0000-0000-0000000000a2");
    private static readonly Guid s_folderOne = new("40000000-0000-0000-0000-0000000000b1");
    private static readonly Guid s_folderTwo = new("40000000-0000-0000-0000-0000000000b2");

    // Null first, then by workspace and by short key in ordinal order.
    private static readonly IComparer<CatalogIndexKey?> s_indexOrder = Comparer<CatalogIndexKey?>.Create(static (left, right) =>
        left is not { } one ? (right is null ? 0 : -1)
        : right is not { } other ? 1
        : one.WorkspaceId.CompareTo(other.WorkspaceId) is var byWorkspace and not 0 ? byWorkspace
        : string.CompareOrdinal(one.ShortKey, other.ShortKey));

    /// <summary>
    /// A legacy preview must stay readable, preserve continuation and fail admission as a new index.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C16")]
    [EpicRequirement("REQ-C23")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Catalog_OversizedLegacyText_PreservesIdentityAndRejectsCopyingThePreview(bool longTitle)
    {
        string prefix = new('a', 2046);
        string text = prefix + "😀" + new string('é', 800_000);
        IndexEntry first = new(s_workspace, "one", longTitle ? text : "Title", longTitle ? "Description" : text);
        IndexEntry next = Index("two");
        var catalog = new IndexCatalog([], [first, next]);
        StoredList<CatalogIndexKey?, IndexEntry> indexes = Indexes(first, next);
        StoredList<Guid?, IndexWorkspace> workspaces = Workspaces();

        IndexCatalogPage whole = IndexListPages.Cut(catalog, Page("1"));
        IndexCatalogPage read = await IndexListPages.CutAsync(indexes.ReadAsync, workspaces.ReadAsync, Page("1"), CancellationToken.None);

        await Assert.That(Bytes(read) <= IndexListPages.MaximumPageBytes).IsTrue();
        await Assert.That(Json(read)).IsEqualTo(Json(whole));
        await Assert.That(read.Next).IsEqualTo($"i.{s_workspace:D}.one");
        IndexEntry preview = await Assert.That(read.Indexes).HasSingleItem();
        await Assert.That(preview).IsEqualTo(longTitle ? first with { Title = prefix + "…" } : first with { Description = prefix + "…" });
        Action copy = () => KnowledgeIndex.Create(preview.WorkspaceId, preview.ShortKey, preview.Title, preview.Description);
        await Assert.That(copy).ThrowsExactly<IndexRuleException>();

        IndexPageRequest after = Page("1", read.Next);
        IndexCatalogPage rest = await IndexListPages.CutAsync(indexes.ReadAsync, workspaces.ReadAsync, after, CancellationToken.None);
        await Assert.That(rest.Indexes).IsEquivalentTo([next]);
        await Assert.That(rest.Next).IsNull();
        await Assert.That(Json(rest)).IsEqualTo(Json(IndexListPages.Cut(catalog, after)));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task Catalog_LegacyMetadataThatFitsThePage_IsReturnedWholeEvenForASmallRequest()
    {
        IndexEntry entry = Index("one") with { Description = new string('a', 800_000) };
        var catalog = new IndexCatalog([], [entry]);
        StoredList<CatalogIndexKey?, IndexEntry> indexes = Indexes(entry);
        StoredList<Guid?, IndexWorkspace> workspaces = Workspaces();

        IndexCatalogPage whole = IndexListPages.Cut(catalog, Page("1"));
        IndexCatalogPage read = await IndexListPages.CutAsync(indexes.ReadAsync, workspaces.ReadAsync, Page("1"), CancellationToken.None);

        await Assert.That(whole.Indexes).IsEquivalentTo([entry]);
        await Assert.That(read.Indexes).IsEquivalentTo([entry]);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_CatalogInPagesOfOneByte_GivesOneEntryAPageInReaderOrderAndTheIndexesBeforeTheWorkspaces()
    {
        // Arrange
        StoredList<CatalogIndexKey?, IndexEntry> indexes = Indexes(Index("one"), Index("two"));
        StoredList<Guid?, IndexWorkspace> workspaces = Workspaces(new(s_workspace, "lab", "Laboratory"), new(s_otherWorkspace, "field", "Field work"));

        // Act
        List<string> pages = await WalkAsync(after => IndexListPages.CutAsync(indexes.ReadAsync, workspaces.ReadAsync, Page("1", after), CancellationToken.None),
            static page => (Describe(page.Indexes.Select(static index => index.ShortKey), page.Workspaces.Select(static workspace => workspace.Code)), page.Next));

        // Assert
        await Assert.That(pages).IsEquivalentTo(["one||more", "two||more", "|lab|more", "|field|end"], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A preview must not merge folders with a shared prefix or match a stored filename.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C16")]
    [EpicRequirement("REQ-C23")]
    public async Task Sources_OversizedNamesAndMetadata_PreserveDistinctIdentitiesAcrossPages()
    {
        string prefix = new('é', 800_000);
        IndexFolder[] folders = [new(s_folderOne, s_workspace, "one", prefix + "a"), new(s_folderTwo, s_workspace, "one", prefix + "b")];
        IndexDocument[] documents =
        [
            new("0123abca", s_folderOne, "First", "", 4, prefix + "a.md"),
            new("0123abcb", s_folderOne, "Second", "", 8, prefix + "b.md"),
            new("0123abcc", s_folderTwo, prefix, "", 12, "plain.md"),
            new("0123abcd", s_folderTwo, "Complete", prefix, 16, "other.md")
        ];
        var sources = new IndexSources(folders, documents);
        StoredList<string?, IndexDocument> documentReader = Documents(documents);
        StoredList<Guid?, IndexFolder> folderReader = Folders(folders);
        List<IndexDocument> listedDocuments = [];
        List<IndexFolder> listedFolders = [];
        string? after = null;
        for (int i = 0; i < documents.Length + folders.Length; i++)
        {
            IndexPageRequest request = Page("1", after);
            IndexSourcesPage whole = IndexListPages.Cut(sources, request);
            IndexSourcesPage read = await IndexListPages.CutAsync(documentReader.ReadAsync, folderReader.ReadAsync, request, CancellationToken.None);

            await Assert.That(Bytes(read) <= IndexListPages.MaximumPageBytes).IsTrue();
            await Assert.That(Json(read)).IsEqualTo(Json(whole));
            listedDocuments.AddRange(read.Documents);
            listedFolders.AddRange(read.Folders);
            after = read.Next;
        }

        await Assert.That(after).IsNull();
        await Assert.That(listedFolders.Select(folder => folder.Id)).IsEquivalentTo([s_folderOne, s_folderTwo], CollectionOrdering.Matching);
        await Assert.That(listedFolders.Select(folder => IndexNameKey.Write(folder.Name)).Distinct().Count()).IsEqualTo(2);
        foreach (IndexFolder folder in listedFolders)
        {
            Action create = () => Folder.Admit(folder.Name);
            await Assert.That(create).ThrowsExactly<IndexRuleException>();
        }

        await Assert.That(listedDocuments.Select(doc => (doc.Id, doc.FolderId, doc.Size)))
            .IsEquivalentTo(documents.Select(doc => (doc.Id, doc.FolderId, doc.Size)), CollectionOrdering.Matching);
        await Assert.That(listedDocuments[0].OriginalFileName).IsNotEqualTo(listedDocuments[1].OriginalFileName);
        foreach (IndexDocument document in listedDocuments)
        {
            Action copy = () => MarkdownDocument.Admit(new DocumentId(document.Id), document.OriginalFileName,
                document.Size, document.Title, document.Description);
            await Assert.That(copy).ThrowsExactly<IndexRuleException>();
        }
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_SourcesInPagesOfOneByte_GivesOneEntryAPageInReaderOrderAndTheDocumentsBeforeTheFolders()
    {
        // Arrange
        StoredList<string?, IndexDocument> documents = Documents(
            new("0123abcd", s_folderOne, "Evidence", "What was seen", 10, "evidence.md"), new("4567efgh", s_folderTwo, "Plan", "", 20, "plan.md"));
        StoredList<Guid?, IndexFolder> folders = Folders(new(s_folderOne, s_workspace, "research", "Sources"), new(s_folderTwo, s_workspace, "research", "Notes"));

        // Act
        List<string> pages = await WalkAsync(after => IndexListPages.CutAsync(documents.ReadAsync, folders.ReadAsync, Page("1", after), CancellationToken.None),
            static page => (Describe(page.Documents.Select(static document => document.Id), page.Folders.Select(static folder => folder.Name)), page.Next));

        // Assert
        await Assert.That(pages).IsEquivalentTo(["0123abcd||more", "4567efgh||more", "|Sources|more", "|Notes|end"], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_DossiersInPagesOfOneByte_GivesOneEntryAPageInReaderOrder()
    {
        // Arrange
        StoredList<Guid?, DossierEntry> dossiers = Dossiers(new(s_folderOne, s_workspace, "Plan", ""), new(s_folderTwo, s_workspace, "Analysis", ""));

        // Act
        List<string> pages = await WalkAsync(after => IndexListPages.CutAsync(dossiers.ReadAsync, Page("1", after), CancellationToken.None),
            static page => (Describe(page.Dossiers.Select(static dossier => dossier.Title), []), page.Next));

        // Assert
        await Assert.That(pages).IsEquivalentTo(["Plan||more", "Analysis||end"], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_PageThatHoldsTheEndOfTheIndexesAndTheStartOfTheWorkspaces_IsTheExactBody()
    {
        // Arrange
        StoredList<CatalogIndexKey?, IndexEntry> indexes = Indexes(Index("one"), Index("two"));
        StoredList<Guid?, IndexWorkspace> workspaces = Workspaces(new(s_workspace, "lab", "Laboratory"), new(s_otherWorkspace, "field", "Field work"));

        // Act
        IndexCatalogPage page = await IndexListPages.CutAsync(indexes.ReadAsync, workspaces.ReadAsync,
            Page("257", "i.40000000-0000-0000-0000-0000000000a1.one"), CancellationToken.None);

        // Assert
        await Assert.That(Json(page)).IsEqualTo(
            """{"workspaces":[{"id":"40000000-0000-0000-0000-0000000000a1","code":"lab","name":"Laboratory"}],"indexes":[{"workspaceId":"40000000-0000-0000-0000-0000000000a1","shortKey":"two","title":"T","description":"d"}],"next":"w.40000000-0000-0000-0000-0000000000a1"}""");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_IndexesThatEndExactlyAtTheEndOfThePageWhileWorkspacesFollow_NamesTheLastIndexAsNext()
    {
        // Arrange: the two indexes and the cursor of the second take exactly 285 bytes.
        StoredList<CatalogIndexKey?, IndexEntry> indexes = Indexes(Index("one"), Index("two"));
        StoredList<Guid?, IndexWorkspace> workspaces = Workspaces(new IndexWorkspace(s_workspace, "lab", "Laboratory"));

        // Act
        IndexCatalogPage page = await IndexListPages.CutAsync(indexes.ReadAsync, workspaces.ReadAsync, Page("285"), CancellationToken.None);

        // Assert
        await Assert.That(Json(page)).IsEqualTo(
            """{"workspaces":[],"indexes":[{"workspaceId":"40000000-0000-0000-0000-0000000000a1","shortKey":"one","title":"T","description":"d"},{"workspaceId":"40000000-0000-0000-0000-0000000000a1","shortKey":"two","title":"T","description":"d"}],"next":"i.40000000-0000-0000-0000-0000000000a1.two"}""");
        await Assert.That(workspaces.Calls).IsEquivalentTo([((Guid?)null, 6, 1)], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_NextPageAfterTheLastIndex_StartsWithTheWorkspaces()
    {
        // Arrange
        StoredList<CatalogIndexKey?, IndexEntry> indexes = Indexes(Index("one"), Index("two"));
        StoredList<Guid?, IndexWorkspace> workspaces = Workspaces(new IndexWorkspace(s_workspace, "lab", "Laboratory"));

        // Act
        IndexCatalogPage page = await IndexListPages.CutAsync(indexes.ReadAsync, workspaces.ReadAsync,
            Page("285", "i.40000000-0000-0000-0000-0000000000a1.two"), CancellationToken.None);

        // Assert
        await Assert.That(Json(page)).IsEqualTo(
            """{"workspaces":[{"id":"40000000-0000-0000-0000-0000000000a1","code":"lab","name":"Laboratory"}],"indexes":[],"next":null}""");
        await Assert.That(indexes.Calls).IsEquivalentTo([((CatalogIndexKey?)new CatalogIndexKey(s_workspace, "two"), 4, 0)], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_IndexesThatEndExactlyAtTheEndOfThePageWithoutWorkspaces_NamesNoNext()
    {
        // Arrange
        StoredList<CatalogIndexKey?, IndexEntry> indexes = Indexes(Index("one"), Index("two"));
        StoredList<Guid?, IndexWorkspace> workspaces = Workspaces();

        // Act
        IndexCatalogPage page = await IndexListPages.CutAsync(indexes.ReadAsync, workspaces.ReadAsync, Page("285"), CancellationToken.None);

        // Assert
        await Assert.That(Json(page)).IsEqualTo(
            """{"workspaces":[],"indexes":[{"workspaceId":"40000000-0000-0000-0000-0000000000a1","shortKey":"one","title":"T","description":"d"},{"workspaceId":"40000000-0000-0000-0000-0000000000a1","shortKey":"two","title":"T","description":"d"}],"next":null}""");
        await Assert.That(workspaces.Calls).IsEquivalentTo([((Guid?)null, 6, 0)], CollectionOrdering.Matching);
    }

    /// <summary>
    /// For every size from one byte to one above the whole catalog, the pages read through readers are, byte for byte,
    /// the pages that the cut of the whole catalog gives for the same entries in the same order.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_EverySizeAndEveryPageOfACatalog_IsThePageThatTheWholeListGives()
    {
        // Arrange
        IndexEntry[] entries =
        [
            new(s_workspace, "one", "Évidence", "d"), new(s_workspace, "three", "😀", ""), new(s_otherWorkspace, "two", "T", "A \"quoted\" word")
        ];
        IndexWorkspace[] workspaceEntries = [new(s_workspace, "lab", "Laboratoire é"), new(s_otherWorkspace, "field", "Field work")];
        var catalog = new IndexCatalog(workspaceEntries, entries);
        StoredList<CatalogIndexKey?, IndexEntry> indexes = Indexes(entries);
        StoredList<Guid?, IndexWorkspace> workspaces = Workspaces(workspaceEntries);
        List<string> expected = await EverySizeAsync(Bytes(catalog) + 1, request => Task.FromResult(IndexListPages.Cut(catalog, request)), static page => page.Next);

        // Act
        List<string> pages = await EverySizeAsync(Bytes(catalog) + 1,
            request => IndexListPages.CutAsync(indexes.ReadAsync, workspaces.ReadAsync, request, CancellationToken.None), static page => page.Next);

        // Assert
        await Assert.That(pages).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_EverySizeAndEveryPageOfSources_IsThePageThatTheWholeListGives()
    {
        // Arrange
        IndexDocument[] documentEntries =
        [
            new("0123abcd", s_folderOne, "Évidence", "What was seen", 10, "evidence.md"), new("4567efgh", s_folderTwo, "Plan", "", 20, "plan.md"),
            new("89abijkl", s_folderOne, "😀", "A \"quoted\" word", 30, "é.md")
        ];
        IndexFolder[] folderEntries = [new(s_folderOne, s_workspace, "research", "Sources"), new(s_folderTwo, s_workspace, "research", "Notes é")];
        var sources = new IndexSources(folderEntries, documentEntries);
        StoredList<string?, IndexDocument> documents = Documents(documentEntries);
        StoredList<Guid?, IndexFolder> folders = Folders(folderEntries);
        List<string> expected = await EverySizeAsync(Bytes(sources) + 1, request => Task.FromResult(IndexListPages.Cut(sources, request)), static page => page.Next);

        // Act
        List<string> pages = await EverySizeAsync(Bytes(sources) + 1,
            request => IndexListPages.CutAsync(documents.ReadAsync, folders.ReadAsync, request, CancellationToken.None), static page => page.Next);

        // Assert
        await Assert.That(pages).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_EverySizeAndEveryPageOfDossiers_IsThePageThatTheWholeListGives()
    {
        // Arrange
        DossierEntry[] entries =
        [
            new(s_folderOne, s_workspace, "Évidence", "d"), new(s_folderTwo, s_otherWorkspace, "😀", "A \"quoted\" word"),
            new(new Guid("40000000-0000-0000-0000-0000000000b3"), s_workspace, "Plan", "")
        ];
        StoredList<Guid?, DossierEntry> dossiers = Dossiers(entries);
        List<string> expected = await EverySizeAsync(Bytes(entries) + 32, request => Task.FromResult(IndexListPages.Cut(entries, request)), static page => page.Next);

        // Act
        List<string> pages = await EverySizeAsync(Bytes(entries) + 32,
            request => IndexListPages.CutAsync(dossiers.ReadAsync, request, CancellationToken.None), static page => page.Next);

        // Assert
        await Assert.That(pages).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    /// <summary>
    /// A page of 1000 bytes holds eight indexes of 104 bytes. No index is smaller than 96 bytes, so the cutter asks for
    /// 1000 / 96 + 2 = 12 indexes in one request, whatever the length of the list, and does not ask for workspaces.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_FirstPageOfTenThousandIndexes_AsksForTwelveIndexesInOneRequest()
    {
        // Arrange
        StoredList<CatalogIndexKey?, IndexEntry> indexes = Indexes([.. Enumerable.Range(0, 10_000).Select(static number => Index($"k{number:D5}"))]);
        StoredList<Guid?, IndexWorkspace> workspaces = Workspaces([.. Enumerable.Range(1, 10_000).Select(static number =>
            new IndexWorkspace(new Guid($"50000000-0000-0000-0000-{number:D12}"), "lab", "Laboratory"))]);
        string[] expected = ["k00000", "k00001", "k00002", "k00003", "k00004", "k00005", "k00006", "k00007"];

        // Act
        IndexCatalogPage page = await IndexListPages.CutAsync(indexes.ReadAsync, workspaces.ReadAsync, Page("1000"), CancellationToken.None);

        // Assert
        await Assert.That(page.Indexes.Select(static index => index.ShortKey)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(page.Next).IsEqualTo("i.40000000-0000-0000-0000-0000000000a1.k00007");
        await Assert.That(indexes.Calls).IsEquivalentTo([((CatalogIndexKey?)null, 12, 12)], CollectionOrdering.Matching);
        await Assert.That(workspaces.Calls).IsEmpty();
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_PageInTheMiddleOfTenThousandIndexes_AsksForTwelveIndexesBehindTheCursor()
    {
        // Arrange
        StoredList<CatalogIndexKey?, IndexEntry> indexes = Indexes([.. Enumerable.Range(0, 10_000).Select(static number => Index($"k{number:D5}"))]);
        StoredList<Guid?, IndexWorkspace> workspaces = Workspaces([.. Enumerable.Range(1, 10_000).Select(static number =>
            new IndexWorkspace(new Guid($"50000000-0000-0000-0000-{number:D12}"), "lab", "Laboratory"))]);
        string[] expected = ["k05000", "k05001", "k05002", "k05003", "k05004", "k05005", "k05006", "k05007"];

        // Act
        IndexCatalogPage page = await IndexListPages.CutAsync(indexes.ReadAsync, workspaces.ReadAsync,
            Page("1000", "i.40000000-0000-0000-0000-0000000000a1.k04999"), CancellationToken.None);

        // Assert
        await Assert.That(page.Indexes.Select(static index => index.ShortKey)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(page.Next).IsEqualTo("i.40000000-0000-0000-0000-0000000000a1.k05007");
        await Assert.That(indexes.Calls).IsEquivalentTo([((CatalogIndexKey?)new CatalogIndexKey(s_workspace, "k04999"), 12, 12)], CollectionOrdering.Matching);
        await Assert.That(workspaces.Calls).IsEmpty();
    }

    /// <summary>
    /// A page of the largest size holds 1200 dossiers of 125 bytes. A request asks for at most 512, so the cutter
    /// reads again behind the last dossier it read for as long as a request is answered in full.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_PageLargerThanOneRequestReads_ReadsAgainUntilThePageIsComplete()
    {
        // Arrange
        DossierEntry[] entries = [.. Enumerable.Range(0, 1200).Select(static number => new DossierEntry(Dossier(number), s_workspace, "", ""))];
        StoredList<Guid?, DossierEntry> dossiers = Dossiers(entries);
        (Guid?, int, int)[] expectedCalls = [(null, 512, 512), (Dossier(511), 512, 512), (Dossier(1023), 512, 176)];

        // Act
        IndexDossiersPage page = await IndexListPages.CutAsync(dossiers.ReadAsync, Page("2147483647"), CancellationToken.None);

        // Assert
        await Assert.That(page.Dossiers).IsEquivalentTo(entries, CollectionOrdering.Matching);
        await Assert.That(page.Next).IsNull();
        await Assert.That(dossiers.Calls).IsEquivalentTo(expectedCalls, CollectionOrdering.Matching);
    }

    /// <summary>
    /// 1024 dossiers are two requests of 512 in full, so the cutter asks once more behind the last one to learn whether
    /// another follows, gets nothing, and names no next page.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_ListOfAnExactMultipleOfTheRequestCount_EndsWithAnEmptyReadAndNoNext()
    {
        // Arrange
        DossierEntry[] entries = [.. Enumerable.Range(0, 1024).Select(static number => new DossierEntry(Dossier(number), s_workspace, "", ""))];
        StoredList<Guid?, DossierEntry> dossiers = Dossiers(entries);
        (Guid?, int, int)[] expectedCalls = [(null, 512, 512), (Dossier(511), 512, 512), (Dossier(1023), 512, 0)];

        // Act
        IndexDossiersPage page = await IndexListPages.CutAsync(dossiers.ReadAsync, Page("2147483647"), CancellationToken.None);

        // Assert
        await Assert.That(page.Dossiers).IsEquivalentTo(entries, CollectionOrdering.Matching);
        await Assert.That(page.Next).IsNull();
        await Assert.That(dossiers.Calls).IsEquivalentTo(expectedCalls, CollectionOrdering.Matching);
    }

    /// <summary>
    /// The size asked for holds exactly the 512 dossiers of the first request with the cursor of the last. The cutter
    /// reads behind it to learn that more follow, so the page names that dossier, and the next page starts with the
    /// first dossier of the second request.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_PageThatEndsOnTheLastEntryOfARequestWhileMoreFollow_NamesItAndTheNextPageContinuesBehindIt()
    {
        // Arrange
        DossierEntry[] entries = [.. Enumerable.Range(0, 600).Select(static number => new DossierEntry(Dossier(number), s_workspace, "", ""))];
        StoredList<Guid?, DossierEntry> dossiers = Dossiers(entries);
        string cursor = $"o.{Dossier(511):D}";
        string size = Bytes(new IndexDossiersPage(entries[..512], cursor)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        (Guid?, int, int)[] expectedCalls = [(null, 512, 512), (Dossier(511), 512, 88), (Dossier(511), 512, 88)];

        // Act
        (IndexDossiersPage first, IndexDossiersPage second) = await TwoPagesAsync(after => IndexListPages.CutAsync(dossiers.ReadAsync, Page(size, after),
            CancellationToken.None), static page => page.Next);

        // Assert
        await Assert.That((first.Next, second.Next)).IsEqualTo((cursor, (string?)null));
        await Assert.That(first.Dossiers).IsEquivalentTo(entries[..512], CollectionOrdering.Matching);
        await Assert.That(second.Dossiers).IsEquivalentTo(entries[512..], CollectionOrdering.Matching);
        await Assert.That(dossiers.Calls).IsEquivalentTo(expectedCalls, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_EntryLargerThanTheSizeAsked_IsGivenAlone()
    {
        // Arrange
        string description = new('d', 300);
        StoredList<Guid?, DossierEntry> dossiers = Dossiers(new(s_folderOne, s_workspace, "Plan", description), new(s_folderTwo, s_workspace, "Review", description));

        // Act
        IndexDossiersPage page = await IndexListPages.CutAsync(dossiers.ReadAsync, Page("100"), CancellationToken.None);

        // Assert
        await Assert.That(page.Dossiers.Select(static dossier => dossier.Title)).IsEquivalentTo(["Plan"], CollectionOrdering.Matching);
        await Assert.That(page.Next).IsEqualTo("o.40000000-0000-0000-0000-0000000000b1");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_CursorThatNamesNoEntry_StartsBehindItsKey()
    {
        // Arrange
        StoredList<CatalogIndexKey?, IndexEntry> indexes = Indexes(Index("alpha"), Index("gamma"));
        StoredList<Guid?, IndexWorkspace> workspaces = Workspaces();

        // Act
        IndexCatalogPage page = await IndexListPages.CutAsync(indexes.ReadAsync, workspaces.ReadAsync,
            Page("4096", "i.40000000-0000-0000-0000-0000000000a1.beta"), CancellationToken.None);

        // Assert
        await Assert.That(page.Indexes.Select(static index => index.ShortKey)).IsEquivalentTo(["gamma"], CollectionOrdering.Matching);
        await Assert.That(page.Next).IsNull();
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments("x")]
    [Arguments("i")]
    [Arguments("i.")]
    [Arguments("x.40000000-0000-0000-0000-0000000000a1")]
    [Arguments("I.40000000-0000-0000-0000-0000000000a1.one")]
    [Arguments("i.40000000-0000-0000-0000-0000000000a1")]
    [Arguments("i.40000000-0000-0000-0000-0000000000a1.")]
    [Arguments("i..one")]
    [Arguments("i.40000000-0000-0000-0000-0000000000A1.one")]
    [Arguments("i.4000000000000000000000000000000a1.one")]
    [Arguments("i.not-a-guid.one")]
    [Arguments("W.40000000-0000-0000-0000-0000000000a1")]
    [Arguments("w.40000000-0000-0000-0000-0000000000A1")]
    [Arguments("w.{40000000-0000-0000-0000-0000000000a1}")]
    [Arguments("w.400000000000000000000000000000a1")]
    [Arguments("w. 40000000-0000-0000-0000-0000000000a1")]
    [Arguments("d.0123abcd")]
    [Arguments("f.40000000-0000-0000-0000-0000000000b1")]
    [Arguments("o.40000000-0000-0000-0000-0000000000b1")]
    public async Task CutAsync_CatalogCursorThatCannotBeAKeyOfTheCatalog_IsRefusedAsTheValueOfAfter(string after)
    {
        // Arrange
        StoredList<CatalogIndexKey?, IndexEntry> indexes = Indexes(Index("one"));
        StoredList<Guid?, IndexWorkspace> workspaces = Workspaces(new IndexWorkspace(s_workspace, "lab", "Laboratory"));

        // Act
        Func<Task> act = () => IndexListPages.CutAsync(indexes.ReadAsync, workspaces.ReadAsync, Page("4096", after), CancellationToken.None);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((refusal.Message, refusal.Member)).IsEqualTo((Refusal, "after"));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments("d.")]
    [Arguments("D.0123abcd")]
    [Arguments("f.40000000-0000-0000-0000-0000000000B1")]
    [Arguments("f.not-a-guid")]
    [Arguments("i.40000000-0000-0000-0000-0000000000a1.research")]
    [Arguments("w.40000000-0000-0000-0000-0000000000a1")]
    [Arguments("o.40000000-0000-0000-0000-0000000000b1")]
    public async Task CutAsync_SourcesCursorThatCannotBeAKeyOfTheSources_IsRefusedAsTheValueOfAfter(string after)
    {
        // Arrange
        StoredList<string?, IndexDocument> documents = Documents(new IndexDocument("0123abcd", s_folderOne, "Evidence", "", 10, "evidence.md"));
        StoredList<Guid?, IndexFolder> folders = Folders(new IndexFolder(s_folderOne, s_workspace, "research", "Sources"));

        // Act
        Func<Task> act = () => IndexListPages.CutAsync(documents.ReadAsync, folders.ReadAsync, Page("4096", after), CancellationToken.None);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((refusal.Message, refusal.Member)).IsEqualTo((Refusal, "after"));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments("o.")]
    [Arguments("O.40000000-0000-0000-0000-0000000000b1")]
    [Arguments("o.40000000-0000-0000-0000-0000000000B1")]
    [Arguments("o.40000000-0000-0000-0000-0000000000b1.x")]
    [Arguments("w.40000000-0000-0000-0000-0000000000b1")]
    [Arguments("d.0123abcd")]
    public async Task CutAsync_DossiersCursorThatCannotBeTheIdOfADossier_IsRefusedAsTheValueOfAfter(string after)
    {
        // Arrange
        StoredList<Guid?, DossierEntry> dossiers = Dossiers(new DossierEntry(s_folderOne, s_workspace, "Plan", ""));

        // Act
        Func<Task> act = () => IndexListPages.CutAsync(dossiers.ReadAsync, Page("4096", after), CancellationToken.None);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((refusal.Message, refusal.Member)).IsEqualTo((Refusal, "after"));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CutAsync_CancelledRead_ReachesTheReaderWithTheTokenOfTheCaller()
    {
        // Arrange
        StoredList<Guid?, DossierEntry> dossiers = Dossiers(new DossierEntry(s_folderOne, s_workspace, "Plan", ""));
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act
        Func<Task> act = () => IndexListPages.CutAsync(dossiers.ReadAsync, Page("4096"), cancellation.Token);

        // Assert
        OperationCanceledException cancelled = (await Assert.That(act).ThrowsExactly<OperationCanceledException>())!;
        await Assert.That(cancelled.CancellationToken).IsEqualTo(cancellation.Token);
    }

    private static IndexEntry Index(string key) => new(s_workspace, key, "T", "d");

    private static Guid Dossier(int number) => new($"60000000-0000-0000-0000-{number:D12}");

    private static StoredList<CatalogIndexKey?, IndexEntry> Indexes(params IndexEntry[] entries) =>
        new(entries, static index => new CatalogIndexKey(index.WorkspaceId, index.ShortKey), s_indexOrder);

    private static StoredList<Guid?, IndexWorkspace> Workspaces(params IndexWorkspace[] entries) =>
        new(entries, static workspace => workspace.Id, Comparer<Guid?>.Default);

    private static StoredList<string?, IndexDocument> Documents(params IndexDocument[] entries) =>
        new(entries, static document => document.Id, StringComparer.Ordinal);

    private static StoredList<Guid?, IndexFolder> Folders(params IndexFolder[] entries) =>
        new(entries, static folder => folder.Id, Comparer<Guid?>.Default);

    private static StoredList<Guid?, DossierEntry> Dossiers(params DossierEntry[] entries) =>
        new(entries, static dossier => dossier.Id, Comparer<Guid?>.Default);

    private static IndexPageRequest Page(string maxBytes, string? after = null) => IndexPageRequest.Read([maxBytes], after is null ? [] : [after]);

    private static int Bytes<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web).Length;

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, JsonSerializerOptions.Web);

    private static string Describe(IEnumerable<string> first, IEnumerable<string> second) => $"{string.Join(',', first)}|{string.Join(',', second)}";

    // Follows the cursors from the first page to the last. A list that does not end within fifty pages fails the test
    // that walks it, by the page it then lacks.
    private static async Task<List<string>> WalkAsync<TPage>(Func<string?, Task<TPage>> cut, Func<TPage, (string Content, string? Next)> read)
    {
        List<string> pages = [];
        string? after = null;
        for (int number = 0; number < 50; number++)
        {
            (string content, string? next) = read(await cut(after));
            pages.Add($"{content}|{(next is null ? "end" : "more")}");
            if (next is null)
            {
                break;
            }

            after = next;
        }

        return pages;
    }

    /// <summary>
    /// Reads the first page of a list and the page that its cursor names.
    /// </summary>
    /// <typeparam name="TPage">The page of the list.</typeparam>
    /// <param name="cut">Reads the page behind a cursor, or the first page for none.</param>
    /// <param name="next">The cursor of a page.</param>
    /// <returns>The two pages.</returns>
    private static async Task<(TPage First, TPage Second)> TwoPagesAsync<TPage>(Func<string?, Task<TPage>> cut, Func<TPage, string?> next)
    {
        TPage first = await cut(null);
        return (first, await cut(next(first)));
    }

    // Walks the list at every size from one byte up to a size, and writes every page it gives with its size.
    private static async Task<List<string>> EverySizeAsync<TPage>(int largest, Func<IndexPageRequest, Task<TPage>> cut, Func<TPage, string?> next)
    {
        List<string> pages = [];
        for (int maxBytes = 1; maxBytes <= largest; maxBytes++)
        {
            string size = maxBytes.ToString(System.Globalization.CultureInfo.InvariantCulture);
            List<string> walked = await WalkAsync(after => cut(Page(size, after)), page => (Json(page), next(page)));
            pages.AddRange(walked.Select(page => $"{size}: {page}"));
        }

        return pages;
    }
}
