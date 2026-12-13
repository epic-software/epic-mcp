using System.Text;
using System.Text.Json;
using Epic.Index;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host, what the Index operations of connected mode make of an answer: the records of a
/// good one, and a failure without text of the answer for one of the wrong form.
/// </summary>
public sealed class RemoteIndexAnswerTests
{
    private const string Receipt = """{"receipt":{"uploadId":"40000000-0000-0000-0000-0000000000a3","destination":{"workspaceId":"40000000-0000-0000-0000-0000000000a1","shortKey":"research"},"documentId":"0123abcd","folderId":"40000000-0000-0000-0000-0000000000a2","originalFileName":"evidence.md","size":10},"created":false}""";
    private const string Marker = "text-only-the-host-knows";
    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_folder = new("40000000-0000-0000-0000-0000000000a2");
    private static readonly Guid s_upload = new("40000000-0000-0000-0000-0000000000a3");

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task CatalogAsync_GoodAnswer_GivesItsWorkspacesAndIndexes(CancellationToken cancellationToken)
    {
        // Arrange
        const string Answer = """{"workspaces":[{"id":"40000000-0000-0000-0000-0000000000a1","code":"lab","name":"Laboratory"}],"indexes":[{"workspaceId":"40000000-0000-0000-0000-0000000000a1","shortKey":"research","title":"Research","description":"Notes"}]}""";
        ScriptedHost host = new ScriptedHost().Answer(200, Answer);
        await using var index = new ConnectedIndex(host);

        // Act
        IndexCatalog catalog = await index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That(JsonSerializer.Serialize(catalog, JsonSerializerOptions.Web)).IsEqualTo(Answer);
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task SourcesAsync_GoodAnswerWithAMemberLocalEpicDoesNotKnow_GivesFoldersAndDocuments(CancellationToken cancellationToken)
    {
        // Arrange
        const string Expected = """{"folders":[{"id":"40000000-0000-0000-0000-0000000000a2","workspaceId":"40000000-0000-0000-0000-0000000000a1","indexKey":"research","name":"Sources"}],"documents":[{"id":"0123abcd","folderId":"40000000-0000-0000-0000-0000000000a2","title":"Evidence","description":"What was seen","size":10,"originalFileName":"evidence.md"}]}""";
        ScriptedHost host = new ScriptedHost().Answer(200, Expected[..^1] + ""","addedLater":{"by":"a newer host"}}""");
        await using var index = new ConnectedIndex(host);

        // Act
        IndexSources sources = await index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        await Assert.That(JsonSerializer.Serialize(sources, JsonSerializerOptions.Web)).IsEqualTo(Expected);
    }

    [Test]
    [EpicRequirement("REQ-C05")]
    public async Task UploadAsync_GoodAnswer_GivesTheReceiptAndWhetherItWasCreated(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, Receipt);
        await using var index = new ConnectedIndex(host);

        // Act
        UploadResult result = await index.Documents.UploadAsync(Upload(), cancellationToken);

        // Assert
        await Assert.That(JsonSerializer.Serialize(result, JsonSerializerOptions.Web)).IsEqualTo(Receipt);
    }

    /// <summary>
    /// The host leaves out the byte order mark of the file that it keeps, so the body is the text. The character of
    /// such a mark at its start is content, and local Epic takes nothing away.
    /// </summary>
    /// <param name="marks">The number of these characters that the body starts with.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C01")]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    public async Task ReadMarkdownAsync_GoodAnswer_GivesTheWholeTextAsTheHostSentIt(int marks, CancellationToken cancellationToken)
    {
        // Arrange
        string text = new string((char)0xFEFF, marks) + "# Evidence\n\nLine two with é.";
        ScriptedHost host = new ScriptedHost().Answer(200, Encoding.UTF8.GetBytes(text), "text/markdown; charset=utf-8");
        await using var index = new ConnectedIndex(host);

        // Act
        string markdown = await index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Assert
        await Assert.That(markdown).IsEqualTo(text);
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments("""{"workspaces":[]}""", "application/json")]
    [Arguments("""{"workspaces":null,"indexes":[]}""", "application/json")]
    [Arguments("""{"workspaces":[null],"indexes":[]}""", "application/json")]
    [Arguments("""{"workspaces":[],"indexes":[null]}""", "application/json")]
    [Arguments("""{"workspaces":[],"indexes":[{"workspaceId":"not-an-id","shortKey":"k","title":"t","description":"d"}]}""", "application/json")]
    [Arguments("""{"workspaces":[],"indexes":[{"workspaceId":"40000000-0000-0000-0000-0000000000a1","shortKey":null,"title":"t","description":"d"}]}""", "application/json")]
    [Arguments("""{"workspaces":[],"indexes":[]""", "application/json")]
    [Arguments("null", "application/json")]
    [Arguments("[]", "application/json")]
    [Arguments("", "application/json")]
    [Arguments("""{"workspaces":[],"indexes":[]}""", "text/html")]
    public async Task CatalogAsync_AnswerOfTheWrongForm_IsUnavailableAndQuotesNothingOfIt(string body, string contentType, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, body.Replace("\"t\"", $"\"{Marker}\"", StringComparison.Ordinal), contentType);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.ToString()).DoesNotContain(Marker).And.DoesNotContain("not-an-id");
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task ReadMarkdownAsync_BytesThatAreNotUtf8_AreUnavailable(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, [0x23, 0x20, 0xC3, 0x28], "text/markdown; charset=utf-8");
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    /// <summary>
    /// The largest document has 10 MiB, and its text has no more bytes than it.
    /// </summary>
    /// <param name="size">The number of bytes of the text.</param>
    /// <param name="given">Whether the text is a document.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments(10 * 1024 * 1024, true)]
    [Arguments((10 * 1024 * 1024) + 1, false)]
    public async Task ReadMarkdownAsync_TextLongerThanADocumentCanBe_IsUnavailable(int size, bool given, CancellationToken cancellationToken)
    {
        // Arrange
        byte[] text = new byte[size];
        Array.Fill(text, (byte)'#');
        ScriptedHost host = new ScriptedHost().Answer(200, text, "text/markdown; charset=utf-8");
        await using var index = new ConnectedIndex(host);

        // Act
        int? length = null;
        try
        {
            length = (await index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken)).Length;
        }
        catch (IndexStorageException)
        {
            // The answer was refused, so there is no length.
        }

        // Assert
        await Assert.That((length is not null, length ?? 0)).IsEqualTo((given, given ? size : 0));
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task ReadMarkdownAsync_AnswerThatIsNotMarkdown_IsUnavailable(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, "<html>Sign in</html>", "text/html");
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Documents.ReadMarkdownAsync(s_workspace, "research", "0123abcd", cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments(200, """{"receipt":null,"created":true}""")]
    [Arguments(200, """{"created":true}""")]
    [Arguments(200, """{"receipt":{"uploadId":"40000000-0000-0000-0000-0000000000a3","destination":null,"documentId":"0123abcd","folderId":"40000000-0000-0000-0000-0000000000a2","originalFileName":"evidence.md","size":10},"created":true}""")]
    [Arguments(200, "not json")]
    [Arguments(201, Receipt)]
    [Arguments(204, "")]
    public async Task UploadAsync_AnswerOfTheWrongForm_LeavesTheOutcomeUnknown(int status, string body, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(status, body);
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Documents.UploadAsync(Upload(), cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexCommitUnknownException>();
    }

    private static UploadCommand Upload() =>
        new(s_upload, new(s_workspace, "research"), s_folder, "evidence.md", null, "Evidence", null, "# Evidence");
}
