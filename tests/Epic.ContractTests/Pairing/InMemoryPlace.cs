using System.Text.Json;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Pairing;

namespace Epic.ContractTests.Pairing;

/// <summary>
/// Keeps the indexes of one place in memory: this PC or the host of a test.
/// </summary>
/// <remarks>
/// <para>
/// It holds the calls that the pairing makes to what the real storage holds them to. A save must follow the newest
/// revision, the same revision ID with the same draft is answered as a repeat, and a dossier ID is used once in a
/// workspace. A document that is admitted under an ID answers created or already there, or a conflict when the ID
/// holds other content or the filename is taken in the folder. A folder whose name exists is a conflict.
/// </para>
/// <para>
/// Every write that a caller makes through the operations is counted before it is carried out, also when it is then
/// refused. One write at a time can be told to fail: as a throttle, as a refusal, or after it stored, as an answer
/// that was lost. What a test stores to arrange its case is not counted. An operation that the place does not offer is
/// refused, as the storage of a host refuses it before it sends anything.
/// </para>
/// </remarks>
internal sealed class InMemoryPlace : IPairedPlace
{
    /// <summary>
    /// What a write that the place throttles is told.
    /// </summary>
    internal const string Throttled = "The host is handling too many requests. Try again later.";

    /// <summary>
    /// What a write that the place refuses is told.
    /// </summary>
    internal const string Refused = "The host refused the values of this operation.";

    /// <summary>
    /// What a caller of an operation is told that the place does not offer.
    /// </summary>
    internal const string NotOffered = "The host does not offer this operation.";

    /// <summary>
    /// What a write is told that the place stored and whose answer was lost.
    /// </summary>
    internal const string AnswerLost = "The host did not confirm whether it stored this.";

    private readonly List<IndexWorkspace> _workspaces = [];
    private readonly Dictionary<IndexDestination, StoredIndex> _indexes = [];
    private readonly Dictionary<string, byte[]> _served = new(StringComparer.Ordinal);
    private int _failingWrite;
    private Exception? _failure;
    private bool _storesBeforeItFails;

    /// <summary>
    /// Gets the number of writes that callers made through the operations, refused ones included.
    /// </summary>
    internal int Writes { get; private set; }

    /// <summary>
    /// Gets or sets the operations that the place offers, by their names in <see cref="IndexContractOperations"/>. A
    /// call of another one is refused before anything is counted or stored.
    /// </summary>
    internal IReadOnlyCollection<string> Offered { get; set; } = IndexContractOperations.All;

    /// <summary>
    /// Gets or sets the size of the largest document that the place takes, or <see langword="null"/> for no limit.
    /// </summary>
    internal long? LargestDocument { get; set; }

    /// <summary>
    /// Gets how often callers asked whether a document fits.
    /// </summary>
    internal int RoomQuestions { get; private set; }

    /// <summary>
    /// Gets how often callers read the catalog. Each reading of a place for a comparison begins with it.
    /// </summary>
    internal int CatalogReads { get; private set; }

    /// <inheritdoc />
    public IIndexRevisionLookup? RevisionLookup { get; init; }

    /// <summary>
    /// Gets the number of originals that callers read.
    /// </summary>
    internal int OriginalReads { get; private set; }

    /// <summary>
    /// Counts successful revision reads, including those used for source evidence.
    /// </summary>
    internal int DossierReads { get; private set; }

    /// <summary>
    /// Gets or sets what happens in the place just before a draft is read, or <see langword="null"/> for nothing.
    /// </summary>
    internal Action? BeforeDraftRead { get; set; }

    /// <summary>
    /// Makes the place answer a read of an original with other bytes than it stores, as after a transfer that went wrong.
    /// </summary>
    /// <param name="documentId">The ID of the document.</param>
    /// <param name="bytes">What the read gives, or <see langword="null"/> for the stored bytes again.</param>
    internal void ServesOriginalAs(string documentId, byte[]? bytes)
    {
        if (bytes is null)
        {
            _served.Remove(documentId);
        }
        else
        {
            _served[documentId] = bytes;
        }
    }

