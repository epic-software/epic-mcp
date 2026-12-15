using Epic.Index;
using Epic.Index.Domain;
using Epic.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Pins the order of an upload and of an admitted copy over the ports of the storage: a repeat and a refusal are
/// answered from one read, with no bytes kept and no write; a document that may be stored has its bytes kept once,
/// before the write that stages it. A write decides again on what it finds, so what another writer committed between
/// the read and the write is answered there, and a write that stores nothing commits nothing.
/// </summary>
public sealed class IndexUploadOrderTests
{
    private const string ShortKey = "research";
    private const string DocumentIdText = "7k3m9q2d";
    private const string FileName = "Evidence.md";
    private const string Content = "Exact\r\nbytes.\n";
    private const long ContentSize = 14;
    private const string ContentDigest = "92969CCDE309B909E76073DD211B0EFEF81CEA936C2E8B45B417C8ED57BF0214";
    private const string OtherDocumentIdText = "4n8p2w6x";
    private const string OtherDigest = "8C946B86DE41FE454089C6282452DD09CDE6E2ACCB5C74DA7A66EFB8683401B4";
    private static readonly Guid WorkspaceId = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid UploadId = new("20000000-0000-0000-0000-000000000002");
    private static readonly Guid FolderId = new("30000000-0000-0000-0000-000000000003");
    private static readonly IndexDestination Destination = new(WorkspaceId, ShortKey);

    private readonly IndexMemoryStorage _storage = new();

    private IndexDocuments Sut => new(_storage, _storage);

