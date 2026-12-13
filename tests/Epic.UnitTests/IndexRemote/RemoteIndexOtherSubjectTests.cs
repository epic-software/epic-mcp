using Epic.Index;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host, that a good answer about something else than the request named never reaches the
/// caller as the result of the request: after a write it leaves the outcome unknown, and a read fails.
/// </summary>
public sealed class RemoteIndexOtherSubjectTests : IDisposable
{
    private const string Workspace = "40000000-0000-0000-0000-0000000000a1";
    private const string Folder = "40000000-0000-0000-0000-0000000000a2";
    private const string Upload = "40000000-0000-0000-0000-0000000000a3";
    private const string Other = "40000000-0000-0000-0000-0000000000ff";
    private const string EntryAnswer = $$"""{"workspaceId":"{{Workspace}}","shortKey":"research","title":"Research","description":"Notes"}""";
    private const string FolderAnswer = $$"""{"id":"{{Folder}}","workspaceId":"{{Workspace}}","indexKey":"research","name":"Sources"}""";
    private const string DocumentAnswer = $$"""{"id":"0123abcd","folderId":"{{Folder}}","title":"Evidence","description":"","size":10,"originalFileName":"evidence.md"}""";
    private const string ReceiptAnswer = $$"""{"receipt":{"uploadId":"{{Upload}}","destination":{"workspaceId":"{{Workspace}}","shortKey":"research"},"documentId":"0123abcd","folderId":"{{Folder}}","originalFileName":"evidence.md","size":10},"created":true}""";
    private const string Marker = "text-only-the-host-knows";
    private static readonly Guid s_workspace = new(Workspace);
    private readonly ScriptedHost _host = new();

    private ConnectedIndex Sut => new(_host);

