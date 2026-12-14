using Epic.Index;
using Epic.Index.Data.EntityFramework.Rows;
using Epic.Index.Data.EntityFramework.StoredFormats;
using Epic.Index.Domain;

namespace Epic.Index.Data.EntityFramework.RowMappers;

/// <summary>
/// Builds the rows of a document: its metadata and the receipt of its upload.
/// </summary>
/// <remarks>The functions hold no state and are safe from any thread.</remarks>
internal static class DocumentRowMapper
{
    /// <summary>
    /// Writes the metadata of an admitted document as its row.
    /// </summary>
    /// <param name="document">The validated metadata with its identity.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="folderId">The folder that holds the document.</param>
    /// <param name="digest">The SHA-256 digest of the bytes, as uppercase hexadecimal.</param>
    /// <param name="actor">The account that adds the document, or null when the host knows none.</param>
    /// <returns>A new row, with the key that keeps the filename unique within its folder.</returns>
    internal static IndexDocumentRow ToRow(MarkdownDocument document, Guid workspace, string shortKey, Guid folderId, string digest,
        string? actor) => new()
        {
            WorkspaceId = workspace,
            IndexKey = shortKey,
            DocumentId = document.Id.Value,
            FolderId = folderId,
            OriginalFileName = document.OriginalFileName,
            FileNameKey = IndexNameKey.Write(document.OriginalFileName),
            Title = document.Title,
            Description = document.Description,
            Size = document.Size,
            Digest = digest,
            CreatedBy = actor
        };

    /// <summary>
    /// Writes the receipt of a committed upload as its row.
    /// </summary>
    /// <param name="receipt">The receipt the caller gets.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="requestHash">The hash of the upload request.</param>
    /// <param name="actor">The account that made the upload, or null when the host knows none.</param>
    /// <returns>A new row that holds the receipt as a stored document.</returns>
    internal static IndexUploadReceiptRow ToReceiptRow(UploadReceipt receipt, Guid workspace, string requestHash, string? actor) => new()
    {
        UploadId = Guid.NewGuid(),
        RequestId = receipt.UploadId,
        WorkspaceId = workspace,
        IndexKey = receipt.Destination.ShortKey,
        DocumentId = receipt.DocumentId,
        RequestHash = requestHash,
        ReceiptJson = StoredDocuments.Write(receipt),
        CreatedBy = actor
    };
}
