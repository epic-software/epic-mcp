namespace Epic.Index.Data.EntityFramework.Rows;

/// <summary>
/// Stores exact uploaded bytes under the immutable document identity.
/// </summary>
internal sealed class IndexDocumentPayloadRow
{
    /// <summary>
    /// The workspace of the index that holds the document.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The key of the index that holds the document.
    /// </summary>
    public required string IndexKey { get; init; }

    /// <summary>
    /// The identity of the document, unique within its index.
    /// </summary>
    public required string DocumentId { get; init; }

    /// <summary>
    /// The original bytes of the upload.
    /// </summary>
    public required byte[] MarkdownBytes { get; init; }

    /// <summary>
    /// The document the bytes belong to. For queries only: a row that a query returns does not carry it.
    /// </summary>
    public IndexDocumentRow Document { get; init; } = null!;
}
