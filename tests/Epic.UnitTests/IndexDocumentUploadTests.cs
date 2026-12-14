using Epic.Index;
using Epic.Index.Domain;
using Epic.Testing;

namespace Epic.UnitTests;

[Property("Requirement", "index-upload-replay")]
public sealed class IndexDocumentUploadTests
{
    private readonly Storage _store = new();
    private IndexDocuments Sut => new(_store, _store);

    [Test]
    public async Task Upload_CandidateCollisionChangesOnlyTheDocumentIdentity()
    {
        // Arrange
        _store.Collisions = 1;
        UploadCommand command = Command();
        string requestHash = AdmittedUpload.Create(command, DocumentId.New()).RequestHash;

        // Act
        UploadResult result = await Sut.UploadAsync(command, CancellationToken.None);

        // Assert
        await Assert.That(result.Created).IsTrue();
        await Assert.That(_store.Candidates.Count).IsEqualTo(2);
        await Assert.That(_store.Candidates[1]).IsNotEqualTo(_store.Candidates[0]);
        await Assert.That(_store.Receipts).IsEquivalentTo(new[] { (result.Receipt, requestHash) });
        await Assert.That(result.Receipt.UploadId).IsEqualTo(command.UploadId);
        await Assert.That(result.Receipt.DocumentId).IsEqualTo(_store.Candidates[1]);
    }

    [Test]
    public async Task Upload_EightCollisionsStopWithoutReturningAFalseAcknowledgement()
    {
        // Arrange
        _store.Collisions = 8;

        // Act
        Func<Task> act = () => Sut.UploadAsync(Command(), CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<UploadConflictException>();

        await Assert.That(_store.Candidates.Distinct().Count()).IsEqualTo(8);
        await Assert.That(_store.Receipts).IsEmpty();
    }

    [Test]
    public async Task Upload_CancellationBetweenCandidatesStopsBeforeAnotherStorageAttempt()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        _store.Collisions = 8;
        _store.Cancellation = cancellation;

        // Act
        Func<Task> act = () => Sut.UploadAsync(Command(), cancellation.Token);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();

        await Assert.That(_store.Candidates).HasSingleItem();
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

    // Holds one index with every folder that is asked for. The first candidates are identities that other content holds.
    private sealed class Storage : IIndexUnitOfWork, IIndexSession, IIndexRepository, IIndexFolderRepository, IIndexDocumentRepository,
        IDocumentPayloads
    {
        internal int Collisions { get; set; }
        internal CancellationTokenSource? Cancellation { get; set; }
        internal List<string> Candidates { get; } = [];
        internal List<(UploadReceipt Receipt, string RequestHash)> Receipts { get; } = [];

        public IIndexRepository Indexes => this;
        public IIndexFolderRepository Folders => this;
        public IIndexDocumentRepository Documents => this;
        public IDossierRepository Dossiers => throw new InvalidOperationException("An upload must not read dossiers.");

        public Task<T> ReadAsync<T>(IndexScope scope, Func<IIndexSession, Task<T>> read, CancellationToken cancellationToken) => read(this);

        public async Task<T> WriteAsync<T>(IndexScope scope, string unconfirmed, Func<IIndexSession, Task<IndexWrite<T>>> write,
            CancellationToken cancellationToken) => (await write(this)).Value;

        Task<IndexEntry?> IIndexRepository.FindAsync(string shortKey, CancellationToken cancellationToken) =>
            Task.FromResult<IndexEntry?>(new(Guid.Empty, shortKey, "Research", ""));

        void IIndexRepository.Add(KnowledgeIndex index) => throw new InvalidOperationException("An upload must not create an index.");

        public Task<bool> ExistsAsync(string shortKey, Guid folderId, CancellationToken cancellationToken) => Task.FromResult(true);

        Task<Guid?> IIndexFolderRepository.FindAsync(string shortKey, string name, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("An upload names its folder by ID.");

        Task<IReadOnlyList<IndexFolder>> IIndexFolderRepository.ListAsync(string shortKey, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("An upload must not list folders.");

        Task<IReadOnlyList<IndexFolder>> IIndexFolderRepository.ListAsync(string shortKey, Guid? after, int count,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("An upload must not list folders.");

        void IIndexFolderRepository.Add(string shortKey, Folder folder) => throw new InvalidOperationException("An upload must not make a folder.");

        Task<RetainedDocument?> IIndexDocumentRepository.FindAsync(string shortKey, string documentId, CancellationToken cancellationToken)
        {
            // An upload that passes asks for its identity again inside the write.
            if (Candidates.LastOrDefault() != documentId)
            {
                Candidates.Add(documentId);
            }

            Cancellation?.Cancel();
            return Task.FromResult(Candidates.Count <= Collisions
                ? new RetainedDocument(new(documentId, Guid.Empty, "Other", "", 1, "Other.md"), "The digest of other content")
                : null);
        }

        public Task<bool> IsFileNameTakenAsync(Guid folderId, string fileName, CancellationToken cancellationToken) => Task.FromResult(false);

        Task<IReadOnlyList<IndexDocument>> IIndexDocumentRepository.ListAsync(string shortKey, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("An upload must not list documents.");

        Task<IReadOnlyList<IndexDocument>> IIndexDocumentRepository.ListAsync(string shortKey, string? after, int count,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("An upload must not list documents.");

        public Task<DossierSource[]> ForDossierAsync(string shortKey, IReadOnlyCollection<string> documentIds, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("An upload must not read dossier sources.");

        public IndexDocument Add(string shortKey, Guid folderId, MarkdownDocument document, string digest, ReadOnlyMemory<byte> bytes) =>
            new(document.Id.Value, folderId, document.Title, document.Description, document.Size, document.OriginalFileName);

        public Task<RetainedUpload?> FindReceiptAsync(Guid uploadId, CancellationToken cancellationToken) => Task.FromResult<RetainedUpload?>(null);

        public void AddReceipt(UploadReceipt receipt, string requestHash) => Receipts.Add((receipt, requestHash));

        public Task KeepAsync(PayloadReference reference, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken) => Task.CompletedTask;

        Task<byte[]?> IDocumentPayloads.FindAsync(PayloadReference reference, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Upload admission must not read document content.");
    }
}
