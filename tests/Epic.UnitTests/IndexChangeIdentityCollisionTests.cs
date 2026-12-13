using Epic.Index;
using Epic.Index.Domain;
using Epic.Requests;

namespace Epic.UnitTests;

/// <summary>
/// Verifies what a typed request that stores a document does when the generated document ID is taken: it tries
/// other IDs, a bounded number of times, as <see cref="IndexDocumentUploadTests"/> shows for an upload through the
/// other doors.
/// </summary>
[Property("Requirement", "request-pipeline")]
public sealed class IndexChangeIdentityCollisionTests
{
    private const string Content = "Exact\r\nbytes.\n";
    private static readonly IndexDestination s_destination = new(new("9a8d0e88-16d9-4a3c-8d7a-5bd6ff26b902"), "research");
    private static readonly IndexRequest s_request = new(
        new(new("5b0f5f0e-6f0f-4c43-8d4b-2a4f6f7a1c11"), "index.add_document", 1, "fingerprint", "target", new(RequestDoor.ModelTool), Confirmed: false),
        RequestBudget.None);
    private readonly Changes _store = new();

    private IndexChanges Sut => new(_store);

    /// <summary>
    /// The attempt that finds a free ID commits, and the attempts differ in nothing but the ID of the document.
    /// </summary>
    /// <param name="collisions">How many IDs are taken before one is free.</param>
    [Test]
    [Arguments(1)]
    [Arguments(7)]
    public async Task AddDocument_AfterCollisions_CommitsTheSameDocumentUnderAFreeId(int collisions)
    {
        // Arrange
        _store.Collisions = collisions;

        // Act
        IndexChange change = Add(CancellationToken.None);

        // Assert
        await Assert.That(_store.Attempts.Count).IsEqualTo(collisions + 1);
        await Assert.That(_store.Attempts.Select(document => document.Document.Id.Value).Distinct().Count()).IsEqualTo(collisions + 1);
        await Assert.That(_store.Attempts.Select(WithoutId).Distinct()).HasSingleItem();
        await Assert.That(((IndexChange.Committed)change).Made.Effects.Single().Address)
            .IsEqualTo(IndexAddress.OfDocument(s_destination.WorkspaceId, s_destination.ShortKey, _store.Attempts[^1].Document.Id.Value));
    }

    /// <summary>
    /// The eighth collision ends the request with a failure, so no ninth ID is tried and nothing is acknowledged.
    /// </summary>
    [Test]
    public async Task AddDocument_EightCollisions_StopsWithoutAnAcknowledgement()
    {
        // Arrange
        _store.Collisions = int.MaxValue;

        // Act
        Func<IndexChange> act = () => Add(CancellationToken.None);

        // Assert
        UploadConflictException failure = (await Assert.That(act).ThrowsExactly<UploadConflictException>())!;
        await Assert.That(failure.Message).IsEqualTo("Epic could not reserve a document ID. Retry the request.");
        await Assert.That(_store.Attempts.Count).IsEqualTo(8);
    }

    /// <summary>
    /// A request that is cancelled after a collision does not reach the store again.
    /// </summary>
    [Test]
    public async Task AddDocument_CancelledBetweenTwoAttempts_StopsBeforeTheNextOne()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        _store.Collisions = int.MaxValue;
        _store.Cancellation = cancellation;

        // Act
        Func<IndexChange> act = () => Add(cancellation.Token);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(_store.Attempts).HasSingleItem();
    }

    /// <summary>
    /// A refusal for any other reason is the answer of the request. No other ID would change it.
    /// </summary>
    [Test]
    public async Task AddDocument_RefusedForAnotherReason_IsNotTriedAgain()
    {
        // Arrange
        var refusal = new IndexChange.Refused(new IndexChangeRefusal.AlreadyExists("A document with that filename already exists in this folder."));
        _store.Answer = refusal;

        // Act
        IndexChange change = Add(CancellationToken.None);

        // Assert
        await Assert.That(change).IsEqualTo(refusal);
        await Assert.That(_store.Attempts).HasSingleItem();
    }

    private IndexChange Add(CancellationToken cancellationToken) =>
        Sut.AddDocument(s_request, s_destination, "Decisions", "Evidence.md", Content, "Evidence 1", "What was seen.", cancellationToken);

    // Everything of an admitted document that a new candidate must leave as it was.
    private static object WithoutId(AdmittedDocument document) => (document.RequestId, document.Destination, document.FolderName, document.Digest,
        document.Document.OriginalFileName, document.Document.Size, document.Document.Title, document.Document.Description);

    /// <summary>
    /// Answers a number of collisions before it commits, and cancels the request at its first attempt when asked to.
    /// </summary>
    private sealed class Changes : IIndexChangeStore
    {
        internal int Collisions { get; set; }
        internal IndexChange? Answer { get; set; }
        internal CancellationTokenSource? Cancellation { get; set; }
        internal List<AdmittedDocument> Attempts { get; } = [];

        // It does not look at the token itself, so a test sees the check that the application makes.
        public IndexChange AddDocument(AdmittedDocument document, IndexRequest request, CancellationToken cancellationToken)
        {
            Attempts.Add(document);
            Cancellation?.Cancel();
            return Attempts.Count <= Collisions
                ? new IndexChange.Refused(new IndexChangeRefusal.IdentityCollision())
                : Answer ?? new IndexChange.Committed(IndexReceipts.DocumentAdded(document, folderMade: false), Repeated: false);
        }

        public IndexChange CreateIndex(KnowledgeIndex index, IndexRequest request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A request that stores a document must not create an index.");
    }
}
