using Epic.Index;
using Epic.Index.Domain;
using Epic.Testing;

namespace Epic.UnitTests;

[Property("Requirement", "index-upload-replay")]
public sealed class IndexDocumentUploadTests
{
    private readonly Documents _store = new();
    private IndexDocuments Sut => new(_store);

    [Test]
    public async Task Upload_CandidateCollisionChangesOnlyTheDocumentIdentity()
    {
        // Arrange
        _store.Collisions = 1;
        UploadCommand command = Command();

        // Act
        UploadResult result = Sut.Upload(command, CancellationToken.None);

        // Assert
        await Assert.That(result.Created).IsTrue();
        await Assert.That(_store.Attempts.Count).IsEqualTo(2);
        await Assert.That(_store.Attempts[1].Document.Id).IsNotEqualTo(_store.Attempts[0].Document.Id);
        await Assert.That(_store.Attempts[1].RequestHash).IsEqualTo(_store.Attempts[0].RequestHash);
        await Assert.That(result.Receipt.UploadId).IsEqualTo(command.UploadId);
        await Assert.That(result.Receipt.DocumentId).IsEqualTo(_store.Attempts[1].Document.Id.Value);
    }

    [Test]
    public async Task Upload_EightCollisionsStopWithoutReturningAFalseAcknowledgement()
    {
        // Arrange
        _store.Collisions = 8;

        // Act
        Func<UploadResult> act = () => Sut.Upload(Command(), CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<UploadConflictException>();

        await Assert.That(_store.Attempts.Count).IsEqualTo(8);
        await Assert.That(_store.Attempts.Select(upload => upload.RequestHash).Distinct()).HasSingleItem();
    }

    [Test]
    public async Task Upload_CancellationBetweenCandidatesStopsBeforeAnotherStorageAttempt()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        _store.Collisions = 8;
        _store.Cancellation = cancellation;

        // Act
        Func<UploadResult> act = () => Sut.Upload(Command(), cancellation.Token);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();

        await Assert.That(_store.Attempts).HasSingleItem();
    }

    [Test]
    public async Task Admission_DefaultMetadataAndGeneratedIdentityDoNotChangeRequestEquality()
    {
        // Arrange
        UploadCommand command = Command();
        var first = AdmittedUpload.Create(command, DocumentId.New());

        // Act
        var second = AdmittedUpload.Create(command with { Title = "Evidence", Description = "" }, DocumentId.New());

        // Assert
        await Assert.That(second.RequestHash).IsEqualTo(first.RequestHash);
        await Assert.That(second.Digest).IsEqualTo(first.Digest);
        await Assert.That(second.Document.Id).IsNotEqualTo(first.Document.Id);
    }

    /// <summary>
    /// A list of sources is one answer, so what a new upload adds to it is bounded before anything is stored.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C23")]
    [Arguments(MarkdownDocument.MaximumFileNameLength + 1, 0, 0, "Use a filename of up to 255 characters.")]
    [Arguments(11, MarkdownDocument.MaximumTitleLength + 1, 0, "Use a title of up to 200 characters.")]
    [Arguments(11, 5, MarkdownDocument.MaximumDescriptionLength + 1, "Use a description of up to 2000 characters.")]
    public async Task Admission_FileNameTitleOrDescriptionOverItsBound_IsRefusedWithTheBound(int fileNameLength, int titleLength,
        int descriptionLength, string message)
    {
        // Arrange
        UploadCommand command = Command() with
        {
            FileName = new string('f', fileNameLength - 3) + ".md",
            Title = titleLength == 0 ? null : new string('t', titleLength),
            Description = new string('d', descriptionLength)
        };

        // Act
        Func<AdmittedUpload> act = () => AdmittedUpload.Create(command, DocumentId.New());

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Message).IsEqualTo(message);
    }

    [Test]
    [EpicRequirement("REQ-C23")]
    public async Task Admission_FileNameTitleAndDescriptionOfTheLongestLength_IsAdmittedWithThem()
    {
        // Arrange
        UploadCommand command = Command() with
        {
            FileName = new string('f', MarkdownDocument.MaximumFileNameLength - 3) + ".md",
            Title = new string('t', MarkdownDocument.MaximumTitleLength),
            Description = new string('d', MarkdownDocument.MaximumDescriptionLength)
        };

        // Act
        var admitted = AdmittedUpload.Create(command, DocumentId.New());

        // Assert
        await Assert.That((admitted.Document.OriginalFileName, admitted.Document.Title, admitted.Document.Description))
            .IsEqualTo((command.FileName, command.Title, command.Description));
    }

    /// <summary>
    /// The app sends no title for a file. The title is then the filename without its ending, and the bound of the
    /// filename is the one that holds.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C23")]
    public async Task Admission_FileNameOfTheLongestLengthWithoutATitle_IsAdmittedWithTheNameAsItsTitle()
    {
        // Arrange
        var stem = new string('f', MarkdownDocument.MaximumFileNameLength - 3);
        UploadCommand command = Command() with { FileName = stem + ".md", Title = null };

        // Act
        var admitted = AdmittedUpload.Create(command, DocumentId.New());

        // Assert
        await Assert.That(admitted.Document.Title).IsEqualTo(stem);
    }

    /// <summary>
    /// The factory without bounds stays, for the metadata of an upload that was admitted before the bounds existed.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C23")]
    public async Task Create_DescriptionLongerThanTheBoundOfANewUpload_KeepsIt()
    {
        // Arrange
        var description = new string('d', MarkdownDocument.MaximumDescriptionLength + 1);

        // Act
        var document = MarkdownDocument.Create(DocumentId.New(), "Evidence.md", 1, null, description);

        // Assert
        await Assert.That(document.Description).IsEqualTo(description);
    }

    private static UploadCommand Command() => new(Guid.NewGuid(), new(Guid.NewGuid(), "research"), Guid.NewGuid(),
        "Evidence.md", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Exact\r\nbytes.\n")), null, null);

    private sealed class Documents : IIndexDocumentStore
    {
        internal int Collisions { get; set; }
        internal CancellationTokenSource? Cancellation { get; set; }
        internal List<AdmittedUpload> Attempts { get; } = [];

        public UploadStoreResult<UploadResult> Upload(AdmittedUpload upload, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Attempts.Add(upload);
            Cancellation?.Cancel();
            return Attempts.Count <= Collisions
                ? new UploadStoreResult<UploadResult>.Refused(new UploadRejection.IdentityCollision())
                : new UploadStoreResult<UploadResult>.Committed(new(new(upload.UploadId, upload.Destination, upload.Document.Id.Value,
                    upload.FolderId, upload.Document.OriginalFileName, upload.Bytes.Length), Created: true));
        }

        public Task<byte[]> ReadDocumentAsync(Guid workspaceId, string shortKey, DocumentId id, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Upload admission must not read document content.");

        public AdmitDocumentResult AdmitDocument(AdmittedCopy admitted, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("An upload must not admit a document under a given ID.");
    }
}
