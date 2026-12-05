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
    /// <exception cref="UploadConflictException">The exact upload did not commit and cannot be admitted.</exception>
    UploadStoreResult Upload(AdmittedUpload upload, CancellationToken cancellationToken);
    /// <summary>
    /// Reads the verified bytes of a document scoped to the selected index.
    /// </summary>
    /// <remarks>Verify retained byte count and digest before returning content.</remarks>
    byte[] ReadDocument(Guid workspaceId, string shortKey, DocumentId id);

}
