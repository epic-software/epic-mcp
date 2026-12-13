using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Reads the original content of stored documents.
/// </summary>
/// <remarks>
/// It is the part of <see cref="IIndexDocumentStore"/> that a caller needs who never stores a document, such as
/// <see cref="IndexSummaries"/>. A storage that takes its uploads another way implements this port alone.
/// </remarks>
public interface IIndexDocumentReader
{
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
