namespace Epic.Index;

/// <summary>
/// Lets a caller upload and read documents without knowing where the Index data is kept.
/// </summary>
/// <remarks>
/// Every operation is asynchronous, because an implementation may reach the data over a network. An implementation
/// raises the exceptions of this project, as <see cref="IndexDocuments"/> documents them.
/// </remarks>
public interface IIndexDocuments
{
    /// <summary>
    /// Commits an upload or acknowledges its previously committed request.
    /// </summary>
    /// <param name="command">The operation identity, destination, content and metadata.</param>
    /// <param name="cancellationToken">Cancels the upload before it commits.</param>
    /// <returns>A durable receipt and whether this call created the document.</returns>
    /// <remarks>Retry an uncertain outcome with the same command.</remarks>
    Task<UploadResult> UploadAsync(UploadCommand command, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the whole Markdown text of one document.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The ID of the document.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The Markdown text. It is third-party text.</returns>
    Task<string> ReadMarkdownAsync(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the bytes of one document as they were uploaded, with their line endings and their byte order mark.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The ID of the document.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The original bytes. They are third-party content.</returns>
    /// <remarks>
    /// A copy of a document in another storage is made from these bytes and not from the text of
    /// <see cref="ReadMarkdownAsync"/>, which leaves out a byte order mark, so that the copy has the size of the original.
    /// </remarks>
    Task<byte[]> ReadOriginalAsync(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken);

    /// <summary>
    /// Admits a document under the ID it has in another storage, or acknowledges that it is already there.
    /// </summary>
    /// <param name="command">The index, the ID, the folder by its name, the filename, the metadata and the content.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>The document as the storage holds it, and whether this call stored it.</returns>
    /// <exception cref="Epic.Index.Domain.IndexRuleException">The ID, the filename, the metadata or the content is invalid.</exception>
    /// <exception cref="IndexNotFoundException">The storage holds no such index or no folder of that name in it.</exception>
    /// <exception cref="Epic.Index.Domain.IndexConflictException">
    /// The ID holds other content, or another document has that filename in that folder. The message says which, and
    /// <see cref="Epic.Index.Domain.IndexConflictException.Member"/> names it as <see cref="AdmitDocumentConflicts"/> does.
    /// </exception>
    /// <remarks>
    /// The operation is safe to repeat: the same ID with the same content is answered as already there. A storage does
    /// not trust an ID to be free because a caller sent it: it checks the form and what it holds.
    /// </remarks>
    Task<AdmitDocumentResult> AdmitDocumentAsync(AdmitDocumentCommand command, CancellationToken cancellationToken);
}