    /// <summary>
    /// Makes the write that is the given number of writes away fail as a throttle. The write is counted and stores nothing.
    /// </summary>
    /// <param name="next">1 for the next write, 2 for the one after it, and so on.</param>
    internal void ThrottleWrite(int next) => FailWrite(next, new IndexThrottledException(Throttled, TimeSpan.FromSeconds(30)), stores: false);

    /// <summary>
    /// Makes the write that is the given number of writes away fail as a refusal of that one thing. The write is
    /// counted and stores nothing.
    /// </summary>
    /// <param name="next">1 for the next write, 2 for the one after it, and so on.</param>
    internal void RefuseWrite(int next) => FailWrite(next, new IndexRuleException(Refused), stores: false);

    /// <summary>
    /// Loses the answer of the write that is the given number of writes away: the place stores it, and the caller is
    /// told that the outcome is unknown.
    /// </summary>
    /// <param name="next">1 for the next write, 2 for the one after it, and so on.</param>
    internal void LoseAnswerOfWrite(int next) =>
        FailWrite(next, new IndexCommitUnknownException(AnswerLost, new TimeoutException()), stores: true);

    /// <summary>
    /// Registers a workspace.
    /// </summary>
    /// <param name="workspaceId">The ID of the workspace.</param>
    internal void HasWorkspace(Guid workspaceId) => _workspaces.Add(new(workspaceId, "EPIC", "Epic"));

    /// <summary>
    /// Stores an index in a workspace that the place has.
    /// </summary>
    /// <param name="index">The workspace ID and the short key.</param>
    /// <param name="title">The title of the index.</param>
    /// <param name="description">What the index collects.</param>
    internal void HasIndex(IndexDestination index, string title = "Technical designs", string description = "What was decided, and why.") =>
        Create(index.WorkspaceId, index.ShortKey, title, description);

    /// <summary>
    /// Stores a folder.
    /// </summary>
    /// <param name="index">The index that takes the folder.</param>
    /// <param name="name">The name of the folder.</param>
    internal void HasFolder(IndexDestination index, string name) => AddFolder(index.WorkspaceId, index.ShortKey, name);

    /// <summary>
    /// Stores a document under a given ID, and its folder when the index has none of that name.
    /// </summary>
    /// <param name="index">The index that takes the document.</param>
    /// <param name="documentId">The ID of the document.</param>
    /// <param name="folder">The name of its folder.</param>
    /// <param name="fileName">Its filename.</param>
    /// <param name="bytes">Its bytes as uploaded.</param>
    /// <param name="title">Its title, or null for the filename without its ending.</param>
    /// <param name="description">Its description, or null for none.</param>
    internal void HasDocument(IndexDestination index, string documentId, string folder, string fileName, byte[] bytes, string? title = null,
        string? description = null)
    {
        if (!Require(index.WorkspaceId, index.ShortKey).Folders.Any(held => SameName(held.Name, folder)))
        {
            HasFolder(index, folder);
        }

        Admit(new(index, documentId, folder, fileName, title, description, Convert.ToBase64String(bytes)));
    }

    /// <summary>
    /// Gives a document another title and description, as a summary that is saved for it does.
    /// </summary>
    /// <param name="index">The index that holds the document.</param>
    /// <param name="documentId">The ID of the document.</param>
    /// <param name="title">Its new title.</param>
    /// <param name="description">Its new description.</param>
    internal void HasSummary(IndexDestination index, string documentId, string title, string description)
    {
        List<StoredDocument> documents = Require(index.WorkspaceId, index.ShortKey).Documents;
        int at = documents.FindIndex(held => held.Document.Id == documentId);
        documents[at] = documents[at] with { Document = documents[at].Document with { Title = title, Description = description } };
    }

