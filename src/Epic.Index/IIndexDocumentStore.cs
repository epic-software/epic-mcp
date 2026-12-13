using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Keeps original document content and upload atomicity behind one application port.
/// </summary>
public interface IIndexDocumentStore : IIndexDocumentReader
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
}
