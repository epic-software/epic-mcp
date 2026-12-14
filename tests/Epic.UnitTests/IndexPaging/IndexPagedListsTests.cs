using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Lists;
using Epic.Testing;

namespace Epic.UnitTests.IndexPaging;

/// <summary>
/// Checks the use case that reads the lists of the indexes one page at a time from the storage: that a walk over the
/// pages gives every entry once in the order of the keys, that a missing index and a malformed cursor are refused, and
/// that every read is bound to the workspace and the account of the call and carries its token.
/// </summary>
public sealed class IndexPagedListsTests
{
    private const string Key = "research";
    private const string OtherKey = "other";
    private const string Actor = "reviewer-17";
    private const string Refusal = "The list cannot be continued from this place. Read it again from the start.";

    private static readonly Guid s_workspace = new("70000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_otherWorkspace = new("70000000-0000-0000-0000-0000000000a2");
    private static readonly Guid s_sources = new("70000000-0000-0000-0000-0000000000b1");
    private static readonly Guid s_notes = new("70000000-0000-0000-0000-0000000000b2");
    private static readonly Guid s_elsewhere = new("70000000-0000-0000-0000-0000000000b3");
    private static readonly Guid s_firstDossier = new("70000000-0000-0000-0000-0000000000c1");
    private static readonly Guid s_secondDossier = new("70000000-0000-0000-0000-0000000000c2");
    private static readonly Guid s_otherDossier = new("70000000-0000-0000-0000-0000000000c3");

    private readonly IndexMemoryStorage _storage = new();

    private readonly MemoryCatalogReader _catalog = new(
        [new(s_otherWorkspace, "field", "Field work"), new(s_workspace, "lab", "Laboratory")],
        [new(s_otherWorkspace, "k1", "Alpha", ""), new(s_workspace, "k2", "Beta", ""), new(s_workspace, "k1", "Zeta", "")]);

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_WalkInPagesOfOneByte_GivesTheIndexesByWorkspaceAndKeyThenTheWorkspacesById()
    {
        // Arrange
        var sut = new IndexPagedLists(_storage, _catalog);

        // Act
        List<string> pages = await WalkAsync(after => sut.CatalogAsync(Page("1", after), CancellationToken.None),
            static page => (Describe(page.Indexes.Select(static index => $"{index.WorkspaceId.ToString("D")[^2..]}.{index.ShortKey}"),
                page.Workspaces.Select(static workspace => workspace.Code)), page.Next));

        // Assert
        await Assert.That(pages).IsEquivalentTo(["a1.k1||more", "a1.k2||more", "a2.k1||more", "|lab|more", "|field|end"],
            CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task SourcesAsync_WalkInPagesOfOneByte_GivesEveryDocumentThenEveryFolderOnceInKeyOrder()
    {
        // Arrange
        WithSources();
        var sut = new IndexPagedLists(_storage, _catalog);

        // Act
        List<string> pages = await WalkAsync(after => sut.SourcesAsync(s_workspace, Key, Page("1", after), CancellationToken.None),
            static page => (Describe(page.Documents.Select(static document => document.Id), page.Folders.Select(static folder => folder.Name)), page.Next));

        // Assert
        await Assert.That(pages).IsEquivalentTo(["0123abca||more", "0123abcb||more", "0123abcc||more", "|Sources|more", "|Notes|end"],
            CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task DossiersAsync_WalkInPagesOfOneByte_GivesEveryDossierOnceInKeyOrderWithTheTitleOfItsHead()
    {
        // Arrange
        WithDossiers();
        var sut = new IndexPagedLists(_storage, _catalog);

        // Act
        List<string> pages = await WalkAsync(after => sut.DossiersAsync(s_workspace, Key, Page("1", after), CancellationToken.None),
            static page => (Describe(page.Dossiers.Select(static dossier => dossier.Title), []), page.Next));

        // Assert
        await Assert.That(pages).IsEquivalentTo(["Zeta||more", "Beta||end"], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_PageAfterACursor_StartsBehindIt()
    {
        // Arrange
        var sut = new IndexPagedLists(_storage, _catalog);

        // Act
        IndexCatalogPage page = await sut.CatalogAsync(Page("4096", "i.70000000-0000-0000-0000-0000000000a1.k2"), CancellationToken.None);

        // Assert
        await Assert.That((Describe(page.Indexes.Select(static index => index.Title), page.Workspaces.Select(static workspace => workspace.Code)), page.Next))
            .IsEqualTo(("Alpha|lab,field", (string?)null));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task SourcesAsync_PageAfterACursor_StartsBehindIt()
    {
        // Arrange
        WithSources();
        var sut = new IndexPagedLists(_storage, _catalog);

        // Act
        IndexSourcesPage page = await sut.SourcesAsync(s_workspace, Key, Page("4096", "d.0123abcb"), CancellationToken.None);

        // Assert
        await Assert.That((Describe(page.Documents.Select(static document => document.Id), page.Folders.Select(static folder => folder.Name)), page.Next))
            .IsEqualTo(("0123abcc|Sources,Notes", (string?)null));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task DossiersAsync_PageAfterACursor_StartsBehindIt()
    {
        // Arrange
        WithDossiers();
        var sut = new IndexPagedLists(_storage, _catalog);

        // Act
        IndexDossiersPage page = await sut.DossiersAsync(s_workspace, Key, Page("4096", "o.70000000-0000-0000-0000-0000000000c1"), CancellationToken.None);

        // Assert
        await Assert.That((Describe(page.Dossiers.Select(static dossier => dossier.Title), []), page.Next)).IsEqualTo(("Beta|", (string?)null));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments(null)]
    [Arguments("d.0123abca")]
    [Arguments("d.")]
    public async Task SourcesAsync_IndexThatDoesNotExist_IsRefusedAsNotFoundBeforeTheCursorIsRead(string? after)
    {
        // Arrange
        WithSources();
        var sut = new IndexPagedLists(_storage, _catalog);

        // Act
        Func<Task> act = () => sut.SourcesAsync(s_workspace, "absent", Page("4096", after), CancellationToken.None);

        // Assert
        IndexNotFoundException refusal = (await Assert.That(act).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(refusal.Message).IsEqualTo("Choose an index in this workspace.");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments(null)]
    [Arguments("o.70000000-0000-0000-0000-0000000000c1")]
    [Arguments("o.not-a-guid")]
    public async Task DossiersAsync_IndexThatDoesNotExist_IsRefusedAsNotFoundBeforeTheCursorIsRead(string? after)
    {
        // Arrange
        WithDossiers();
        var sut = new IndexPagedLists(_storage, _catalog);

        // Act
        Func<Task> act = () => sut.DossiersAsync(s_workspace, "absent", Page("4096", after), CancellationToken.None);

        // Assert
        IndexNotFoundException refusal = (await Assert.That(act).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(refusal.Message).IsEqualTo("Choose an index in this workspace.");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_MalformedCursor_IsRefusedAsTheValueOfAfter()
    {
        // Arrange
        var sut = new IndexPagedLists(_storage, _catalog);

        // Act
        Func<Task> act = () => sut.CatalogAsync(Page("4096", "x"), CancellationToken.None);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((refusal.Message, refusal.Member)).IsEqualTo((Refusal, "after"));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task SourcesAsync_MalformedCursor_IsRefusedAsTheValueOfAfter()
    {
        // Arrange
        WithSources();
        var sut = new IndexPagedLists(_storage, _catalog);

        // Act
        Func<Task> act = () => sut.SourcesAsync(s_workspace, Key, Page("4096", "d."), CancellationToken.None);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((refusal.Message, refusal.Member)).IsEqualTo((Refusal, "after"));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task DossiersAsync_MalformedCursor_IsRefusedAsTheValueOfAfter()
    {
        // Arrange
        WithDossiers();
        var sut = new IndexPagedLists(_storage, _catalog);

        // Act
        Func<Task> act = () => sut.DossiersAsync(s_workspace, Key, Page("4096", "o.not-a-guid"), CancellationToken.None);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((refusal.Message, refusal.Member)).IsEqualTo((Refusal, "after"));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments(null)]
    [Arguments(Actor)]
    public async Task SourcesAsync_PageOfAnIndex_ReadsInTheWorkspaceOfTheCallAsTheAccountOfTheActor(string? actor)
    {
        // Arrange
        WithSources();
        var sut = new IndexPagedLists(_storage, _catalog, actor is null ? null : new FixedIndexActor(actor));

        // Act
        await sut.SourcesAsync(s_workspace, Key, Page("4096"), CancellationToken.None);

        // Assert
        await Assert.That(_storage.Scopes).IsEquivalentTo([new IndexScope(s_workspace, actor)], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments(null)]
    [Arguments(Actor)]
    public async Task DossiersAsync_PageOfAnIndex_ReadsInTheWorkspaceOfTheCallAsTheAccountOfTheActor(string? actor)
    {
        // Arrange
        WithDossiers();
        var sut = new IndexPagedLists(_storage, _catalog, actor is null ? null : new FixedIndexActor(actor));

        // Act
        await sut.DossiersAsync(s_workspace, Key, Page("4096"), CancellationToken.None);

        // Assert
        await Assert.That(_storage.Scopes).IsEquivalentTo([new IndexScope(s_workspace, actor)], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_TokenOfTheCaller_ReachesEveryReadOfTheCatalogReader()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var sut = new IndexPagedLists(_storage, _catalog);

        // Act
        await sut.CatalogAsync(Page("4096"), cancellation.Token);

        // Assert
        await Assert.That(_catalog.Tokens.Distinct()).IsEquivalentTo([cancellation.Token], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task SourcesAsync_TokenOfTheCaller_ReachesTheReadAndEveryPagedReadOfTheRepositories()
    {
        // Arrange
        WithSources();
        using var cancellation = new CancellationTokenSource();
        var work = new TokenRecordingUnitOfWork(_storage);
        var sut = new IndexPagedLists(work, _catalog);
        (string, CancellationToken)[] expected =
        [
            ("ReadAsync", cancellation.Token), ("IndexRepository.FindAsync", cancellation.Token),
            ("IndexDocumentRepository.ListAsync", cancellation.Token), ("IndexFolderRepository.ListAsync", cancellation.Token)
        ];

        // Act
        await sut.SourcesAsync(s_workspace, Key, Page("4096"), cancellation.Token);

        // Assert
        await Assert.That(work.Calls).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task DossiersAsync_TokenOfTheCaller_ReachesTheReadAndEveryPagedReadOfTheRepositories()
    {
        // Arrange
        WithDossiers();
        using var cancellation = new CancellationTokenSource();
        var work = new TokenRecordingUnitOfWork(_storage);
        var sut = new IndexPagedLists(work, _catalog);
        (string, CancellationToken)[] expected =
        [
            ("ReadAsync", cancellation.Token), ("IndexRepository.FindAsync", cancellation.Token),
            ("DossierRepository.ListHeadsAsync", cancellation.Token)
        ];

        // Act
        await sut.DossiersAsync(s_workspace, Key, Page("4096"), cancellation.Token);

        // Assert
        await Assert.That(work.Calls).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_NoRequest_IsRefusedAsANullArgument()
    {
        // Arrange
        var sut = new IndexPagedLists(_storage, _catalog);

        // Act
        Func<Task> act = () => sut.CatalogAsync(null!, CancellationToken.None);

        // Assert
        ArgumentNullException refusal = (await Assert.That(act).ThrowsExactly<ArgumentNullException>())!;
        await Assert.That(refusal.ParamName).IsEqualTo("request");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task SourcesAsync_NoRequest_IsRefusedAsANullArgument()
    {
        // Arrange
        WithSources();
        var sut = new IndexPagedLists(_storage, _catalog);

        // Act
        Func<Task> act = () => sut.SourcesAsync(s_workspace, Key, null!, CancellationToken.None);

        // Assert
        ArgumentNullException refusal = (await Assert.That(act).ThrowsExactly<ArgumentNullException>())!;
        await Assert.That(refusal.ParamName).IsEqualTo("request");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task DossiersAsync_NoRequest_IsRefusedAsANullArgument()
    {
        // Arrange
        WithDossiers();
        var sut = new IndexPagedLists(_storage, _catalog);

        // Act
        Func<Task> act = () => sut.DossiersAsync(s_workspace, Key, null!, CancellationToken.None);

        // Assert
        ArgumentNullException refusal = (await Assert.That(act).ThrowsExactly<ArgumentNullException>())!;
        await Assert.That(refusal.ParamName).IsEqualTo("request");
    }

    /// <summary>
    /// Asks for a page of a size, behind a cursor or from the start.
    /// </summary>
    /// <param name="maxBytes">The size, as a request writes it.</param>
    /// <param name="after">The cursor, or <see langword="null"/> for the first page.</param>
    /// <returns>The request.</returns>
    private static IndexPageRequest Page(string maxBytes, string? after = null) => IndexPageRequest.Read([maxBytes], after is null ? [] : [after]);

    /// <summary>
    /// Writes the entries of the two lists of a page.
    /// </summary>
    /// <param name="first">What names each entry of the first list.</param>
    /// <param name="second">What names each entry of the second list.</param>
    /// <returns>The names of each list, joined by commas, and the two lists joined by a bar.</returns>
    private static string Describe(IEnumerable<string> first, IEnumerable<string> second) => $"{string.Join(',', first)}|{string.Join(',', second)}";

    /// <summary>
    /// Follows the cursors from the first page to the last. A list that does not end within fifty pages fails the test
    /// that walks it, by the pages it then has too many.
    /// </summary>
    /// <typeparam name="TPage">The page of the list.</typeparam>
    /// <param name="read">Reads the page behind a cursor.</param>
    /// <param name="describe">Writes a page and names its cursor.</param>
    /// <returns>Each page as written, followed by whether another page follows.</returns>
    private static async Task<List<string>> WalkAsync<TPage>(Func<string?, Task<TPage>> read, Func<TPage, (string Content, string? Next)> describe)
    {
        List<string> pages = [];
        string? after = null;
        for (int number = 0; number < 50; number++)
        {
            (string content, string? next) = describe(await read(after));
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
    /// Keeps the index of the tests with three documents and two folders whose key order differs from their title and
    /// name order, beside another index with a folder and a document of its own.
    /// </summary>
    private void WithSources()
    {
        _storage.AddIndex(new(s_workspace, Key, "Research", ""));
        _storage.AddIndex(new(s_workspace, OtherKey, "Other", ""));
        _storage.AddFolder(Key, s_notes, "Notes");
        _storage.AddFolder(Key, s_sources, "Sources");
        _storage.AddFolder(OtherKey, s_elsewhere, "Elsewhere");
        _storage.AddDocument(Key, new(new("0123abcc", s_sources, "Alpha", "", 10, "c.md"), "digest c"));
        _storage.AddDocument(Key, new(new("0123abca", s_notes, "Zeta", "", 20, "a.md"), "digest a"));
        _storage.AddDocument(Key, new(new("0123abcb", s_sources, "Mu", "", 30, "b.md"), "digest b"));
        _storage.AddDocument(OtherKey, new(new("0123abc0", s_elsewhere, "Elsewhere", "", 40, "e.md"), "digest e"));
    }

    /// <summary>
    /// Keeps the index of the tests with two dossiers, the first of which has a second revision under another title,
    /// beside another index with a dossier of its own.
    /// </summary>
    private void WithDossiers()
    {
        _storage.AddIndex(new(s_workspace, Key, "Research", ""));
        _storage.AddIndex(new(s_workspace, OtherKey, "Other", ""));
        _storage.AddRevision(Key, new(s_secondDossier, new("70000000-0000-0000-0000-0000000000d2"), "Beta", ""), 1, "hash of beta");
        _storage.AddRevision(Key, new(s_firstDossier, new("70000000-0000-0000-0000-0000000000d1"), "Old title", ""), 1, "hash of the first");
        _storage.AddRevision(Key, new(s_firstDossier, new("70000000-0000-0000-0000-0000000000d3"), "Zeta", ""), 2, "hash of the second");
        _storage.AddRevision(OtherKey, new(s_otherDossier, new("70000000-0000-0000-0000-0000000000d4"), "Elsewhere", ""), 1, "hash of elsewhere");
    }
}