    /// <summary>
    /// Replaces the stored bytes as if another valid copy of the database were restored.
    /// </summary>
    /// <param name="index">The index that holds the document.</param>
    /// <param name="documentId">The retained ID of the document.</param>
    /// <param name="bytes">The bytes in the restored copy.</param>
    internal void RestoresDocument(IndexDestination index, string documentId, byte[] bytes)
    {
        List<StoredDocument> documents = Require(index.WorkspaceId, index.ShortKey).Documents;
        int at = documents.FindIndex(held => held.Document.Id == documentId);
        documents[at] = new(documents[at].Document with { Size = bytes.LongLength }, bytes);
    }

    /// <summary>
    /// Saves a revision of a dossier, under the rules of a save.
    /// </summary>
    /// <param name="index">The index that holds the dossier.</param>
    /// <param name="draft">The draft with its revision ID and the revision it follows.</param>
    internal void HasRevision(IndexDestination index, DossierDraft draft) => Save(index.WorkspaceId, index.ShortKey, draft);

    /// <summary>
    /// Lists the revisions of a dossier, oldest first.
    /// </summary>
    /// <param name="index">The index that holds the dossier.</param>
    /// <param name="dossierId">The ID of the dossier.</param>
    /// <returns>The revision IDs; empty when the place does not hold the dossier.</returns>
    internal IReadOnlyList<Guid> RevisionsOf(IndexDestination index, Guid dossierId) =>
        _indexes.TryGetValue(index, out StoredIndex? stored) && stored.Dossiers.TryGetValue(dossierId, out List<DossierDraft>? chain)
            ? [.. chain.Select(revision => revision.RevisionId)]
            : [];

    /// <inheritdoc/>
    public Task RequireAsync(string operation, CancellationToken cancellationToken) => ReadAsync(() =>
    {
        Demand(operation);
        return true;
    }, cancellationToken);

    /// <inheritdoc/>
    public Task<bool> HasRoomForAsync(AdmitDocumentCommand document, long size, CancellationToken cancellationToken) =>
        ReadAsync(() =>
        {
            RoomQuestions++;
            return LargestDocument is not { } largest || size <= largest;
        }, cancellationToken);

