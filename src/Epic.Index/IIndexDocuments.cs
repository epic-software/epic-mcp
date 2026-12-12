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
}
