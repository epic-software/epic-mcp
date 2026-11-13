using Epic.Index;
using Epic.Index.Domain;
using Xunit;

namespace Epic.UnitTests;

[Trait("Requirement", "index-upload-replay")]
public sealed class IndexDocumentUploadTests
{
    [Fact]
    public void Upload_CandidateCollisionChangesOnlyTheDocumentIdentity()
    {
        var store = new Documents(collisions: 1);
        UploadCommand command = Command();
        UploadResult result = new IndexDocuments(store).Upload(command, CancellationToken.None);

        Assert.True(result.Created);
        Assert.Equal(2, store.Attempts.Count);
        Assert.NotEqual(store.Attempts[0].Document.Id, store.Attempts[1].Document.Id);
        Assert.Equal(store.Attempts[0].RequestHash, store.Attempts[1].RequestHash);
        Assert.Equal(command.UploadId, result.Receipt.UploadId);
        Assert.Equal(store.Attempts[1].Document.Id.Value, result.Receipt.DocumentId);
    }

    [Fact]
    public void Upload_EightCollisionsStopWithoutReturningAFalseAcknowledgement()
    {
        var store = new Documents(collisions: 8);

        Assert.Throws<InvalidOperationException>(() => new IndexDocuments(store).Upload(Command(), CancellationToken.None));

        Assert.Equal(8, store.Attempts.Count);
        Assert.Single(store.Attempts.Select(upload => upload.RequestHash).Distinct());
    }

    [Fact]
    public void Upload_CancellationBetweenCandidatesStopsBeforeAnotherStorageAttempt()
    {
        using var cancellation = new CancellationTokenSource();
        var store = new Documents(collisions: 8, cancellation);

        Assert.ThrowsAny<OperationCanceledException>(() => new IndexDocuments(store).Upload(Command(), cancellation.Token));

        Assert.Single(store.Attempts);
    }

    [Fact]
    public void Admission_DefaultMetadataAndGeneratedIdentityDoNotChangeRequestEquality()
    {
        UploadCommand command = Command();
        AdmittedUpload first = AdmittedUpload.Create(command, DocumentId.New());
        AdmittedUpload second = AdmittedUpload.Create(command with { Title = "Evidence", Description = "" }, DocumentId.New());

        Assert.Equal(first.RequestHash, second.RequestHash);
        Assert.Equal(first.Digest, second.Digest);
        Assert.NotEqual(first.Document.Id, second.Document.Id);
    }

    private static UploadCommand Command() => new(Guid.NewGuid(), new(Guid.NewGuid(), "research"), Guid.NewGuid(),
        "Evidence.md", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Exact\r\nbytes.\n")), null, null);

    private sealed class Documents(int collisions, CancellationTokenSource? cancellation = null) : IIndexDocumentStore
    {
        internal List<AdmittedUpload> Attempts { get; } = [];

        public UploadStoreResult Upload(AdmittedUpload upload, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Attempts.Add(upload);
            cancellation?.Cancel();
            return Attempts.Count <= collisions ? new UploadStoreResult.IdentityCollision()
                : new UploadStoreResult.Committed(new(upload.UploadId, upload.Destination, upload.Document.Id.Value,
                    upload.FolderId, upload.Document.OriginalFileName, upload.Bytes.Length), true);
        }

        public byte[] ReadDocument(Guid workspaceId, string shortKey, DocumentId id) =>
            throw new InvalidOperationException("Upload admission must not read document content.");
    }
}
