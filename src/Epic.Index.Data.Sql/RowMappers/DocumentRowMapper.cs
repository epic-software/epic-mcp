using Epic.Index;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.StoredFormats;
using Epic.Index.Domain;

namespace Epic.Index.Data.Sql.RowMappers;

/// <summary>
/// Builds the rows of a document: its metadata, its bytes, the receipt of its upload and its summary reservation.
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
    /// <returns>A new row, with the key that keeps the filename unique within its folder.</returns>
    internal static IndexDocumentRow ToRow(MarkdownDocument document, Guid workspace, string shortKey, Guid folderId, string digest) => new()
    {
        WorkspaceId = workspace,
        IndexKey = shortKey,
        DocumentId = document.Id.Value,
        FolderId = folderId,
        OriginalFileName = document.OriginalFileName,
        FileNameKey = StoredNameKey.Write(document.OriginalFileName),
        Title = document.Title,
        Description = document.Description,
        Size = document.Size,
        Digest = digest
    };

    /// <summary>
    /// Writes the original bytes of a document as its payload row.
    /// </summary>
    /// <param name="document">The document the bytes belong to.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="bytes">The original file bytes. The row keeps this array, it does not copy it.</param>
    /// <returns>A new row.</returns>
    internal static IndexDocumentPayloadRow ToPayloadRow(MarkdownDocument document, Guid workspace, string shortKey, byte[] bytes) => new()
    {
        WorkspaceId = workspace,
        IndexKey = shortKey,
        DocumentId = document.Id.Value,
        MarkdownBytes = bytes
    };

    /// <summary>
    /// Writes the receipt of a committed upload as its row.
    /// </summary>
    /// <param name="receipt">The receipt the caller gets.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="requestHash">The hash of the upload request.</param>
    /// <returns>A new row that holds the receipt as a stored document.</returns>
    internal static IndexUploadReceiptRow ToReceiptRow(UploadReceipt receipt, Guid workspace, string requestHash) => new()
    {
        UploadId = Guid.NewGuid(),
        RequestId = receipt.UploadId,
        WorkspaceId = workspace,
        IndexKey = receipt.Destination.ShortKey,
        DocumentId = receipt.DocumentId,
        RequestHash = requestHash,
        ReceiptJson = StoredDocuments.Write(receipt)
    };

    /// <summary>
    /// Writes a summary reservation as the row of its document.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The document the summary is reserved for.</param>
    /// <param name="reservation">The reservation with its identity and title policy.</param>
    /// <returns>A new row that is not completed.</returns>
    internal static IndexSummaryRequestRow ToSummaryRequestRow(Guid workspace, string shortKey, string documentId,
        IndexSummaryReservation reservation) => new()
        {
            WorkspaceId = workspace,
            IndexKey = shortKey,
            DocumentId = documentId,
            RequestId = reservation.RequestId,
            SuggestTitle = reservation.SuggestTitle,
            Completed = false
        };
}
