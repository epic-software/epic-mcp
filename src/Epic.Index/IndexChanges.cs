using Epic.Index.Domain;
using Epic.Requests;

namespace Epic.Index;

/// <summary>
/// Carries one admitted document and the name of its folder into the transaction adapter.
/// </summary>
/// <remarks>Storage treats the byte array as a request snapshot. Callers must not mutate it during an operation.</remarks>
public sealed record AdmittedDocument
{
    private AdmittedDocument(Guid requestId, IndexDestination destination, string folderName, MarkdownDocument document, byte[] bytes,
        string digest)
    {
        RequestId = requestId;
        Destination = destination;
        FolderName = folderName;
        Document = document;
        Bytes = bytes;
        Digest = digest;
    }

    /// <summary>
    /// Gets the ID of the request, which the store also keeps as the ID of the upload.
    /// </summary>
    public Guid RequestId { get; }

    /// <summary>
    /// Gets the index that the document is stored in.
    /// </summary>
    public IndexDestination Destination { get; }

    /// <summary>
    /// Gets the name of the folder, as the caller wrote it. The store finds the folder or makes it.
    /// </summary>
    public string FolderName { get; }

    /// <summary>
    /// Gets the candidate identity and the validated metadata.
    /// </summary>
    public MarkdownDocument Document { get; private init; }

    /// <summary>
    /// Gets the bytes to store: the text as UTF-8 without a byte order mark.
    /// </summary>
    public byte[] Bytes { get; }

    /// <summary>
    /// Gets the SHA-256 digest of the bytes, as uppercase hexadecimal.
    /// </summary>
    public string Digest { get; }

    /// <summary>
    /// Admits a document, before a storage adapter handles atomicity.
    /// </summary>
    /// <param name="requestId">A nonempty request ID.</param>
    /// <param name="destination">The index to store the document in.</param>
    /// <param name="folderName">The name of the folder. The store validates it with the rules of the index.</param>
    /// <param name="fileName">The filename, ending in .md.</param>
    /// <param name="content">The Markdown as text.</param>
    /// <param name="title">The title, or <see langword="null"/> for the filename without .md.</param>
    /// <param name="description">The description, or <see langword="null"/> for none.</param>
    /// <param name="candidateId">The candidate identity of the document.</param>
    /// <returns>The admitted document.</returns>
    /// <exception cref="IndexRuleException">An identity is empty, or the filename, title, description or content breaks a rule.</exception>
    public static AdmittedDocument Create(Guid requestId, IndexDestination destination, string folderName, string fileName, string content,
        string? title, string? description, DocumentId candidateId)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (requestId == Guid.Empty || destination.WorkspaceId == Guid.Empty)
        {
            throw new IndexRuleException("Supply nonempty request and workspace identities.");
        }

        IndexRuleException.RequireText(destination.ShortKey, nameof(destination.ShortKey));
        IndexRuleException.RequireText(folderName);
        IndexRuleException.RequireValue(content);
        byte[] bytes = MarkdownContent.DecodeUpload(null, content);
        var document = MarkdownDocument.Admit(candidateId, fileName, bytes.Length, title, description);
        return new(requestId, destination, folderName, document, bytes, IndexRequestFingerprint.Digest(bytes));
    }

    /// <summary>
    /// Changes only the generated candidate after a collision.
    /// </summary>
    /// <param name="candidateId">The next candidate identity.</param>
    /// <returns>The same admitted document under the new identity.</returns>
    public AdmittedDocument WithDocumentId(DocumentId candidateId) => this with
    {
        Document = MarkdownDocument.Create(candidateId, Document.OriginalFileName, Document.Size, Document.Title, Document.Description)
    };
}

/// <summary>
/// Says what a typed request of Index made, in the words that its receipt carries and the record of requests keeps.
/// </summary>
/// <remarks>
/// A store calls these inside its write, when it knows what the write makes, so the row of the request holds the
/// same receipt that the first answer carries.
/// </remarks>
public static class IndexReceipts
{
    /// <summary>
    /// Says that an index was created.
    /// </summary>
    /// <param name="workspaceId">The workspace of the index.</param>
    /// <param name="index">The index.</param>
    /// <returns>The effect, which names the address of the index, and the difference line.</returns>
    public static RequestMade IndexCreated(Guid workspaceId, KnowledgeIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        return new([new("created", IndexAddress.OfIndex(workspaceId, index.ShortKey))], $"Index {index.ShortKey} created.");
    }