    /// <inheritdoc/>
    public Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken) => ReadAsync(() =>
    {
        CatalogReads++;
        return new IndexCatalog([.. _workspaces],
            [.. _indexes.Values.Select(index => index.Entry).OrderBy(entry => entry.Title, StringComparer.Ordinal)]);
    }, cancellationToken);

    /// <inheritdoc/>
    public Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) => ReadAsync(() =>
    {
        StoredIndex index = Require(workspaceId, shortKey);
        return new IndexSources([.. index.Folders.OrderBy(folder => folder.Name, StringComparer.Ordinal)],
            [.. index.Documents.Select(document => document.Document).OrderBy(document => document.Title, StringComparer.Ordinal)]);
    }, cancellationToken);

    /// <inheritdoc/>
    public Task<IndexEntry> CreateIndexAsync(Guid workspaceId, string shortKey, string title, string description,
        CancellationToken cancellationToken) =>
        WriteAsync(IndexContractOperations.CreateIndex, () => Create(workspaceId, shortKey, title, description), cancellationToken);

    /// <inheritdoc/>
    public Task<IndexFolder> CreateFolderAsync(Guid workspaceId, string shortKey, string name, CancellationToken cancellationToken) =>
        WriteAsync(IndexContractOperations.CreateFolder, () => AddFolder(workspaceId, shortKey, name), cancellationToken);

    /// <inheritdoc/>
    public Task<byte[]> ReadOriginalAsync(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken) =>
        ReadAsync(() =>
        {
            Demand(IndexContractOperations.ReadDocumentOriginal);
            OriginalReads++;
            StoredDocument stored = Require(workspaceId, shortKey).Documents.FirstOrDefault(held => held.Document.Id == documentId)
                ?? throw new IndexNotFoundException("The document is unavailable in this index.");
            return _served.GetValueOrDefault(documentId) ?? stored.Bytes;
        }, cancellationToken);

    /// <inheritdoc/>
    public Task<AdmitDocumentResult> AdmitDocumentAsync(AdmitDocumentCommand command, CancellationToken cancellationToken) =>
        WriteAsync(IndexContractOperations.AdmitDocument, () => Admit(command), cancellationToken);

    /// <inheritdoc/>
    public Task<IReadOnlyList<DossierEntry>> ListDossiersAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        ReadAsync<IReadOnlyList<DossierEntry>>(() =>
        {
            Demand(IndexContractOperations.ListDossiers);
            return [.. Require(workspaceId, shortKey).Dossiers.Values
                .Select(chain => Entry(chain[^1])).OrderBy(entry => entry.Title, StringComparer.Ordinal)];
        }, cancellationToken);

    /// <inheritdoc/>
    public Task<DossierEntry> SaveDossierAsync(Guid workspaceId, string shortKey, DossierDraft draft, CancellationToken cancellationToken) =>
        WriteAsync(IndexContractOperations.SaveDossier, () => Save(workspaceId, shortKey, draft), cancellationToken);

    /// <inheritdoc/>
    public Task<DossierRead> ReadDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId,
        CancellationToken cancellationToken) => ReadAsync(() =>
    {
        Demand(IndexContractOperations.ReadDossier);
        StoredIndex index = Require(workspaceId, shortKey);
        DossierDraft revision = Find(index, dossierId, revisionId);
        DossierReads++;
        DossierSource[] sources = [.. index.Documents.Where(held => revision.SourceIds.Contains(held.Document.Id)).Select(held =>
            new DossierSource(held.Document.Id, held.Document.OriginalFileName, held.Document.Size, IndexRequestFingerprint.Digest(held.Bytes)))];
        return new DossierRead(Entry(revision), revision.ExecutiveSummary,
            new(revision.MainPage.Id, revision.RevisionId, revision.MainPage.Title, revision.MainPage.Markdown, []), [], sources);
    }, cancellationToken);

    /// <inheritdoc/>
    public Task<DossierDraft> EditDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, CancellationToken cancellationToken) =>
        ReadAsync(() =>
        {
            Demand(IndexContractOperations.ReadDossierDraft);
            BeforeDraftRead?.Invoke();
            DossierDraft newest = Find(Require(workspaceId, shortKey), dossierId, null);
            return newest with { ExpectedRevisionId = newest.RevisionId };
        }, cancellationToken);

    private IndexEntry Create(Guid workspaceId, string shortKey, string title, string description)
    {
        if (!_workspaces.Any(workspace => workspace.Id == workspaceId))
        {
            throw new IndexNotFoundException("Choose a registered Epic workspace.");
        }

        var entry = new IndexEntry(workspaceId, shortKey, title, description);
        return _indexes.TryAdd(new(workspaceId, shortKey), new(entry))
            ? entry
            : throw new IndexConflictException("An index with that key already exists in this workspace.");
    }

    private IndexFolder AddFolder(Guid workspaceId, string shortKey, string name)
    {
        StoredIndex index = Require(workspaceId, shortKey);
        if (index.Folders.Any(held => SameName(held.Name, name)))
        {
            throw new IndexConflictException("The folder name is already in use in this index.");
        }

        var folder = new IndexFolder(Guid.NewGuid(), workspaceId, shortKey, name);
        index.Folders.Add(folder);
        return folder;
    }

    // The admission rules are those of the application: the form of the ID, the filename, the metadata and the content.
    private AdmitDocumentResult Admit(AdmitDocumentCommand command)
    {
        var admitted = AdmittedCopy.Create(command);
        StoredIndex index = Require(command.Destination.WorkspaceId, command.Destination.ShortKey);
        IndexFolder folder = index.Folders.FirstOrDefault(held => SameName(held.Name, admitted.Folder))
            ?? throw new IndexNotFoundException("Choose a folder in this index.");
        string id = admitted.Document.Id.Value;
        if (index.Documents.FirstOrDefault(held => held.Document.Id == id) is { } sameId)
        {
            return sameId.Bytes.AsSpan().SequenceEqual(admitted.Bytes)
                ? new(sameId.Document, Created: false)
                : throw new IndexConflictException("The document ID holds other content in this index.");
        }

        if (index.Documents.Any(held => held.Document.FolderId == folder.Id && SameName(held.Document.OriginalFileName, admitted.Document.OriginalFileName)))
        {
            throw new IndexConflictException("A document with that filename already exists in this folder.");
        }

        var document = new IndexDocument(id, folder.Id, admitted.Document.Title, admitted.Document.Description, admitted.Bytes.Length,
            admitted.Document.OriginalFileName);
        index.Documents.Add(new(document, admitted.Bytes));
        return new(document, Created: true);
    }

    private DossierEntry Save(Guid workspaceId, string shortKey, DossierDraft draft)
    {
        StoredIndex index = Require(workspaceId, shortKey);
        index.Dossiers.TryGetValue(draft.DossierId, out List<DossierDraft>? chain);
        if (chain?.FirstOrDefault(revision => revision.RevisionId == draft.RevisionId) is { } repeated)
        {
            return Text(repeated) == Text(draft)
                ? Entry(repeated)
                : throw new IndexConflictException("This dossier revision ID was already used for a different draft.");
        }

        if (chain is null && draft.ExpectedRevisionId is not null)
        {
            throw new IndexNotFoundException($"This storage has no dossier with the ID {draft.DossierId} in this workspace.");
        }

        if (chain?[^1].RevisionId != draft.ExpectedRevisionId)
        {
            throw new IndexConflictException("The dossier changed. Reload its current revision before saving.");
        }

        if (chain is null && _indexes.Any(other => other.Key.WorkspaceId == workspaceId && other.Value.Dossiers.ContainsKey(draft.DossierId)))
        {
            throw new IndexRuleException($"The dossier {draft.DossierId} is in another index of this workspace.");
        }

        if (draft.SourceIds.FirstOrDefault(source => !index.Documents.Any(held => held.Document.Id == source)) is { } missing)
        {
            throw new IndexRuleException($"This index has no document {missing}.");
        }

        if (chain is null)
        {
            index.Dossiers.Add(draft.DossierId, chain = []);
        }

        chain.Add(draft);
        return Entry(draft);
    }

    private StoredIndex Require(Guid workspaceId, string shortKey) =>
        _indexes.GetValueOrDefault(new(workspaceId, shortKey)) ?? throw new IndexNotFoundException("Choose an index in this workspace.");

    private static DossierDraft Find(StoredIndex index, Guid dossierId, Guid? revisionId)
    {
        index.Dossiers.TryGetValue(dossierId, out List<DossierDraft>? chain);
        return (revisionId is null ? chain?[^1] : chain?.FirstOrDefault(revision => revision.RevisionId == revisionId))
            ?? throw new IndexNotFoundException("This dossier revision is unavailable in the selected index.");
    }

    private static DossierEntry Entry(DossierDraft revision) => new(revision.DossierId, revision.RevisionId, revision.Title, revision.Description ?? "");

    private static string Text(DossierDraft draft) => JsonSerializer.Serialize(draft, JsonSerializerOptions.Web);

    private static bool SameName(string one, string other) => IndexNameKey.Write(one) == IndexNameKey.Write(other);

    // An answer arrives later, as that of a storage over a network does.
    private static async Task<T> ReadAsync<T>(Func<T> read, CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        return read();
    }

    private void Demand(string operation)
    {
        if (!Offered.Contains(operation))
        {
            throw new IndexRuleException(NotOffered, IIndexOffer.RefusedMember);
        }
    }

    private async Task<T> WriteAsync<T>(string operation, Func<T> write, CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        Demand(operation);
        Writes++;
        if (_failure is null || Writes != _failingWrite)
        {
            return write();
        }

        if (_storesBeforeItFails)
        {
            write();
        }

        throw _failure;
    }

    private void FailWrite(int next, Exception failure, bool stores)
    {
        _failingWrite = Writes + next;
        _failure = failure;
        _storesBeforeItFails = stores;
    }
}
