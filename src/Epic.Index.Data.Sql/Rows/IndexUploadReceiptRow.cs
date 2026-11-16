namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Retains the original result so later summary edits cannot change an upload replay.
/// </summary>
internal sealed class IndexUploadReceiptRow
{
    /// <summary>
    /// The identity the caller gave the upload. A replay carries the same one.
    /// </summary>
    public required Guid UploadId { get; init; }

    /// <summary>
    /// The workspace of the index that received the upload.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The key of the index that received the upload.
    /// </summary>
    public required string IndexKey { get; init; }

    /// <summary>
    /// The document the upload created.
    /// </summary>
    public required string DocumentId { get; init; }

    /// <summary>
    /// The hash of the upload request. A replay must carry the same one.
    /// </summary>
    public required string RequestHash { get; init; }

    /// <summary>
    /// The receipt of the committed upload, as a stored document.
    /// </summary>
    public required string ReceiptJson { get; init; }
}