    /// <summary>
    /// Says that a document was stored, and whether its folder was made for it.
    /// </summary>
    /// <param name="document">The document as it was stored.</param>
    /// <param name="folderMade">True when the index had no folder with that name and the write made it.</param>
    /// <returns>The effect, which names the address of the document, and the difference line.</returns>
    public static RequestMade DocumentAdded(AdmittedDocument document, bool folderMade)
    {
        ArgumentNullException.ThrowIfNull(document);
        string address = IndexAddress.OfDocument(document.Destination.WorkspaceId, document.Destination.ShortKey, document.Document.Id.Value);
        string folder = folderMade ? $"the new folder {document.FolderName}" : $"folder {document.FolderName}";
        return new([new("created", address)], $"Document {document.Document.OriginalFileName} stored in {folder}.");
    }
}

/// <summary>
/// Admits the changes that a typed request makes and hands each to the store as one commit.
/// </summary>
/// <remarks>
/// <para>
/// Each operation takes the request as the store keeps it. The store looks it up and adds its row inside the write,
/// so a repeat of the same request returns the first receipt and the same ID for another request is refused. The
/// rules of an index and of a document are the ones every other door applies.
/// </para>
/// <para>
/// The operations are synchronous, as the store behind them is. The class holds no state of its own and is as safe
/// for concurrent use as its store.
/// </para>
/// </remarks>
/// <param name="store">Commits each change with the row of its request.</param>
public sealed class IndexChanges(IIndexChangeStore store)
{
    private const int CandidateAttempts = 8;

    /// <summary>
    /// Creates an index for one request.
    /// </summary>
    /// <param name="request">The request, as the store keeps it, and its budget.</param>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The key of the index in its workspace.</param>
    /// <param name="title">The title of the index.</param>
    /// <param name="description">The description of the index. Empty for none.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>What the request made, with whether an earlier send made it, or the refusal of the store.</returns>
    /// <exception cref="IndexRuleException">A value breaks a rule of an index.</exception>
    /// <exception cref="IndexNotFoundException">The workspace is not registered or not served here.</exception>
    /// <exception cref="IndexStorageException">The store failed.</exception>
    public IndexChange CreateIndex(IndexRequest request, Guid workspaceId, string shortKey, string title, string description,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Entry.RequestId == Guid.Empty)
        {
            throw new IndexRuleException("Supply a nonempty request identity.", "requestId");
        }

        cancellationToken.ThrowIfCancellationRequested();
        return store.CreateIndex(KnowledgeIndex.Create(workspaceId, shortKey, title, description), request, cancellationToken);
    }

    /// <summary>
    /// Stores one Markdown document for one request, and makes its folder when the index has none with that name.
    /// </summary>
    /// <param name="request">The request, as the store keeps it, and its budget.</param>
    /// <param name="destination">The index to store the document in.</param>
    /// <param name="folderName">The name of the folder.</param>
    /// <param name="fileName">The filename, ending in .md.</param>
    /// <param name="content">The Markdown as text.</param>
    /// <param name="title">The title, or <see langword="null"/> for the filename without .md.</param>
    /// <param name="description">The description, or <see langword="null"/> for none.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>What the request made, with whether an earlier send made it, or the refusal of the store.</returns>
    /// <exception cref="IndexRuleException">An identity is empty, or a name, the title, the description or the content breaks a rule.</exception>
    /// <exception cref="IndexNotFoundException">The workspace is not registered or not served here.</exception>
    /// <exception cref="UploadConflictException">No free document ID was found. Nothing was stored.</exception>
    /// <exception cref="IndexStorageException">The store failed.</exception>
    public IndexChange AddDocument(IndexRequest request, IndexDestination destination, string folderName, string fileName, string content,
        string? title, string? description, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var document = AdmittedDocument.Create(request.Entry.RequestId, destination, folderName, fileName, content, title, description,
            DocumentId.New());
        for (var attempt = 0; attempt < CandidateAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IndexChange result = store.AddDocument(document, request, cancellationToken);
            if (result is not IndexChange.Refused { Reason: IndexChangeRefusal.IdentityCollision })
            {
                return result;
            }

            document = document.WithDocumentId(DocumentId.New());
        }

        throw new UploadConflictException("Epic could not reserve a document ID. Retry the request.");
    }
}
