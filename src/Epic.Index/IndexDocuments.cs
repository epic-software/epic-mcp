using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Admits document uploads and reads original content through a focused persistence port.
/// </summary>
public sealed class IndexDocuments(IIndexDocumentStore store)
{
    /// <summary>
    /// Commits an admitted upload or acknowledges its previously committed request.
    /// </summary>
    /// <param name="command">The operation identity, destination, original bytes and metadata.</param>
    /// <param name="cancellationToken">Cancels admission and the storage operation.</param>
    /// <returns>A durable receipt and whether this call created the document.</returns>
    /// <exception cref="ArgumentException">The destination, identity, filename, content or metadata is invalid.</exception>
    /// <exception cref="FormatException">The content is not valid base64.</exception>
    /// <exception cref="InvalidOperationException">An operation identity is reused for different input or eight candidate document identities collide.</exception>
    /// <exception cref="IndexStorageException">Storage cannot commit or validate the retained receipt.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is requested; a lost response can leave the commit outcome uncertain.</exception>
    /// <remarks>Retry uncertain outcomes with the same command. A receipt is an acknowledgement, not current catalog metadata.</remarks>
    public UploadResult Upload(UploadCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        AdmittedUpload upload = AdmittedUpload.Create(command, DocumentId.New());
        for (var attempt = 0; attempt < 8; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (store.Upload(upload, cancellationToken) is UploadStoreResult.Committed committed)
            {
                return new(committed.Receipt, committed.Created);
            }
            upload = upload.WithDocumentId(DocumentId.New());
        }
        throw new InvalidOperationException("Epic could not reserve a document ID. Retry the upload.");
    }

    /// <summary>
    /// Decodes the verified original upload for display.
    /// </summary>
    public string ReadMarkdown(Guid workspaceId, string shortKey, string documentId) =>
        MarkdownContent.Decode(store.ReadDocument(workspaceId, shortKey, new DocumentId(documentId)));
}