    /// <summary>
    /// Releases the scripted host. The connection of a test releases it too, and a second time changes nothing.
    /// </summary>
    public void Dispose() => _host.Dispose();

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments(Workspace, Other)]
    [Arguments("research", "archive")]
    [Arguments("research", "RESEARCH")]
    public async Task CreateIndexAsync_AnswerAboutAnotherIndex_LeavesTheOutcomeUnknown(string named, string answered, CancellationToken cancellationToken)
    {
        // Arrange
        _host.Answer(200, EntryAnswer.Replace($"\"{named}\"", $"\"{answered}\"", StringComparison.Ordinal));
        await using ConnectedIndex index = Sut;

        // Act
        Func<Task> act = () => index.Catalogs.CreateIndexAsync(s_workspace, "research", "Research", "Notes", cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexCommitUnknownException>();
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments(Workspace, Other)]
    [Arguments("research", "archive")]
    [Arguments("Sources", "Drafts")]
    public async Task CreateFolderAsync_AnswerAboutAnotherFolder_LeavesTheOutcomeUnknown(string named, string answered, CancellationToken cancellationToken)
    {
        // Arrange
        _host.Answer(200, FolderAnswer.Replace($"\"{named}\"", $"\"{answered}\"", StringComparison.Ordinal));
        await using ConnectedIndex index = Sut;

        // Act
        Func<Task> act = () => index.Catalogs.CreateFolderAsync(s_workspace, "research", "Sources", cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexCommitUnknownException>();
    }

    [Test]
    [EpicRequirement("REQ-C05")]
    [EpicRequirement("REQ-C15")]
    [Arguments(Upload, Other)]
    [Arguments(Workspace, Other)]
    [Arguments("research", "archive")]
    [Arguments(Folder, Other)]
    [Arguments("evidence.md", "other.md")]
    public async Task UploadAsync_ReceiptOfAnotherUpload_LeavesTheOutcomeUnknown(string named, string answered, CancellationToken cancellationToken)
    {
        // Arrange
        _host.Answer(200, ReceiptAnswer.Replace($"\"{named}\"", $"\"{answered}\"", StringComparison.Ordinal));
        await using ConnectedIndex index = Sut;
        var command = new UploadCommand(new(Upload), new(s_workspace, "research"), new(Folder), "evidence.md", null, "Evidence", null, "# Evidence");

        // Act
        Func<Task> act = () => index.Documents.UploadAsync(command, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexCommitUnknownException>();
    }

    /// <summary>
    /// The size of a receipt is the number of bytes of the file. A receipt with another size is of a file that the
    /// request did not send: one that was cut short, or one counted in characters or in base64.
    /// </summary>
    /// <param name="text">The content as text, or <see langword="null"/>.</param>
    /// <param name="base64">The content as base64, or <see langword="null"/>.</param>
    /// <param name="size">The size that the receipt names.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C05")]
    [EpicRequirement("REQ-C15")]
    [Arguments("# Evidence", null, 9)]
    [Arguments("# Evidence", null, 11)]
    [Arguments("# Evidence", null, 0)]
    [Arguments("# Evidence", null, -10)]
    [Arguments("# Café", null, 6)]
    [Arguments(null, "IyBFdmlkZW5jZQ==", 16)]
    [Arguments(null, "IyBFdmlkZW5jZQ==", 9)]
    public async Task UploadAsync_ReceiptOfAnotherSize_LeavesTheOutcomeUnknown(string? text, string? base64, int size,
        CancellationToken cancellationToken)
    {
        // Arrange
        _host.Answer(200, ReceiptOf(size));
        await using ConnectedIndex index = Sut;

        // Act
        Func<Task> act = () => index.Documents.UploadAsync(Sent(text, base64), cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexCommitUnknownException>();
    }

    [Test]
    [EpicRequirement("REQ-C05")]
    [Arguments("# Evidence", null, 10)]
    [Arguments("# Café", null, 7)]
    [Arguments("", null, 0)]
    [Arguments(null, "IyBFdmlkZW5jZQ==", 10)]
    [Arguments(null, "IyBFdmlk\r\nZW5jZQ==", 10)]
    public async Task UploadAsync_ReceiptOfTheSizeInBytes_ConfirmsTheUpload(string? text, string? base64, int size,
        CancellationToken cancellationToken)
    {
        // Arrange
        _host.Answer(200, ReceiptOf(size));
        await using ConnectedIndex index = Sut;

        // Act
        UploadResult result = await index.Documents.UploadAsync(Sent(text, base64), cancellationToken);

        // Assert
        await Assert.That(result.Receipt.Size).IsEqualTo(size);
    }

    /// <summary>
    /// A host chooses the ID of an upload, and a caller puts it into an address and into a dossier. A receipt whose ID
    /// is none leaves the person without a way to the document.
    /// </summary>
    /// <param name="documentId">What the receipt names as the ID of the document.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments("")]
    [Arguments("0123ABCD")]
    [Arguments("0123abcde")]
    [Arguments("../other")]
    public async Task UploadAsync_ReceiptWithoutADocumentId_LeavesTheOutcomeUnknown(string documentId, CancellationToken cancellationToken)
    {
        // Arrange
        _host.Answer(200, ReceiptAnswer.Replace("0123abcd", documentId, StringComparison.Ordinal));
        await using ConnectedIndex index = Sut;

        // Act
        Func<Task> act = () => index.Documents.UploadAsync(Sent("# Evidence", null), cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexCommitUnknownException>();
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments("\"0123abcd\"", "\"../other\"")]
    [Arguments("\"size\":10", "\"size\":-1")]
    [Arguments("\"size\":10", "\"size\":10485761")]
    public async Task SourcesAsync_DocumentWithAnIdOrASizeThatNoneHas_IsUnavailable(string named, string answered, CancellationToken cancellationToken)
    {
        // Arrange
        string document = DocumentAnswer.Replace(named, answered, StringComparison.Ordinal);
        _host.Answer(200, $$"""{"folders":[{{FolderAnswer}}],"documents":[{{document}}],"next":null}""");
        await using ConnectedIndex index = Sut;

        // Act
        Func<Task> act = () => index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    /// <summary>
    /// The scope of a folder is checked on the page that holds it, so the pages after it are not asked for. What the
    /// answer holds is not in the failure.
    /// </summary>
    /// <param name="named">The workspace or the key that the request names.</param>
    /// <param name="answered">What the folder of the answer holds instead.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments(Workspace, Other)]
    [Arguments("research", Marker)]
    [Arguments("research", "RESEARCH")]
    public async Task SourcesAsync_FolderOfAnotherIndex_FailsAtItsPageAndQuotesNothingOfIt(string named, string answered,
        CancellationToken cancellationToken)
    {
        // Arrange
        string foreign = FolderAnswer.Replace($"\"{named}\"", $"\"{answered}\"", StringComparison.Ordinal);
        _host.Answer(200, $$"""{"folders":[{{foreign}}],"documents":[],"next":"c1"}""").Answer(200, """{"folders":[],"documents":[],"next":null}""");
        await using ConnectedIndex index = Sut;

        // Act
        Func<Task> act = () => index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That((_host.Requests.Count, failure.ToString().Contains(answered, StringComparison.Ordinal))).IsEqualTo((1, false));
    }

    /// <summary>
    /// The description of a document names its folder and no index. A document whose folder is on none of the pages
    /// is therefore not known to be of this index.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task SourcesAsync_DocumentOfAFolderThatNoPageLists_IsUnavailable(CancellationToken cancellationToken)
    {
        // Arrange
        _host.Answer(200, $$"""{"folders":[],"documents":[{{DocumentAnswer.Replace(Folder, Other, StringComparison.Ordinal)}}],"next":"c1"}""")
            .Answer(200, $$"""{"folders":[{{FolderAnswer}}],"documents":[],"next":null}""");
        await using ConnectedIndex index = Sut;

        // Act
        Func<Task> act = () => index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<IndexStorageException>();
    }

    private static string ReceiptOf(int size) => ReceiptAnswer.Replace("\"size\":10", $"\"size\":{size}", StringComparison.Ordinal);

    private static UploadCommand Sent(string? text, string? base64) =>
        new(new(Upload), new(s_workspace, "research"), new(Folder), "evidence.md", base64, "Evidence", null, text);
}
