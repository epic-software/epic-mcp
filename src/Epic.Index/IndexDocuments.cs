using System.Runtime.CompilerServices;
using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Admits document uploads and reads original content through a focused persistence port.
/// </summary>
public sealed class IndexDocuments(IIndexDocumentStore store) : IIndexDocuments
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
    public UploadResult Upload(UploadCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        var upload = AdmittedUpload.Create(command, DocumentId.New());
        for (var attempt = 0; attempt < 8; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            UploadStoreResult<UploadResult> result = store.Upload(upload, cancellationToken);
            if (result is not UploadStoreResult<UploadResult>.Refused { Reason: UploadRejection.IdentityCollision })
            {
                return result.GetCommitted();
            }

            upload = upload.WithDocumentId(DocumentId.New());
        }
        throw new UploadRejection.IdentityCollision().ToException();
    }

    /// <inheritdoc/>
    Task<UploadResult> IIndexDocuments.UploadAsync(UploadCommand command, CancellationToken cancellationToken) =>
        SynchronousWork.CompleteAsync(() => Upload(command, cancellationToken));

    /// <summary>
    /// Decodes the verified original upload for display.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The document identity within the index.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The Markdown text without a leading byte order mark.</returns>
    public async Task<string> ReadMarkdownAsync(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken) =>
        MarkdownContent.Decode(await store.ReadDocumentAsync(workspaceId, shortKey, AdmitId(documentId), cancellationToken).ConfigureAwait(false));

    /// <inheritdoc/>
    public async Task<byte[]> ReadOriginalAsync(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken) =>
        await store.ReadDocumentAsync(workspaceId, shortKey, AdmitId(documentId), cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Admits a document under the ID a caller gives it, or acknowledges the same content under that ID.
    /// </summary>
    /// <param name="command">The index, the ID, the folder by its name, the filename, the metadata and the content.</param>
    /// <param name="cancellationToken">Cancels admission and the storage operation.</param>
    /// <returns>The document as the store holds it, and whether this call stored it.</returns>
    /// <exception cref="IndexRuleException">The index, the ID, the folder name, the filename, the metadata or the content is invalid.</exception>
    /// <exception cref="IndexNotFoundException">The store holds no such index or no folder of that name in it.</exception>
    /// <exception cref="IndexConflictException">The ID holds other content, or the filename is taken in the folder.</exception>
    public AdmitDocumentResult AdmitDocument(AdmitDocumentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        return store.AdmitDocument(AdmittedCopy.Create(command), cancellationToken);
    }

    /// <inheritdoc/>
    Task<AdmitDocumentResult> IIndexDocuments.AdmitDocumentAsync(AdmitDocumentCommand command, CancellationToken cancellationToken) =>
        SynchronousWork.CompleteAsync(() => AdmitDocument(command, cancellationToken));

    /// <summary>
    /// Rejects missing request input before the domain identity enforces its constructor contract.
    /// </summary>
    internal static DocumentId AdmitId(string? documentId, [CallerArgumentExpression(nameof(documentId))] string? member = null)
    {
        IndexRuleException.RequireValue(documentId, member);
        return new DocumentId(documentId);
    }
}
