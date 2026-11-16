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
    /// Identical request hashes replay the receipt. Conflicting operation identities throw.
    /// A candidate document identity collision changes no rows and permits another candidate.
    /// </remarks>
    UploadStoreResult Upload(AdmittedUpload upload, CancellationToken cancellationToken);
    /// <summary>
    /// Reads the verified bytes of a document scoped to the selected index.
    /// </summary>
    /// <remarks>Verify retained byte count and digest before returning content.</remarks>
    byte[] ReadDocument(Guid workspaceId, string shortKey, DocumentId id);

}
