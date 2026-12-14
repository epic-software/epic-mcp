using System.Text;
using System.Text.Json;
using Epic.Index;
using Epic.Index.Data.Remote.Api;
using Epic.Index.Domain;
using Epic.Index.Lists;
using Epic.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host, how the list operations of connected mode read a list that a host answers in
/// pages: which page they ask for next, how they join the pages, what they report on the way, and where they stop
/// reading a host that does not end its list or takes too long over it.
/// </summary>
public sealed class RemoteIndexPagingTests
{
    private const string Catalog = "https://epic.test/api/index/catalog";
    private const string Workspace = """{"id":"40000000-0000-0000-0000-0000000000a1","code":"lab","name":"Laboratory"}""";
    private const string TenMebibytes = "10485760";
    private const string Folder = """{"id":"40000000-0000-0000-0000-0000000000a2","workspaceId":"40000000-0000-0000-0000-0000000000a1","indexKey":"research","name":"Sources"}""";
    private const string Document = """{"id":"0123abcd","folderId":"40000000-0000-0000-0000-0000000000a2","title":"Evidence","description":"What was seen","size":10,"originalFileName":"evidence.md"}""";
    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000a1");

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_AnswerInThreePages_AsksForEachPageAfterTheCursorOfTheOneBefore(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost()
            .Answer(200, CatalogPage("", Entry("one"), "\"i.one two&after=x\""))
            .Answer(200, CatalogPage("", Entry("two"), "\"w/é?#\""))
            .Answer(200, CatalogPage(Workspace, "", "null"));
        await using var index = new ConnectedIndex(host);

        // Act
        await index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That(host.Requests.Select(static request => request.Address.AbsoluteUri)).IsEquivalentTo([
            $"{Catalog}?maxBytes=4194304",
            $"{Catalog}?maxBytes=4194304&after=i.one%20two%26after%3Dx",
            $"{Catalog}?maxBytes=4194304&after=w%2F%C3%A9%3F%23"]);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_AnswerInThreePages_RestoresDisplayOrderAfterJoining(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost()
            .Answer(200, CatalogPage("", Entry("two"), "\"c1\""))
            .Answer(200, CatalogPage("", Entry("one"), "\"c2\""))
            .Answer(200, CatalogPage(Workspace, "", "null"));
        await using var index = new ConnectedIndex(host);

        // Act
        IndexCatalog catalog = await index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That(JsonSerializer.Serialize(catalog, JsonSerializerOptions.Web))
            .IsEqualTo($$"""{"workspaces":[{{Workspace}}],"indexes":[{{Entry("one")}},{{Entry("two")}}]}""");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task SourcesAsync_IdentityOrderDiffersFromTitleOrder_SortsAfterTheLastPage(CancellationToken cancellationToken)
    {
        // Arrange
        string earlier = Document.Replace("0123abcd", "4567efab", StringComparison.Ordinal).Replace("Evidence", "Alpha", StringComparison.Ordinal);
        ScriptedHost host = new ScriptedHost()
            .Answer(200, $$"""{"folders":[],"documents":[{{Document}}],"next":"d.0123abcd"}""")
            .Answer(200, $$"""{"folders":[{{Folder}}],"documents":[{{earlier}}]}""");
        await using var index = new ConnectedIndex(host);

        // Act
        IndexSources sources = await index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        await Assert.That(sources.Documents.Select(static document => document.Title)).IsEquivalentTo(["Alpha", "Evidence"], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task SourcesAsync_AnswerInTwoPages_JoinsDocumentsAndFolders(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost()
            .Answer(200, $$"""{"folders":[],"documents":[{{Document}}],"next":"d.0123abcd"}""")
            .Answer(200, $$"""{"folders":[{{Folder}}],"documents":[]}""");
        await using var index = new ConnectedIndex(host);

        // Act
        IndexSources sources = await index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        await Assert.That(JsonSerializer.Serialize(sources, JsonSerializerOptions.Web))
            .IsEqualTo($$"""{"folders":[{{Folder}}],"documents":[{{Document}}]}""");
    }

    /// <summary>
    /// A host may cut its pages in the order of the keys of its storage. Local Epic lists the indexes by title, then by
    /// key, and the workspaces by name, then by ID, as a local read does.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_PagesInAnotherOrderThanALocalRead_ListsTheEntriesInTheOrderOfALocalRead(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost()
            .Answer(200, CatalogPage("", $"{IndexIn("a1", "k3", "Mu")},{IndexIn("a1", "k1", "Zeta")}", "\"c1\""))
            .Answer(200, CatalogPage($"{WorkspaceNamed("a3", "Field")},{WorkspaceNamed("a1", "Laboratory")},{WorkspaceNamed("a2", "Field")}",
                IndexIn("a2", "k2", "Mu"), "null"));
        await using var index = new ConnectedIndex(host);

        // Act
        IndexCatalog catalog = await index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That(JsonSerializer.Serialize(catalog, JsonSerializerOptions.Web)).IsEqualTo(
            $$"""{"workspaces":[{{WorkspaceNamed("a2", "Field")}},{{WorkspaceNamed("a3", "Field")}},{{WorkspaceNamed("a1", "Laboratory")}}],"indexes":[{{IndexIn("a2", "k2", "Mu")}},{{IndexIn("a1", "k3", "Mu")}},{{IndexIn("a1", "k1", "Zeta")}}]}""");
    }

    /// <summary>
    /// A host may cut its pages in the order of the keys of its storage. Local Epic lists the folders by name, then by
    /// ID, and the documents by title, then by ID, as a local read does.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task SourcesAsync_PagesInAnotherOrderThanALocalRead_ListsTheEntriesInTheOrderOfALocalRead(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost()
            .Answer(200, $$"""{"folders":[],"documents":[{{DocumentTitled("0123abcc", "Mu")}},{{DocumentTitled("0123abca", "Zeta")}}],"next":"d.0123abca"}""")
            .Answer(200, $$"""{"folders":[{{Folder}},{{FolderNamed("b3", "Archive")}}],"documents":[{{DocumentTitled("0123abcb", "Mu")}}]}""");
        await using var index = new ConnectedIndex(host);

        // Act
        IndexSources sources = await index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        await Assert.That(JsonSerializer.Serialize(sources, JsonSerializerOptions.Web)).IsEqualTo(
            $$"""{"folders":[{{FolderNamed("b3", "Archive")}},{{Folder}}],"documents":[{{DocumentTitled("0123abcb", "Mu")}},{{DocumentTitled("0123abcc", "Mu")}},{{DocumentTitled("0123abca", "Zeta")}}]}""");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task SourcesAsync_AnswerInTwoPages_AsksForBothPagesUnderTheIndex(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost()
            .Answer(200, $$"""{"folders":[],"documents":[{{Document}}],"next":"d.0123abcd"}""")
            .Answer(200, $$"""{"folders":[{{Folder}}],"documents":[]}""");
        await using var index = new ConnectedIndex(host);

        // Act
        await index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        await Assert.That(host.Requests.Select(static request => request.Address.PathAndQuery)).IsEquivalentTo([
            "/api/index/40000000-0000-0000-0000-0000000000a1/research/sources?maxBytes=4194304",
            "/api/index/40000000-0000-0000-0000-0000000000a1/research/sources?maxBytes=4194304&after=d.0123abcd"]);
    }

    /// <summary>
    /// A page counts as holding an entry whichever of its two lists holds it, so a page of workspaces alone or of
    /// folders alone that names a next page is followed.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_PageOfWorkspacesAloneThatNamesANextPage_IsFollowed(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, CatalogPage(Workspace, "", "\"c1\"")).Answer(200, CatalogPage("", Entry("one"), "null"));
        await using var index = new ConnectedIndex(host);

        // Act
        IndexCatalog catalog = await index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That((catalog.Workspaces.Count, catalog.Indexes.Count, host.Requests.Count)).IsEqualTo((1, 1, 2));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task SourcesAsync_PageOfFoldersAloneThatNamesANextPage_IsFollowed(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost()
            .Answer(200, $$"""{"folders":[{{Folder}}],"documents":[],"next":"c1"}""")
            .Answer(200, $$"""{"folders":[],"documents":[{{Document}}],"next":null}""");
        await using var index = new ConnectedIndex(host);

        // Act
        IndexSources sources = await index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        await Assert.That((sources.Folders.Count, sources.Documents.Count, host.Requests.Count)).IsEqualTo((1, 1, 2));
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments("""{"folders":[null],"documents":[]}""")]
    [Arguments("""{"folders":[],"documents":[null]}""")]
    [Arguments("""{"folders":[],"documents":[null],"next":"c1"}""")]
    public async Task SourcesAsync_PageWithAnEntryThatIsNull_IsUnavailable(string page, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, page);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    /// <summary>
    /// A host that names a cursor it named before would lead local Epic round the same pages for as long as their
    /// sizes allow. It is not followed.
    /// </summary>
    /// <param name="cursors">The cursors that the pages name, in order.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments("c1,c1")]
    [Arguments("c1,c2,c3,c1")]
    public async Task CatalogAsync_PageThatNamesACursorThatAnEarlierPageNamed_IsUnavailableAndNothingMoreIsAsked(string cursors,
        CancellationToken cancellationToken)
    {
        // Arrange
        string[] named = cursors.Split(',');
        var host = new ScriptedHost();
        foreach (string cursor in named.Append("c9").Append("c10"))
        {
            host.Answer(200, CatalogPage("", Entry("one"), $"\"{cursor}\""));
        }

        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
        await Assert.That(host.Requests.Count).IsEqualTo(named.Length);
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task CatalogAsync_ListInAsManyPagesAsLocalEpicFollows_IsRead(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = SmallPages(withNext: 999, last: true);
        await using var index = new ConnectedIndex(host);

        // Act
        IndexCatalog catalog = await index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That((catalog.Indexes.Count, host.Requests.Count)).IsEqualTo((1000, 1000));
    }

    /// <summary>
    /// Small pages with a new cursor each stay far below the bound on the bytes of a list, so the number of pages
    /// has a bound of its own.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task CatalogAsync_ListInMorePagesThanLocalEpicFollows_IsUnavailableAndTheHostIsNotAskedFurther(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = SmallPages(withNext: 1005, last: false);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.Message).Contains("1000 pages");
        await Assert.That(host.Requests.Count).IsEqualTo(1000);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_AnotherPageSizeAtRegistration_AsksTheHostForThatSize(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, CatalogPage("", Entry("one"), "\"c1\"")).Answer(200, CatalogPage(Workspace, "", "null"));
        await using var index = new ConnectedIndex(host, pageBytes: 1);

        // Act
        await index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That(host.Requests.Select(static request => request.Address.Query)).IsEquivalentTo(["?maxBytes=1", "?maxBytes=1&after=c1"]);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_CursorOfTheLongestLength_IsFollowed(CancellationToken cancellationToken)
    {
        // Arrange
        string cursor = new('c', 256);
        ScriptedHost host = new ScriptedHost().Answer(200, CatalogPage("", Entry("one"), $"\"{cursor}\"")).Answer(200, CatalogPage(Workspace, "", "null"));
        await using var index = new ConnectedIndex(host);

        // Act
        IndexCatalog catalog = await index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That((catalog.Indexes.Count, catalog.Workspaces.Count, host.Requests[^1].Address.Query))
            .IsEqualTo((1, 1, $"?maxBytes=4194304&after={cursor}"));
    }

    /// <summary>
    /// A host that names a next page without having given an entry, or names it with a cursor that local Epic does
    /// not send back, is not followed: the list is unavailable after that one answer.
    /// </summary>
    /// <param name="entries">The indexes of the page.</param>
    /// <param name="cursorLength">The length of the cursor the page names.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments(0, 2)]
    [Arguments(1, 0)]
    [Arguments(1, 257)]
    public async Task CatalogAsync_PageThatCannotBeFollowed_IsUnavailableAndNothingMoreIsAsked(int entries, int cursorLength,
        CancellationToken cancellationToken)
    {
        // Arrange
        string page = CatalogPage("", entries == 0 ? "" : Entry("one"), $"\"{new string('c', cursorLength)}\"");
        ScriptedHost host = new ScriptedHost().Answer(200, page).Answer(200, CatalogPage(Workspace, "", "null"));
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
        await Assert.That(host.Requests.Count).IsEqualTo(1);
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments("5")]
    [Arguments("{}")]
    [Arguments("[\"c1\"]")]
    public async Task CatalogAsync_NextThatIsNotText_IsUnavailable(string next, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, CatalogPage("", Entry("one"), next));
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task CatalogAsync_PagesOfExactlyTheBoundTogether_AreRead(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = PagesOfTenMebibytes(withNext: 9, last: true);
        await using var index = new ConnectedIndex(host);

        // Act
        IndexCatalog catalog = await index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That((catalog.Indexes.Count, host.Requests.Count)).IsEqualTo((10, 10));
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task CatalogAsync_PagesAboveTheBoundTogether_AreUnavailableAndTheHostIsNotAskedFurther(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = PagesOfTenMebibytes(withNext: 12, last: false);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.Message).Contains("100 MiB");
        await Assert.That(host.Requests.Count).IsEqualTo(11);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_HostRefusesTheCursorOfALaterPage_ReportsTheRefusalOfTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, CatalogPage("", Entry("one"), "\"c1\""))
            .Answer(400, """{"code":"Validation","failure":"Validation","message":"The list cannot be continued from this place.","writeOutcome":null}""");
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Message).IsEqualTo("The list cannot be continued from this place.");
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_AnswerInThreePages_ReportsEveryPageWithTheEntriesReadSoFar(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost()
            .Answer(200, CatalogPage("", Entry("one") + "," + Entry("two"), "\"c1\""))
            .Answer(200, CatalogPage("", Entry("three"), "\"c2\""))
            .Answer(200, CatalogPage(Workspace, "", "null"));
        await using var index = new ConnectedIndex(host);
        var reports = new Reports();

        // Act
        await index.Catalogs.CatalogAsync(reports, cancellationToken);

        // Assert
        await Assert.That(reports.Seen).IsEquivalentTo([new IndexListProgress(1, 2), new IndexListProgress(2, 3), new IndexListProgress(3, 4)]);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task SourcesAsync_AnswerInTwoPages_ReportsEveryPageWithTheEntriesReadSoFar(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost()
            .Answer(200, $$"""{"folders":[],"documents":[{{Document}}],"next":"d.0123abcd"}""")
            .Answer(200, $$"""{"folders":[{{Folder}}],"documents":[],"next":null}""");
        await using var index = new ConnectedIndex(host);
        var reports = new Reports();

        // Act
        await index.Catalogs.SourcesAsync(s_workspace, "research", reports, cancellationToken);

        // Assert
        await Assert.That(reports.Seen).IsEquivalentTo([new IndexListProgress(1, 1), new IndexListProgress(2, 2)]);
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_TimeForAListIsUpBetweenTwoPages_IsUnavailableAndTheNextPageIsNotAskedFor(CancellationToken cancellationToken)
    {
        // Arrange
        var clock = new FakeTimeProvider();
        ScriptedHost host = new ScriptedHost().Answer(200, CatalogPage("", Entry("one"), "\"c1\""))
            .Answer(200, CatalogPage(Workspace, "", "null"));
        await using var index = new ConnectedIndex(host, clock: clock);
        var reports = new Reports(() => clock.Advance(IndexApi.MaximumListTime));

        // Act
        Func<Task> act = () => index.Catalogs.CatalogAsync(reports, cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That((failure.Message, host.Requests.Count)).IsEqualTo(
            ("The host took longer than 5 minutes to give this list, so local Epic stopped reading it. Try again later.", 1));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_TimeForAListIsUpWhileAPageIsUnderWay_GivesThatPageUpAndIsUnavailable(CancellationToken cancellationToken)
    {
        // Arrange
        var clock = new FakeTimeProvider();
        ScriptedHost host = new ScriptedHost().Answer(200, CatalogPage("", Entry("one"), "\"c1\""))
            .Answer(async (_, cancelled) =>
            {
                clock.Advance(IndexApi.MaximumListTime);
                await Task.Delay(Timeout.InfiniteTimeSpan, cancelled);
                throw new InvalidOperationException("The wait ended without a cancellation.");
            });
        await using var index = new ConnectedIndex(host, clock: clock);

        // Act
        Func<Task> act = () => index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That((failure.Message, host.Requests.Count)).IsEqualTo(
            ("The host took longer than 5 minutes to give this list, so local Epic stopped reading it. Try again later.", 2));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_PagesThatTakeJustLessThanTheTimeForAList_AreRead(CancellationToken cancellationToken)
    {
        // Arrange
        var clock = new FakeTimeProvider();
        ScriptedHost host = new ScriptedHost().Answer(200, CatalogPage("", Entry("one"), "\"c1\""))
            .Answer(200, CatalogPage(Workspace, "", "null"));
        await using var index = new ConnectedIndex(host, clock: clock);
        var reports = new Reports(() => clock.Advance(IndexApi.MaximumListTime - TimeSpan.FromTicks(1)));

        // Act
        IndexCatalog catalog = await index.Catalogs.CatalogAsync(reports, cancellationToken);

        // Assert
        await Assert.That((catalog.Indexes.Count, catalog.Workspaces.Count, host.Requests.Count)).IsEqualTo((1, 1, 2));
    }

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task CatalogAsync_CallerCancelsWhileAPageIsUnderWay_EndsWithTheCancellationAndNotAsAFailureOfTheHost(
        CancellationToken cancellationToken)
    {
        // Arrange
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ScriptedHost host = new ScriptedHost().Answer(async (_, cancelled) =>
        {
            await caller.CancelAsync();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancelled);
            throw new InvalidOperationException("The wait ended without a cancellation.");
        });
        await using var index = new ConnectedIndex(host, clock: new FakeTimeProvider());

        // Act
        Func<Task> act = () => index.Catalogs.CatalogAsync(caller.Token);

        // Assert
        OperationCanceledException cancelled = (await Assert.That(act).ThrowsExactly<OperationCanceledException>())!;
        await Assert.That(cancelled.CancellationToken).IsEqualTo(caller.Token);
    }

    private static string Entry(string key) =>
        $$"""{"workspaceId":"40000000-0000-0000-0000-0000000000a1","shortKey":"{{key}}","title":"Research","description":"Notes"}""";

    // An index of the workspace whose ID ends in the given digits.
    private static string IndexIn(string workspace, string key, string title) =>
        $$"""{"workspaceId":"40000000-0000-0000-0000-0000000000{{workspace}}","shortKey":"{{key}}","title":"{{title}}","description":"Notes"}""";

    private static string WorkspaceNamed(string id, string name) =>
        $$"""{"id":"40000000-0000-0000-0000-0000000000{{id}}","code":"code-{{id}}","name":"{{name}}"}""";

    private static string FolderNamed(string id, string name) =>
        $$"""{"id":"40000000-0000-0000-0000-0000000000{{id}}","workspaceId":"40000000-0000-0000-0000-0000000000a1","indexKey":"research","name":"{{name}}"}""";

    // A document in the folder of Folder.
    private static string DocumentTitled(string id, string title) =>
        $$"""{"id":"{{id}}","folderId":"40000000-0000-0000-0000-0000000000a2","title":"{{title}}","description":"What was seen","size":10,"originalFileName":"evidence.md"}""";

    private static string CatalogPage(string workspaces, string indexes, string next) =>
        $$"""{"workspaces":[{{workspaces}}],"indexes":[{{indexes}}],"next":{{next}}}""";

    // Pages of one index each, every page with a cursor of its own.
    private static ScriptedHost SmallPages(int withNext, bool last)
    {
        var host = new ScriptedHost();
        for (int number = 0; number < withNext; number++)
        {
            host.Answer(200, CatalogPage("", Entry("one"), $"\"c{number}\""));
        }

        return last ? host.Answer(200, CatalogPage("", Entry("one"), "null")) : host;
    }

    // Pages of 10 MiB each, one index a page, filled up with the white space that JSON allows. Ten of them are 100 MiB.
    private static ScriptedHost PagesOfTenMebibytes(int withNext, bool last)
    {
        int size = int.Parse(TenMebibytes, System.Globalization.CultureInfo.InvariantCulture);
        byte[] Page(string next)
        {
            byte[] text = Encoding.UTF8.GetBytes(CatalogPage("", Entry("one"), next));
            byte[] page = new byte[size];
            Array.Fill(page, (byte)' ');
            text.CopyTo(page, 0);
            return page;
        }

        var host = new ScriptedHost();
        for (int number = 0; number < withNext; number++)
        {
            // Every page names a cursor of its own, as a host does that moves on through its list.
            host.Answer(200, Page($"\"c{number}\""), "application/json; charset=utf-8");
        }

        return last ? host.Answer(200, Page("null"), "application/json; charset=utf-8") : host;
    }

    // Keeps every report on the calling thread, and does something of a test's choosing after the first.
    private sealed class Reports(Action? afterFirst = null) : IProgress<IndexListProgress>
    {
        internal List<IndexListProgress> Seen { get; } = [];

        public void Report(IndexListProgress value)
        {
            Seen.Add(value);
            if (Seen.Count == 1)
            {
                afterFirst?.Invoke();
            }
        }
    }
}
