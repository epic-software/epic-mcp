using Epic.Index;
using Epic.Index.Domain;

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
    }
}
