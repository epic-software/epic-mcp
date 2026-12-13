using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Keeps original document content and upload atomicity behind one application port.
/// </summary>
public interface IIndexDocumentStore
{
    /// <summary>
    /// Commits admitted metadata, bytes and a receipt in one transaction.
    /// </summary>
    /// <remarks>
    /// Check for a committed replay before mutable admission rules. A candidate document identity collision
    /// changes no rows and permits another candidate.
    /// </remarks>
    /// <returns>The committed upload or the reason the store ruled out a commit for this exact request.</returns>
    UploadStoreResult<UploadResult> Upload(AdmittedUpload upload, CancellationToken cancellationToken);
    /// <summary>
    /// Reads the verified bytes of a document scoped to the selected index.
    /// </summary>
    /// <remarks>Verify retained byte count and digest before returning content.</remarks>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="id">The document identity within the index.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The original bytes of the upload.</returns>
    Task<byte[]> ReadDocumentAsync(Guid workspaceId, string shortKey, DocumentId id, CancellationToken cancellationToken);

    /// <summary>
    /// Commits a document under the identity a caller gives it, or acknowledges the same content under that identity.
    /// </summary>
    /// <remarks>
    /// Under one writer lock: the same identity with the same digest is answered as already there and changes no row.
    /// The folder is found by its name, as the store compares names.
    /// </remarks>
    /// <param name="admitted">The validated document with its identity, its folder by name, its bytes and their digest.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>The document as the store holds it, and whether this call stored it.</returns>
    /// <exception cref="IndexNotFoundException">The store holds no such index or no folder of that name in it.</exception>
    /// <exception cref="IndexConflictException">The identity holds other content, or the filename is taken in the folder.</exception>
    AdmitDocumentResult AdmitDocument(AdmittedCopy admitted, CancellationToken cancellationToken);
}
