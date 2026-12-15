using System.Runtime.CompilerServices;
using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Admits document uploads and reads original content, on whatever storage keeps the indexes.
/// </summary>
/// <remarks>
/// <para>
/// A write runs in three steps. It first decides on one consistent state, so a repeat and a refusal are answered
/// without a write. It then hands the bytes to <see cref="IDocumentPayloads"/>, outside every unit. Last it decides
/// again inside the write, which commits the document with its receipt.
/// </para>
/// <para>
/// A read takes what it needs to know of a document from one consistent state and reads the bytes after that state
/// was given back, so no read holds the storage while bytes travel.
/// </para>
/// </remarks>
/// <param name="work">Runs each read and each write as one unit on the storage.</param>
/// <param name="payloads">Keeps and reads the bytes of documents.</param>
/// <param name="actor">Names the account that makes the writes, or is omitted when the host knows none.</param>
public sealed class IndexDocuments(IIndexUnitOfWork work, IDocumentPayloads payloads, IIndexActor? actor = null)
    : IIndexDocuments, IIndexDocumentReader
{
    /// <summary>
    /// Commits an admitted upload or acknowledges its previously committed request.
    /// </summary>
    /// <param name="command">The operation identity, destination, original bytes and metadata.</param>
    /// <param name="cancellationToken">Cancels admission and the storage operation.</param>
    /// <returns>A durable receipt and whether this call created the document.</returns>
    /// <exception cref="IndexRuleException">The destination, identity, filename, content or metadata is invalid.</exception>
    /// <exception cref="UploadDestinationNotFoundException">The destination is unavailable and the exact upload did not commit.</exception>
    /// <exception cref="UploadConflictException">The store ruled out a replay and the upload conflicts with retained state.</exception>
    /// <exception cref="IndexStorageException">Storage cannot commit or validate the retained receipt.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is requested; a lost response can leave the commit outcome uncertain.</exception>
    /// <remarks>Retry uncertain outcomes with the same command. A receipt is an acknowledgement, not current catalog metadata.</remarks>
    public async Task<UploadResult> UploadAsync(UploadCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        var upload = AdmittedUpload.Create(command, DocumentId.New());
        UploadStoreResult<UploadResult> result = await DocumentIdentityAttempts.RunAsync(
            candidateId => StoreAsync(upload.WithDocumentId(candidateId), cancellationToken),
            static result => result is UploadStoreResult<UploadResult>.Refused { Reason: UploadRejection.IdentityCollision },
            cancellationToken).ConfigureAwait(false);
        return result.GetCommitted();
    }

    /// <summary>
    /// Decodes the verified original upload for display.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The document identity within the index.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The Markdown text without a leading byte order mark.</returns>
    public async Task<string> ReadMarkdownAsync(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken) =>
        MarkdownContent.Decode(await ReadDocumentAsync(workspaceId, shortKey, AdmitId(documentId), cancellationToken).ConfigureAwait(false));

    /// <inheritdoc/>
    public Task<byte[]> ReadOriginalAsync(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken) =>
        ReadDocumentAsync(workspaceId, shortKey, AdmitId(documentId), cancellationToken);

    /// <inheritdoc/>
    public async Task<byte[]> ReadDocumentAsync(Guid workspaceId, string shortKey, DocumentId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        IndexScope scope = ScopeOf(workspaceId);
        PayloadReference reference = await work.ReadAsync(scope, async session => PayloadReference.Of(scope, shortKey,
            await session.Documents.FindAsync(shortKey, id.Value, cancellationToken).ConfigureAwait(false)
            ?? throw new IndexNotFoundException(DocumentAdmission.Unavailable)), cancellationToken).ConfigureAwait(false);
        return await ReadVerifiedAsync(payloads, reference, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Admits a document under the ID a caller gives it, or acknowledges the same content under that ID.
    /// </summary>
    /// <param name="command">The index, the ID, the folder by its name, the filename, the metadata and the content.</param>
    /// <param name="cancellationToken">Cancels admission and the storage operation.</param>
    /// <returns>The document as the store holds it, and whether this call stored it.</returns>
    /// <exception cref="IndexRuleException">The index, the ID, the folder name, the filename, the metadata or the content is invalid.</exception>
    /// <exception cref="IndexNotFoundException">The store holds no such index or no folder of that name in it.</exception>
    /// <exception cref="IndexConflictException">The ID holds other content, or the filename is taken in the folder.</exception>
    /// <remarks>
    /// Two callers that admit the same identity at the same moment store it once: the second finds the document when
    /// its write gets its turn. A call that finds the document writes nothing, and no upload receipt is kept: the
    /// identity is what a repeat is told by.
    /// </remarks>
    public async Task<AdmitDocumentResult> AdmitDocumentAsync(AdmitDocumentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        var admitted = AdmittedCopy.Create(command);
        IndexScope scope = ScopeOf(admitted.Destination.WorkspaceId);
        string shortKey = admitted.Destination.ShortKey;
        var folder = new FolderChoice.Named(admitted.Folder, MakeWhenMissing: false);

        // Decided first on a consistent state: a document that is there, or a rule that keeps it out, needs no bytes kept.
        DocumentAdmissionDecision decision = await work.ReadAsync(scope, session => DocumentStager.DecideAsync(session, shortKey, folder,
            admitted.Document, admitted.Digest, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (Settled(decision, admitted.Document.Id) is { } settled)
        {
            return settled;
        }

        await payloads.KeepAsync(ReferenceOf(scope, shortKey, admitted.Document, admitted.Digest), admitted.Bytes, cancellationToken)
            .ConfigureAwait(false);
        return await work.WriteAsync<AdmitDocumentResult>(scope,
            $"The Index commit could not be confirmed. Admit document {admitted.Document.Id.Value} again with the same content.",
            async session => await DocumentStager.StageAsync(session, shortKey, folder, admitted.Document, admitted.Bytes, admitted.Digest,
                cancellationToken).ConfigureAwait(false) switch
            {
                DocumentStaging.Staged staged => new(new(staged.Document, Created: true), HasWrite: true),
                DocumentStaging.AlreadyThere there => new(new(there.Document, Created: false), HasWrite: false),
                DocumentStaging.Refused refused => throw RefusalOfCopy(refused.Reason, admitted.Document.Id)
            }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Rejects missing request input before the domain identity enforces its constructor contract.
    /// </summary>
    internal static DocumentId AdmitId(string? documentId, [CallerArgumentExpression(nameof(documentId))] string? member = null)
    {
        IndexRuleException.RequireValue(documentId, member);
        return new DocumentId(documentId);
    }

    /// <summary>
    /// Reads the bytes of a retained document and admits them only when they are the bytes of its upload.
    /// </summary>
    /// <param name="payloads">Reads the bytes.</param>
    /// <param name="reference">The document and what its bytes must match.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The verified bytes.</returns>
    /// <exception cref="IndexStorageException">The bytes are missing or no longer match the upload.</exception>
    internal static async Task<byte[]> ReadVerifiedAsync(IDocumentPayloads payloads, PayloadReference reference,
        CancellationToken cancellationToken) =>
        reference.Verify(await payloads.FindAsync(reference, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Makes the reference of the bytes of a document that a write is about to store.
    /// </summary>
    /// <param name="scope">The workspace of the write.</param>
    /// <param name="shortKey">The workspace-relative key of the index.</param>
    /// <param name="document">The admitted metadata.</param>
    /// <param name="digest">The SHA-256 digest of the bytes, as uppercase hexadecimal.</param>
    /// <returns>The reference under which the bytes are kept.</returns>
    internal static PayloadReference ReferenceOf(IndexScope scope, string shortKey, MarkdownDocument document, string digest) =>
        new(scope.WorkspaceId, shortKey, document.Id.Value, digest, document.Size);

    // The scope of a unit of work: the workspace, and the account on whose behalf it writes.
    private IndexScope ScopeOf(Guid workspaceId) => new(workspaceId, actor?.Current);

    // One upload under one candidate identity: decided on a consistent state, its bytes kept, and decided again in the write.
    private async Task<UploadStoreResult<UploadResult>> StoreAsync(AdmittedUpload upload, CancellationToken cancellationToken)
    {
        IndexScope scope = ScopeOf(upload.Destination.WorkspaceId);
        string shortKey = upload.Destination.ShortKey;
        MarkdownDocument document = upload.Document;
        var folder = new FolderChoice.ById(upload.FolderId);

        // A receipt is looked for before the bytes are kept, so a repeat is answered while the keeper of the bytes is away
        // and an upload that a rule keeps out leaves nothing behind.
        UploadStoreResult<UploadResult>? settled = await work.ReadAsync(scope, async session =>
            await ReplayAsync(session, upload, cancellationToken).ConfigureAwait(false)
            ?? Refusal(await DocumentStager.DecideAsync(session, shortKey, folder, document, upload.Digest, cancellationToken)
                .ConfigureAwait(false)), cancellationToken).ConfigureAwait(false);
        if (settled is not null)
        {
            return settled;
        }

        await payloads.KeepAsync(ReferenceOf(scope, shortKey, document, upload.Digest), upload.Bytes, cancellationToken).ConfigureAwait(false);
        return await work.WriteAsync<UploadStoreResult<UploadResult>>(scope,
            $"The Index commit could not be confirmed. Retry upload {upload.UploadId} with the same request.", async session =>
            {
                if (await ReplayAsync(session, upload, cancellationToken).ConfigureAwait(false) is { } replay)
                {
                    return new(replay, HasWrite: false);
                }

                DocumentStaging staging = await DocumentStager.StageAsync(session, shortKey, folder, document, upload.Bytes, upload.Digest,
                    cancellationToken).ConfigureAwait(false);
                if (staging.ToUploadRejection() is { } refusal)
                {
                    return new(new UploadStoreResult<UploadResult>.Refused(refusal), HasWrite: false);
                }

                var receipt = new UploadReceipt(upload.UploadId, upload.Destination, document.Id.Value, upload.FolderId,
                    document.OriginalFileName, document.Size);
                session.Documents.AddReceipt(receipt, upload.RequestHash);
                return new(new UploadStoreResult<UploadResult>.Committed(new(receipt, Created: true)), HasWrite: true);
            }, cancellationToken).ConfigureAwait(false);
    }

    // Within one workspace, a repeated upload ID returns its saved receipt only for the same request.
    private static async Task<UploadStoreResult<UploadResult>?> ReplayAsync(IIndexReadSession session, AdmittedUpload upload,
        CancellationToken cancellationToken)
    {
        if (await session.Documents.FindReceiptAsync(upload.UploadId, cancellationToken).ConfigureAwait(false) is not { } retained)
        {
            return null;
        }

        if (retained.RequestHash != upload.RequestHash)
        {
            return new UploadStoreResult<UploadResult>.Refused(
                new UploadRejection.Conflict("This upload ID was already used for a different request."));
        }

        UploadReceipt receipt = retained.ReadReceipt();
        return receipt.UploadId == upload.UploadId && receipt.DocumentId == retained.DocumentId
            && receipt.Destination == upload.Destination && receipt.FolderId == upload.FolderId
            && receipt.OriginalFileName == upload.Document.OriginalFileName && receipt.Size == upload.Bytes.Length
            ? new UploadStoreResult<UploadResult>.Committed(new(receipt, Created: false))
            : throw new IndexStorageException("The retained upload receipt is invalid.");
    }

    // What a decision settles for an upload before its write: the rule that keeps it out, or nothing when it may be stored.
    private static UploadStoreResult<UploadResult>? Refusal(DocumentAdmissionDecision decision) =>
        decision.ToUploadRejection() is { } refusal ? new UploadStoreResult<UploadResult>.Refused(refusal) : null;

    // What a decision settles for a copy before its write: the document that is there, or nothing when it may be stored.
    private static AdmitDocumentResult? Settled(DocumentAdmissionDecision decision, DocumentId documentId) => decision switch
    {
        DocumentAdmissionDecision.Admit => null,
        DocumentAdmissionDecision.AlreadyThere there => new(there.Document, Created: false),
        DocumentAdmissionDecision.Refused refused => throw RefusalOfCopy(refused.Reason, documentId)
    };

    // A copy keeps the ID it has elsewhere, so its caller is told whether the ID or the filename is in the way.
    private static Exception RefusalOfCopy(DocumentRefusal reason, DocumentId documentId) => reason switch
    {
        DocumentRefusal.IndexMissing => new IndexNotFoundException(IndexFailures.IndexUnavailable),
        DocumentRefusal.FolderMissing => new IndexNotFoundException("This index has no folder with that name."),
        DocumentRefusal.IdentityUsed => new IndexConflictException(
            $"The document ID {documentId.Value} already holds other content in this index.", AdmitDocumentConflicts.DocumentId),
        DocumentRefusal.FileNameTaken => new IndexConflictException(DocumentAdmission.FileNameTaken, AdmitDocumentConflicts.FileName),
        _ => new InvalidOperationException($"The refusal {reason} has no answer for a copy.")
    };
}
