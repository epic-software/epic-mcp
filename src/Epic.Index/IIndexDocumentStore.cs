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

}
