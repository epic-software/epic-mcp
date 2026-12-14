namespace Epic.Index.Data.EntityFramework.Rows;

/// <summary>
/// Keeps document lists independent of stored Markdown bytes.
/// </summary>
internal sealed class IndexDocumentRow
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
    /// The folder that holds the document.
    /// </summary>
    public required Guid FolderId { get; init; }

    /// <summary>
    /// The filename of the upload.
    /// </summary>
    public required string OriginalFileName { get; init; }

    /// <summary>
    /// The filename in its key form, which keeps it unique within the folder without regard to case.
    /// </summary>
    public required string FileNameKey { get; init; }

    /// <summary>
    /// The title shown for the document. A completed summary may replace it.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// The description of the document. A completed summary replaces it.
    /// </summary>
    public required string Description { get; init; }

    /// <summary>
    /// The number of original bytes.
    /// </summary>
    public required long Size { get; init; }

    /// <summary>
    /// The SHA-256 digest of the original bytes, as uppercase hexadecimal.
    /// </summary>
    public required string Digest { get; init; }

    /// <summary>
    /// The account that added the document, or null when the host knew none.
    /// </summary>
    public required string? CreatedBy { get; init; }
}