    [Test]
    [EpicRequirement("index-upload-replay")]
    public async Task UploadAsync_RepeatedUploadIdWithTheSameRequest_ReturnsTheSavedReceiptWithoutKeepingBytesOrWriting()
    {
        // Arrange
        WithIndexAndFolder();
        UploadCommand command = Upload();
        var receipt = new UploadReceipt(UploadId, Destination, DocumentIdText, FolderId, FileName, ContentSize);
        string requestHash = AdmittedUpload.Create(command, DocumentId.New()).RequestHash;
        _storage.AddReceipt(UploadId, new RetainedUpload(ShortKey, DocumentIdText, requestHash, () => receipt));

        // Act
        UploadResult result = await Sut.UploadAsync(command, CancellationToken.None);

        // Assert
        await Assert.That(result).IsEqualTo(new UploadResult(receipt, Created: false));
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync" }, CollectionOrdering.Matching);
        await Assert.That(_storage.Kept).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-upload-replay")]
    public async Task UploadAsync_RepeatedUploadIdWithAnotherRequest_IsAConflictWithoutKeepingBytesOrWriting()
    {
        // Arrange
        WithIndexAndFolder();
        var receipt = new UploadReceipt(UploadId, Destination, DocumentIdText, FolderId, FileName, ContentSize);
        _storage.AddReceipt(UploadId, new RetainedUpload(ShortKey, DocumentIdText, "the hash of another request", () => receipt));

        // Act
        Func<Task> act = () => Sut.UploadAsync(Upload(), CancellationToken.None);

        // Assert
        UploadConflictException conflict = (await Assert.That(act).ThrowsExactly<UploadConflictException>())!;
        await Assert.That(conflict.Message).IsEqualTo("This upload ID was already used for a different request.");
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync" }, CollectionOrdering.Matching);
        await Assert.That(_storage.Kept).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task UploadAsync_FolderMissing_IsRefusedWithoutKeepingBytesOrWriting()
    {
        // Arrange
        _storage.AddIndex(new(WorkspaceId, ShortKey, "Research", ""));

        // Act
        Func<Task> act = () => Sut.UploadAsync(Upload(), CancellationToken.None);

        // Assert
        UploadDestinationNotFoundException refusal = (await Assert.That(act).ThrowsExactly<UploadDestinationNotFoundException>())!;
        await Assert.That(refusal.Message).IsEqualTo(DocumentAdmission.FolderUnavailable);
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync" }, CollectionOrdering.Matching);
        await Assert.That(_storage.Kept).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task UploadAsync_NewDocument_KeepsItsBytesOnceBeforeTheWriteThatStagesTheDocumentAndItsReceipt()
    {
        // Arrange
        WithIndexAndFolder();
        UploadCommand command = Upload();
        string requestHash = AdmittedUpload.Create(command, DocumentId.New()).RequestHash;

        // Act
        UploadResult result = await Sut.UploadAsync(command, CancellationToken.None);

        // Assert
        string documentId = result.Receipt.DocumentId;
        var receipt = new UploadReceipt(UploadId, Destination, documentId, FolderId, FileName, ContentSize);
        await Assert.That(result).IsEqualTo(new UploadResult(receipt, Created: true));
        await Assert.That(_storage.Calls).IsEquivalentTo(
            new[] { "ReadAsync", "KeepAsync", "WriteAsync", "Documents.Add", "Documents.AddReceipt", "Commit" }, CollectionOrdering.Matching);
        await Assert.That(_storage.Kept.Single().Reference)
            .IsEqualTo(new PayloadReference(WorkspaceId, ShortKey, documentId, ContentDigest, ContentSize));
        await Assert.That(_storage.Kept.Single().Bytes).IsEquivalentTo(System.Text.Encoding.UTF8.GetBytes(Content), CollectionOrdering.Matching);
        await Assert.That(_storage.AddedDocuments).IsEquivalentTo(
            new[] { new IndexDocument(documentId, FolderId, "Evidence", "", ContentSize, FileName) }, CollectionOrdering.Matching);
        await Assert.That(_storage.AddedReceipts).IsEquivalentTo(new[] { (receipt, requestHash) }, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-upload")]
    [EpicRequirement("REQ-C14")]
    public async Task AdmitDocumentAsync_SameBytesUnderTheSameId_AnswersTheDocumentThereWithoutKeepingBytesOrWriting()
    {
        // Arrange
        _storage.AddIndex(new(WorkspaceId, ShortKey, "Research", ""));
        var retained = new IndexDocument(DocumentIdText, FolderId, "Kept title", "Kept description", ContentSize, "Kept.md");
        RetainCopy(retained, ContentDigest);

        // Act
        AdmitDocumentResult result = await Sut.AdmitDocumentAsync(Copy(), CancellationToken.None);

        // Assert
        await Assert.That(result).IsEqualTo(new AdmitDocumentResult(retained, Created: false));
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync" }, CollectionOrdering.Matching);
        await Assert.That(_storage.Kept).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-upload")]
    [EpicRequirement("REQ-C14")]
    public async Task AdmitDocumentAsync_AnotherDigestUnderTheSameId_IsRefusedAsAnIdentityConflictWithoutKeepingBytesOrWriting()
    {
        // Arrange
        WithIndexAndFolder();
        var retained = new IndexDocument(DocumentIdText, FolderId, "Evidence", "", ContentSize, FileName);
        RetainCopy(retained, OtherDigest);

        // Act
        Func<Task> act = () => Sut.AdmitDocumentAsync(Copy(), CancellationToken.None);

        // Assert
        IndexConflictException conflict = (await Assert.That(act).ThrowsExactly<IndexConflictException>())!;
        await Assert.That((conflict.Message, conflict.Member)).IsEqualTo(
            ($"The document ID {DocumentIdText} already holds other content in this index.", AdmitDocumentConflicts.DocumentId));
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync" }, CollectionOrdering.Matching);
        await Assert.That(_storage.Kept).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task AdmitDocumentAsync_NewDocument_KeepsItsBytesOnceBeforeTheWriteThatStagesIt()
    {
        // Arrange
        WithIndexAndFolder();

        // Act
        AdmitDocumentResult result = await Sut.AdmitDocumentAsync(Copy(), CancellationToken.None);

        // Assert
        var stored = new IndexDocument(DocumentIdText, FolderId, "Evidence", "", ContentSize, FileName);
        await Assert.That(result).IsEqualTo(new AdmitDocumentResult(stored, Created: true));
        await Assert.That(_storage.Calls).IsEquivalentTo(
            new[] { "ReadAsync", "KeepAsync", "WriteAsync", "Documents.Add", "Commit" }, CollectionOrdering.Matching);
        await Assert.That(_storage.Kept.Single().Reference)
            .IsEqualTo(new PayloadReference(WorkspaceId, ShortKey, DocumentIdText, ContentDigest, ContentSize));
    }

    [Test]
    [EpicRequirement("index-upload-replay")]
    public async Task UploadAsync_SameRequestCommittedBetweenTheReadAndTheWrite_ReturnsTheSavedReceiptWithoutStagingOrCommitting()
    {
        // Arrange
        WithIndexAndFolder();
        UploadCommand command = Upload();
        var receipt = new UploadReceipt(UploadId, Destination, DocumentIdText, FolderId, FileName, ContentSize);
        string requestHash = AdmittedUpload.Create(command, DocumentId.New()).RequestHash;
        _storage.BeforeNextWrite = () => _storage.AddReceipt(UploadId, new RetainedUpload(ShortKey, DocumentIdText, requestHash, () => receipt));

        // Act
        UploadResult result = await Sut.UploadAsync(command, CancellationToken.None);

        // Assert
        await Assert.That(result).IsEqualTo(new UploadResult(receipt, Created: false));
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync", "KeepAsync", "WriteAsync" }, CollectionOrdering.Matching);
        await Assert.That((_storage.AddedDocuments.Count, _storage.AddedReceipts.Count)).IsEqualTo((0, 0));
    }

    [Test]
    [Arguments(FileName)]
    [Arguments("evidence.md")]
    [EpicRequirement("index-upload")]
    public async Task UploadAsync_FileNameTakenBetweenTheReadAndTheWrite_IsAConflictThatStagesNoReceiptAndCommitsNothing(string competingName)
    {
        // Arrange
        WithIndexAndFolder();
        var other = new IndexDocument(OtherDocumentIdText, FolderId, "Other evidence", "", ContentSize, competingName);
        _storage.BeforeNextWrite = () => _storage.AddDocument(ShortKey, new RetainedDocument(other, OtherDigest));

        // Act
        Func<Task> act = () => Sut.UploadAsync(Upload(), CancellationToken.None);

        // Assert
        UploadConflictException conflict = (await Assert.That(act).ThrowsExactly<UploadConflictException>())!;
        await Assert.That(conflict.Message).IsEqualTo(DocumentAdmission.FileNameTaken);
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync", "KeepAsync", "WriteAsync" }, CollectionOrdering.Matching);
        await Assert.That((_storage.AddedDocuments.Count, _storage.AddedReceipts.Count)).IsEqualTo((0, 0));
    }

    [Test]
    [EpicRequirement("index-upload")]
    public async Task UploadAsync_CandidateIdTakenBetweenTheReadAndTheWrite_CommitsTheUploadUnderAnotherIdInASecondAttempt()
    {
        // Arrange
        WithIndexAndFolder();
        string? collidingId = null;
        _storage.BeforeNextWrite = () =>
        {
            collidingId = _storage.Kept.Single().Reference.DocumentId;
            _storage.AddDocument(ShortKey, new RetainedDocument(
                new IndexDocument(collidingId, FolderId, "Other evidence", "", ContentSize, "Other.md"), OtherDigest));
        };

        // Act
        UploadResult result = await Sut.UploadAsync(Upload(), CancellationToken.None);

        // Assert
        string documentId = result.Receipt.DocumentId;
        var receipt = new UploadReceipt(UploadId, Destination, documentId, FolderId, FileName, ContentSize);
        await Assert.That(documentId).IsNotEqualTo(collidingId);
        await Assert.That(result).IsEqualTo(new UploadResult(receipt, Created: true));
        await Assert.That(_storage.Calls).IsEquivalentTo(
            new[]
            {
                "ReadAsync", "KeepAsync", "WriteAsync",
                "ReadAsync", "KeepAsync", "WriteAsync", "Documents.Add", "Documents.AddReceipt", "Commit"
            }, CollectionOrdering.Matching);
        await Assert.That(_storage.Kept.Select(static kept => kept.Reference.DocumentId))
            .IsEquivalentTo(new[] { collidingId, documentId }, CollectionOrdering.Matching);
        await Assert.That(_storage.AddedReceipts.Select(static added => added.Receipt))
            .IsEquivalentTo(new[] { receipt }, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-upload")]
    [EpicRequirement("REQ-C14")]
    public async Task AdmitDocumentAsync_SameBytesCommittedUnderTheIdBetweenTheReadAndTheWrite_AnswersTheDocumentThereWithoutStagingOrCommitting()
    {
        // Arrange
        WithIndexAndFolder();
        var retained = new IndexDocument(DocumentIdText, FolderId, "Kept title", "Kept description", ContentSize, "Kept.md");
        _storage.BeforeNextWrite = () => RetainCopy(retained, ContentDigest);

        // Act
        AdmitDocumentResult result = await Sut.AdmitDocumentAsync(Copy(), CancellationToken.None);

        // Assert
        await Assert.That(result).IsEqualTo(new AdmitDocumentResult(retained, Created: false));
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync", "KeepAsync", "WriteAsync" }, CollectionOrdering.Matching);
        await Assert.That(_storage.AddedDocuments).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-upload")]
    [EpicRequirement("REQ-C14")]
    public async Task AdmitDocumentAsync_AnotherDigestCommittedUnderTheIdBetweenTheReadAndTheWrite_IsAnIdentityConflictWithoutStagingOrCommitting()
    {
        // Arrange
        WithIndexAndFolder();
        var retained = new IndexDocument(DocumentIdText, FolderId, "Evidence", "", ContentSize, FileName);
        _storage.BeforeNextWrite = () => RetainCopy(retained, OtherDigest);

        // Act
        Func<Task> act = () => Sut.AdmitDocumentAsync(Copy(), CancellationToken.None);

        // Assert
        IndexConflictException conflict = (await Assert.That(act).ThrowsExactly<IndexConflictException>())!;
        await Assert.That((conflict.Message, conflict.Member)).IsEqualTo(
            ($"The document ID {DocumentIdText} already holds other content in this index.", AdmitDocumentConflicts.DocumentId));
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync", "KeepAsync", "WriteAsync" }, CollectionOrdering.Matching);
        await Assert.That(_storage.AddedDocuments).IsEmpty();
    }

    private static UploadCommand Upload() => new(UploadId, Destination, FolderId, FileName,
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Content)), null, null);

    private static AdmitDocumentCommand Copy() => new(Destination, DocumentIdText, "Evidence", FileName, null, null,
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Content)));

    private void RetainCopy(IndexDocument document, string digest)
    {
        _storage.AddDocument(ShortKey, new RetainedDocument(document, digest));
        _storage.FailOnFolderRead = true;
    }

    private void WithIndexAndFolder()
    {
        _storage.AddIndex(new(WorkspaceId, ShortKey, "Research", ""));
        _storage.AddFolder(ShortKey, FolderId, "Evidence");
    }
}
