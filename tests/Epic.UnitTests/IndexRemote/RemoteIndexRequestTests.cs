using Epic.Index;
using Epic.Index.Domain;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host, the exact request each Index operation of connected mode sends.
/// </summary>
public sealed class RemoteIndexRequestTests
{
    private const string Json = "application/json";
    private const string CatalogAnswer = """{"workspaces":[],"indexes":[]}""";
    private const string SourcesAnswer = """{"folders":[],"documents":[]}""";
    private const string EntryAnswer = """{"workspaceId":"40000000-0000-0000-0000-0000000000a1","shortKey":"research","title":"Research","description":"Notes"}""";
    private const string FolderAnswer = """{"id":"40000000-0000-0000-0000-0000000000a2","workspaceId":"40000000-0000-0000-0000-0000000000a1","indexKey":"research","name":"Sources"}""";
    private const string ReceiptAnswer = """{"receipt":{"uploadId":"40000000-0000-0000-0000-0000000000a3","destination":{"workspaceId":"40000000-0000-0000-0000-0000000000a1","shortKey":"research"},"documentId":"0123abcd","folderId":"40000000-0000-0000-0000-0000000000a2","originalFileName":"evidence.md","size":10},"created":true}""";
    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_folder = new("40000000-0000-0000-0000-0000000000a2");
    private static readonly Guid s_upload = new("40000000-0000-0000-0000-0000000000a3");

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task CatalogAsync_SendsAGetForTheFirstPageOfTheCatalog(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, CatalogAnswer);
        await using var index = new ConnectedIndex(host);

        // Act
        await index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That(host.Requests).IsEquivalentTo([Get("https://epic.test/api/index/catalog?maxBytes=4194304", Json)]);
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task SourcesAsync_SendsAGetForTheFirstPageOfTheIndex(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, SourcesAnswer);
        await using var index = new ConnectedIndex(host);

        // Act
        await index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        await Assert.That(host.Requests).IsEquivalentTo(
            [Get("https://epic.test/api/index/40000000-0000-0000-0000-0000000000a1/research/sources?maxBytes=4194304", Json)]);
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task CreateIndexAsync_PostsKeyTitleAndDescriptionToTheWorkspace(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, EntryAnswer);
        await using var index = new ConnectedIndex(host);

        // Act
        await index.Catalogs.CreateIndexAsync(s_workspace, "research", "Research", "Notes", cancellationToken);

        // Assert
        await Assert.That(host.Requests).IsEquivalentTo([Write("POST", "https://epic.test/api/index/40000000-0000-0000-0000-0000000000a1",
            """{"shortKey":"research","title":"Research","description":"Notes"}""")]);
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task CreateFolderAsync_PostsTheNameToTheIndex(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, FolderAnswer);
        await using var index = new ConnectedIndex(host);

        // Act
        await index.Catalogs.CreateFolderAsync(s_workspace, "research", "Sources", cancellationToken);

        // Assert
        await Assert.That(host.Requests).IsEquivalentTo([Write("POST",
            "https://epic.test/api/index/40000000-0000-0000-0000-0000000000a1/research/folders", """{"name":"Sources"}""")]);
    }

    [Test]
    [EpicRequirement("REQ-C14")]
    public async Task UploadAsync_PutsOnlyWhatThePersonSuppliedUnderTheUploadId(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, ReceiptAnswer);
        await using var index = new ConnectedIndex(host);
        var command = new UploadCommand(s_upload, new(s_workspace, "research"), s_folder, "evidence.md", null, "Evidence", "What was seen", "# Evidence");

        // Act
        await index.Documents.UploadAsync(command, cancellationToken);

        // Assert
        await Assert.That(host.Requests).IsEquivalentTo([Write("PUT",
            "https://epic.test/api/index/40000000-0000-0000-0000-0000000000a1/research/uploads/40000000-0000-0000-0000-0000000000a3",
            """{"folderId":"40000000-0000-0000-0000-0000000000a2","fileName":"evidence.md","contentText":"# Evidence","title":"Evidence","description":"What was seen"}""")]);
    }

    [Test]
    [EpicRequirement("REQ-C14")]
    public async Task UploadAsync_Base64WithoutMetadata_LeavesTheAbsentMembersOut(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, ReceiptAnswer);
        await using var index = new ConnectedIndex(host);
        var command = new UploadCommand(s_upload, new(s_workspace, "research"), s_folder, "evidence.md", "IyBFdmlkZW5jZQ==", null, null);

        // Act
        await index.Documents.UploadAsync(command, cancellationToken);

        // Assert
        await Assert.That(host.Requests.Select(request => request.Body ?? "")).IsEquivalentTo(
            ["""{"folderId":"40000000-0000-0000-0000-0000000000a2","fileName":"evidence.md","contentBase64":"IyBFdmlkZW5jZQ=="}"""]);
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task ReadMarkdownAsync_SendsAGetThatAsksForMarkdown(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, "# Evidence", "text/markdown; charset=utf-8");
        await using var index = new ConnectedIndex(host);

        // Act
        await index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Assert
        await Assert.That(host.Requests).IsEquivalentTo(
            [Get("https://epic.test/api/index/40000000-0000-0000-0000-0000000000a1/research/documents/0123abcd", "text/markdown")]);
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments("a b", "a%20b")]
    [Arguments("a/b", "a%2Fb")]
    [Arguments("a?b#c", "a%3Fb%23c")]
    [Arguments("é", "%C3%A9")]
    [Arguments("%2e%2e", "%252e%252e")]
    [Arguments("...", "...")]
    public async Task SourcesAsync_KeyWithSpecialCharacters_StaysOneSegment(string shortKey, string segment, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, SourcesAnswer);
        await using var index = new ConnectedIndex(host);

        // Act
        await index.Catalogs.SourcesAsync(s_workspace, shortKey, cancellationToken);

        // Assert
        await Assert.That(host.Requests.Select(request => request.Address.AbsoluteUri)).IsEquivalentTo(
            [$"https://epic.test/api/index/40000000-0000-0000-0000-0000000000a1/{segment}/sources?maxBytes=4194304"]);
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments("")]
    [Arguments(".")]
    [Arguments("..")]
    public async Task SourcesAsync_KeyThatAPathResolvesAway_IsRefusedAndNothingIsSent(string shortKey, CancellationToken cancellationToken)
    {
        // Arrange
        var host = new ScriptedHost();
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.SourcesAsync(s_workspace, shortKey, cancellationToken);

        // Assert
        IndexRuleException failure = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((failure.Member, host.Requests.Count)).IsEqualTo(("shortKey", 0));
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("..")]
    public async Task ReadMarkdownAsync_DocumentIdThatAPathResolvesAway_IsRefusedAndNothingIsSent(string? documentId, CancellationToken cancellationToken)
    {
        // Arrange
        var host = new ScriptedHost();
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Documents.ReadMarkdownAsync(s_workspace, "research", documentId!, cancellationToken);

        // Assert
        IndexRuleException failure = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((failure.Member, host.Requests.Count)).IsEqualTo(("documentId", 0));
    }

    private static ReceivedRequest Get(string address, string accept) =>
        new("GET", new Uri(address), "Bearer", ConnectedIndex.Token, null, null, accept);

    private static ReceivedRequest Write(string method, string address, string body) =>
        new(method, new Uri(address), "Bearer", ConnectedIndex.Token, Json, body, Json);
}
