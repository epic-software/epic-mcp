using System.Text;
using System.Text.Json;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host, how the list operations of connected mode read a list that a host answers in
/// pages: which page they ask for next, how they join the pages, and where they stop reading a host that does not
/// end its list.
/// </summary>
public sealed class RemoteIndexPagingTests
{
    private const string Catalog = "https://epic.test/api/index/catalog";
    private const string Workspace = """{"id":"40000000-0000-0000-0000-0000000000a1","code":"lab","name":"Laboratory"}""";
    private const string TenMebibytes = "10485760";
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
    public async Task CatalogAsync_AnswerInThreePages_JoinsTheEntriesInTheOrderTheyArrive(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost()
            .Answer(200, CatalogPage("", Entry("one"), "\"c1\""))
            .Answer(200, CatalogPage("", Entry("two"), "\"c2\""))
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
    public async Task SourcesAsync_AnswerInTwoPages_JoinsDocumentsAndFoldersAndAsksUnderTheIndex(CancellationToken cancellationToken)
    {
        // Arrange
        const string Folder = """{"id":"40000000-0000-0000-0000-0000000000a2","workspaceId":"40000000-0000-0000-0000-0000000000a1","indexKey":"research","name":"Sources"}""";
        const string Document = """{"id":"0123abcd","folderId":"40000000-0000-0000-0000-0000000000a2","title":"Evidence","description":"What was seen","size":10,"originalFileName":"evidence.md"}""";
        ScriptedHost host = new ScriptedHost()
            .Answer(200, $$"""{"folders":[],"documents":[{{Document}}],"next":"d.0123abcd"}""")
            .Answer(200, $$"""{"folders":[{{Folder}}],"documents":[]}""");
        await using var index = new ConnectedIndex(host);

        // Act
        IndexSources sources = await index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        await Assert.That(JsonSerializer.Serialize(sources, JsonSerializerOptions.Web))
            .IsEqualTo($$"""{"folders":[{{Folder}}],"documents":[{{Document}}]}""");
        await Assert.That(host.Requests.Select(static request => request.Address.PathAndQuery)).IsEquivalentTo([
            "/api/index/40000000-0000-0000-0000-0000000000a1/research/sources?maxBytes=4194304",
            "/api/index/40000000-0000-0000-0000-0000000000a1/research/sources?maxBytes=4194304&after=d.0123abcd"]);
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

    private static string Entry(string key) =>
        $$"""{"workspaceId":"40000000-0000-0000-0000-0000000000a1","shortKey":"{{key}}","title":"Research","description":"Notes"}""";

    private static string CatalogPage(string workspaces, string indexes, string next) =>
        $$"""{"workspaces":[{{workspaces}}],"indexes":[{{indexes}}],"next":{{next}}}""";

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

        byte[] more = Page("\"c1\"");
        var host = new ScriptedHost();
        for (int number = 0; number < withNext; number++)
        {
            host.Answer(200, more, "application/json; charset=utf-8");
        }

        return last ? host.Answer(200, Page("null"), "application/json; charset=utf-8") : host;
    }
}
