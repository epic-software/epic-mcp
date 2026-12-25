using Epic.Index;
using Epic.Index.Domain;

namespace Epic.UnitTests;

/// <summary>
/// Keeps the indexes of one workspace in memory behind the ports of the storage, and notes every call that a test
/// orders by: a read, the keeping of bytes, a write, what the write stages and whether it commits.
/// </summary>
/// <remarks>
/// It answers what it retains and decides nothing, as a storage does. What a write stages is retained only when the
/// write commits: a write that answers without one, or that throws, leaves the state as it was. Queries that no tested
/// path needs refuse, so a use case that starts to need one fails the test instead of reading an answer that was never
/// set up. The paged lists answer from what it retains, in the order of <see cref="Guid.CompareTo(Guid)"/> and of an
/// ordinal comparison of text.
/// </remarks>
internal sealed class IndexMemoryStorage : IIndexUnitOfWork, IIndexSession, IIndexRepository, IIndexFolderRepository,
    IIndexDocumentRepository, IDossierRepository, IDocumentPayloads
{
    private readonly Dictionary<string, IndexEntry> _indexes = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, (string ShortKey, string Name)> _folders = [];
    private readonly Dictionary<(string ShortKey, string DocumentId), RetainedDocument> _documents = [];
    private readonly HashSet<(Guid FolderId, string FileName)> _takenFileNames = [];
    private readonly Dictionary<Guid, RetainedUpload> _receipts = [];
    private readonly List<(string ShortKey, SavedRevision Revision)> _revisions = [];

    // What the running write staged, applied in order when it commits; null outside a write.
    private List<Action>? _staged;

    /// <summary>
    /// The calls in the order they came: ReadAsync, KeepAsync, WriteAsync, the stagings of a write, and Commit.
    /// </summary>
    internal List<string> Calls { get; } = [];

    /// <summary>
    /// The scopes of the reads and the writes, in the order they came.
    /// </summary>
    internal List<IndexScope> Scopes { get; } = [];

    /// <summary>
    /// Runs once at the start of the next write, before it reads: the change of another writer that commits between
    /// the read of a use case and its write.
    /// </summary>
    internal Action? BeforeNextWrite { get; set; }

    /// <summary>
    /// The bytes handed to <see cref="IDocumentPayloads.KeepAsync"/>, with their reference.
    /// </summary>
    internal List<(PayloadReference Reference, byte[] Bytes)> Kept { get; } = [];

    /// <summary>
    /// The documents that writes staged, whether or not they committed.
    /// </summary>
    internal List<IndexDocument> AddedDocuments { get; } = [];

    /// <summary>
    /// The upload receipts that writes staged, with the hash of their request, whether or not they committed.
    /// </summary>
    internal List<(UploadReceipt Receipt, string RequestHash)> AddedReceipts { get; } = [];

    /// <summary>
    /// The dossier revisions that writes staged, whether or not they committed.
    /// </summary>
    internal List<DossierRevisionPlan> AddedPlans { get; } = [];

    public IIndexRepository Indexes => this;

    /// <summary>
    /// A replay or identity conflict must survive an unavailable folder reader.
    /// </summary>
    internal bool FailOnFolderRead { get; set; }

    public IIndexFolderRepository Folders => FailOnFolderRead
        ? throw new InvalidOperationException("The retained ID already settles this copy.")
        : this;

    public IIndexDocumentRepository Documents => this;

    public IDossierRepository Dossiers => this;

    internal void AddIndex(IndexEntry index) => _indexes.Add(index.ShortKey, index);

    internal void AddFolder(string shortKey, Guid folderId, string name) => _folders.Add(folderId, (shortKey, name));

    internal void AddDocument(string shortKey, RetainedDocument retained)
    {
        _documents.Add((shortKey, retained.Document.Id), retained);
        _takenFileNames.Add((retained.Document.FolderId, IndexNameKey.Write(retained.Document.OriginalFileName)));
    }

    internal void AddReceipt(Guid uploadId, RetainedUpload retained) => _receipts.Add(uploadId, retained);

    internal void AddRevision(string shortKey, DossierEntry entry, int sequence, string requestHash) =>
        _revisions.Add((shortKey, new SavedRevision(entry, sequence, requestHash)));

    public Task<T> ReadAsync<T>(IndexScope scope, Func<IIndexReadSession, Task<T>> read, CancellationToken cancellationToken)
    {
        Calls.Add("ReadAsync");
        Scopes.Add(scope);
        return read(this);
    }

    public async Task<T> WriteAsync<T>(IndexScope scope, string unconfirmed, Func<IIndexSession, Task<IndexWrite<T>>> write,
        CancellationToken cancellationToken)
    {
        Action? anotherWriter = BeforeNextWrite;
        BeforeNextWrite = null;
        anotherWriter?.Invoke();
        Calls.Add("WriteAsync");
        Scopes.Add(scope);
        _staged = [];
        try
        {
            IndexWrite<T> result = await write(this);
            if (result.HasWrite)
            {
                Calls.Add("Commit");
                _staged.ForEach(static apply => apply());
            }

            return result.Value;
        }
        finally
        {
            _staged = null;
        }
    }

    Task<IndexEntry?> IIndexQueries.FindAsync(string shortKey, CancellationToken cancellationToken) =>
        Task.FromResult(_indexes.GetValueOrDefault(shortKey));

    void IIndexRepository.Add(KnowledgeIndex index) => throw new InvalidOperationException("No tested path makes an index.");

    Task<bool> IIndexFolderQueries.ExistsAsync(string shortKey, Guid folderId, CancellationToken cancellationToken) =>
        Task.FromResult(_folders.TryGetValue(folderId, out (string ShortKey, string Name) folder) && folder.ShortKey == shortKey);

    Task<Guid?> IIndexFolderQueries.FindAsync(string shortKey, string name, CancellationToken cancellationToken) =>
        Task.FromResult<Guid?>(_folders
            .Where(folder => folder.Value.ShortKey == shortKey && string.Equals(folder.Value.Name, name, StringComparison.OrdinalIgnoreCase))
            .Select(static folder => (Guid?)folder.Key)
            .FirstOrDefault());

    Task<IReadOnlyList<IndexFolder>> IIndexFolderQueries.ListAsync(string shortKey, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No tested path lists folders.");

    Task<IReadOnlyList<IndexFolder>> IIndexFolderQueries.ListAsync(string shortKey, Guid? after, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        Guid workspace = _indexes.GetValueOrDefault(shortKey)?.WorkspaceId ?? Guid.Empty;
        return Task.FromResult<IReadOnlyList<IndexFolder>>([.. _folders
            .Where(folder => folder.Value.ShortKey == shortKey && (after is not { } last || folder.Key.CompareTo(last) > 0))
            .OrderBy(static folder => folder.Key)
            .Take(count)
            .Select(folder => new IndexFolder(folder.Key, workspace, shortKey, folder.Value.Name))]);
    }

    void IIndexFolderRepository.Add(string shortKey, Folder folder) =>
        Stage("Folders.Add", () => AddFolder(shortKey, folder.Id, folder.Name));

    Task<RetainedDocument?> IIndexDocumentQueries.FindAsync(string shortKey, string documentId, CancellationToken cancellationToken) =>
        Task.FromResult(_documents.GetValueOrDefault((shortKey, documentId)));

    Task<bool> IIndexDocumentQueries.IsFileNameTakenAsync(Guid folderId, string fileName, CancellationToken cancellationToken) =>
        Task.FromResult(_takenFileNames.Contains((folderId, IndexNameKey.Write(fileName))));

    Task<IReadOnlyList<IndexDocument>> IIndexDocumentQueries.ListAsync(string shortKey, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No tested path lists documents.");

    Task<IReadOnlyList<IndexDocument>> IIndexDocumentQueries.ListAsync(string shortKey, string? after, int count,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        return Task.FromResult<IReadOnlyList<IndexDocument>>([.. _documents
            .Where(document => document.Key.ShortKey == shortKey
                && (after is null || string.CompareOrdinal(document.Key.DocumentId, after) > 0))
            .OrderBy(static document => document.Key.DocumentId, StringComparer.Ordinal)
            .Take(count)
            .Select(static document => document.Value.Document)]);
    }

    Task<DossierSource[]> IIndexDocumentQueries.ForDossierAsync(string shortKey, IReadOnlyCollection<string> documentIds,
        CancellationToken cancellationToken) =>
        Task.FromResult<DossierSource[]>([.. documentIds
            .Where(id => _documents.ContainsKey((shortKey, id)))
            .Select(id => _documents[(shortKey, id)])
            .Select(static retained => new DossierSource(retained.Document.Id, retained.Document.OriginalFileName, retained.Document.Size,
                retained.Digest))]);

    IndexDocument IIndexDocumentRepository.Add(string shortKey, Guid folderId, MarkdownDocument document, string digest, ReadOnlyMemory<byte> bytes)
    {
        var added = new IndexDocument(document.Id.Value, folderId, document.Title, document.Description, document.Size,
            document.OriginalFileName);
        AddedDocuments.Add(added);
        Stage("Documents.Add", () => AddDocument(shortKey, new RetainedDocument(added, digest)));
        return added;
    }

    Task<RetainedUpload?> IIndexDocumentQueries.FindReceiptAsync(Guid uploadId, CancellationToken cancellationToken) =>
        Task.FromResult(_receipts.GetValueOrDefault(uploadId));

    void IIndexDocumentRepository.AddReceipt(UploadReceipt receipt, string requestHash)
    {
        AddedReceipts.Add((receipt, requestHash));
        Stage("Documents.AddReceipt", () => AddReceipt(receipt.UploadId,
            new RetainedUpload(receipt.Destination.ShortKey, receipt.DocumentId, requestHash, () => receipt)));
    }

    Task<IReadOnlyList<DossierEntry>> IDossierQueries.ListHeadsAsync(string shortKey, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No tested path lists dossiers.");

    Task<IReadOnlySet<DossierVersion>> IDossierQueries.RetainedAsync(string shortKey, IReadOnlyCollection<DossierVersion> versions,
        CancellationToken cancellationToken) => Task.FromResult<IReadOnlySet<DossierVersion>>(_revisions
            .Where(saved => saved.ShortKey == shortKey)
            .Select(saved => new DossierVersion(saved.Revision.Entry.Id, saved.Revision.Entry.RevisionId))
            .Where(versions.Contains).ToHashSet());

    Task<IReadOnlyList<DossierEntry>> IDossierQueries.ListHeadsAsync(string shortKey, Guid? after, int count,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        return Task.FromResult<IReadOnlyList<DossierEntry>>([.. _revisions
            .Where(saved => saved.ShortKey == shortKey && (after is not { } last || saved.Revision.Entry.Id.CompareTo(last) > 0))
            .GroupBy(static saved => saved.Revision.Entry.Id)
            .OrderBy(static dossier => dossier.Key)
            .Take(count)
            .Select(static dossier => dossier.MaxBy(static saved => saved.Revision.Sequence).Revision.Entry)]);
    }

    Task<ISavedDossier?> IDossierQueries.FindAsync(string shortKey, Guid dossierId, Guid? revisionId, CancellationToken cancellationToken) =>
        Task.FromResult<ISavedDossier?>(_revisions
            .Where(saved => saved.ShortKey == shortKey && saved.Revision.Entry.Id == dossierId
                && (revisionId is null || saved.Revision.Entry.RevisionId == revisionId))
            .Select(static saved => saved.Revision)
            .OrderByDescending(static revision => revision.Sequence)
            .FirstOrDefault());

    Task<bool> IDossierQueries.IsDossierUsedAsync(Guid dossierId, CancellationToken cancellationToken) =>
        Task.FromResult(_revisions.Any(saved => saved.Revision.Entry.Id == dossierId));

    Task<bool> IDossierQueries.IsRevisionUsedAsync(Guid revisionId, CancellationToken cancellationToken) =>
        Task.FromResult(_revisions.Any(saved => saved.Revision.Entry.RevisionId == revisionId));

    Task<IReadOnlyDictionary<Guid, Guid>> IDossierQueries.FindPageOwnersAsync(IReadOnlyCollection<Guid> pageIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, Guid>>(new Dictionary<Guid, Guid>());

    Task<IReadOnlyDictionary<Guid, Guid>> IDossierQueries.FindUnchangedPagesAsync(ISavedDossier head, IReadOnlyCollection<DossierPage> pages,
        CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No tested path pins a page of a dossier that has one.");

    Task<IReadOnlyDictionary<Guid, RetainedStatement>> IDossierQueries.FindStatementsAsync(ISavedDossier head,
        IReadOnlyCollection<Guid> revisionIds, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No tested path saves statements over a head.");

    void IDossierRepository.Add(string shortKey, DossierRevisionPlan plan)
    {
        AddedPlans.Add(plan);
        Dossier subject = plan.Revision.Dossier;
        Stage("Dossiers.Add", () => AddRevision(shortKey, new(subject.Id, plan.Revision.RevisionId, subject.Title, subject.Description),
            plan.Sequence, plan.RequestHash));
    }

    Task IDossierRepository.AddSuccessorAsync(string shortKey, ISavedDossier head, DossierSuccessor successor,
        CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No tested path attaches a source.");

    public Task KeepAsync(PayloadReference reference, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        Calls.Add("KeepAsync");
        Kept.Add((reference, bytes.ToArray()));
        return Task.CompletedTask;
    }

    Task<byte[]?> IDocumentPayloads.FindAsync(PayloadReference reference, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No tested path reads the bytes of a document.");

    // Notes a staging in the order of the calls and keeps its change until the write commits.
    private void Stage(string call, Action apply)
    {
        Calls.Add(call);
        (_staged ?? throw new InvalidOperationException("A storage stages only inside a write.")).Add(apply);
    }

    // A saved revision that answers its entry, its place and the hash of its request, and nothing that a save does not read.
    private sealed class SavedRevision(DossierEntry entry, int sequence, string requestHash) : ISavedDossier
    {
        public DossierEntry Entry { get; } = entry;

        public string ExecutiveSummary => throw Unread();

        public int Sequence { get; } = sequence;

        public string RequestHash { get; } = requestHash;

        public Task<DossierPageSnapshot> MainPageAsync(CancellationToken cancellationToken) => throw Unread();

        public Task<DossierPageSnapshot> PageAsync(Guid pageId, CancellationToken cancellationToken) => throw Unread();

        public Task<DossierLink[]> LinksAsync(CancellationToken cancellationToken) => throw Unread();

        public Task<DossierSource[]> SourcesAsync(CancellationToken cancellationToken) => throw Unread();

        public Task<bool> AttachesAsync(DocumentId documentId, CancellationToken cancellationToken) => throw Unread();

        public Task<DossierStatementDraft[]> StatementsAsync(IEnumerable<DossierPageSnapshot> pages, CancellationToken cancellationToken) =>
            throw Unread();

        public Task<(DossierDraft Draft, DossierSource[] Sources)> DraftAsync(CancellationToken cancellationToken) => throw Unread();

        public Task<DossierActivitySnapshot[]> HistoryAsync(int? beforeSequence, int limit, CancellationToken cancellationToken) =>
            throw Unread();

        private static InvalidOperationException Unread() => new("A save reads no more of a revision than its entry, place and hash.");
    }
}
