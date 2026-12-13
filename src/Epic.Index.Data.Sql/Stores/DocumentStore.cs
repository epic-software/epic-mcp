using System.Security.Cryptography;
using Epic.Index;
using Epic.Index.Data.Sql.RowMappers;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql.Stores;

/// <summary>
/// Admits, reads and lists the Markdown documents of an index, with their bytes and upload receipts.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
internal sealed class DocumentStore(IndexDbContext db)
{
    /// <summary>
    /// States that an index holds no document under the given identity.
    /// </summary>
    internal const string Unavailable = "The document is unavailable in this index.";

    /// <summary>
    /// States that a folder already holds another document under the filename.
    /// </summary>
    internal const string FileNameTaken = "A document with that filename already exists in this folder.";

    /// <summary>
    /// Admits an upload against retained membership and stages its metadata and bytes.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="folderId">The destination folder.</param>
    /// <param name="document">The validated metadata with its candidate identity.</param>
    /// <param name="bytes">The original file bytes.</param>
    /// <param name="digest">The SHA-256 digest of the bytes, as uppercase hexadecimal.</param>
    /// <returns>The rejection reason, or null when the document was staged.</returns>
    /// <remarks>
    /// Call it under the writer lock after checking for a committed replay. Each rule is one indexed
    /// lookup. The document key and the folder filename index remain the final guards.
    /// </remarks>
    internal UploadRejection? StageUpload(Guid workspace, string shortKey, Guid folderId, MarkdownDocument document, byte[] bytes, string digest)
    {
        var documentId = document.Id.Value;
        var fileNameKey = IndexNameKey.Write(document.OriginalFileName);
        if (!new IndexStore(db).Exists(workspace, shortKey))
        {
            return new UploadRejection.DestinationMissing(IndexStore.Unavailable);
        }

        if (!new FolderStore(db).Exists(workspace, shortKey, folderId))
        {
            return new UploadRejection.DestinationMissing("Choose a folder in this index.");
        }

        if (db.IndexDocuments.Any(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && row.DocumentId == documentId))
        {
            return new UploadRejection.IdentityCollision();
        }

        if (db.IndexDocuments.Any(row => row.FolderId == folderId && row.FileNameKey == fileNameKey))
        {
            return new UploadRejection.Conflict(FileNameTaken);
        }

        db.IndexDocuments.Add(DocumentRowMapper.ToRow(document, workspace, shortKey, folderId, digest));
        db.IndexDocumentPayloads.Add(DocumentRowMapper.ToPayloadRow(document, workspace, shortKey, bytes));
        return null;
    }

    /// <summary>
    /// Admits a document under the identity a caller gave it and stages its metadata and bytes, or finds the same
    /// content already retained under that identity.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="folderName">The name of the destination folder, compared without regard to case.</param>
    /// <param name="document">The validated metadata with the given identity.</param>
    /// <param name="bytes">The original file bytes.</param>
    /// <param name="digest">The SHA-256 digest of the bytes, as uppercase hexadecimal.</param>
    /// <returns>The document as the index holds it, and whether this call staged it.</returns>
    /// <exception cref="IndexNotFoundException">The workspace has no such index, or the index has no folder with that name.</exception>
    /// <exception cref="IndexConflictException">
    /// The identity holds other content, or the folder holds another document under the filename. The message says which.
    /// </exception>
    /// <remarks>
    /// Call it under the writer lock. Each rule is one indexed lookup, as in <see cref="StageUpload"/>. The identity
    /// is the whole replay rule: a document does not change, so the same identity with the same digest is the same
    /// document, whatever folder and filename the repeat names. No upload receipt is written.
    /// </remarks>
    internal AdmitDocumentResult StageCopy(Guid workspace, string shortKey, string folderName, MarkdownDocument document, byte[] bytes, string digest)
    {
        var documentId = document.Id.Value;
        var fileNameKey = IndexNameKey.Write(document.OriginalFileName);
        if (!new IndexStore(db).Exists(workspace, shortKey))
        {
            throw new IndexNotFoundException(IndexStore.Unavailable);
        }

        Guid folderId = new FolderStore(db).Find(workspace, shortKey, folderName)
            ?? throw new IndexNotFoundException("This index has no folder with that name.");
        IndexDocumentRow? retained = db.IndexDocuments
            .SingleOrDefault(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && row.DocumentId == documentId);
        if (retained is not null)
        {
            return string.Equals(retained.Digest, digest, StringComparison.Ordinal)
                ? new AdmitDocumentResult(ToDocument(retained), Created: false)
                : throw new IndexConflictException($"The document ID {documentId} already holds other content in this index.",
                    AdmitDocumentConflicts.DocumentId);
        }

        if (db.IndexDocuments.Any(row => row.FolderId == folderId && row.FileNameKey == fileNameKey))
        {
            throw new IndexConflictException(FileNameTaken, AdmitDocumentConflicts.FileName);
        }

        IndexDocumentRow staged = DocumentRowMapper.ToRow(document, workspace, shortKey, folderId, digest);
        db.IndexDocuments.Add(staged);
        db.IndexDocumentPayloads.Add(DocumentRowMapper.ToPayloadRow(document, workspace, shortKey, bytes));
        return new(ToDocument(staged), Created: true);
    }

    /// <summary>
    /// Reads the original bytes of a document a request refers to and verifies them against the retained size and digest.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The document identity within the index.</param>
    /// <returns>The verified bytes, or null when the index holds no such document.</returns>
    /// <exception cref="IndexStorageException">The stored bytes are missing or no longer match the upload.</exception>
    internal byte[]? Find(Guid workspace, string shortKey, string documentId) =>
        Payload(workspace, shortKey, documentId).SingleOrDefault() is { } stored ? Verify(stored) : null;

    /// <summary>
    /// Reads the original bytes of a document for a read operation and verifies them against the retained size and digest.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The document identity within the index.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The verified bytes.</returns>
    /// <exception cref="IndexNotFoundException">The index holds no such document.</exception>
    /// <exception cref="IndexStorageException">The stored bytes are missing or no longer match the upload.</exception>
    internal async Task<byte[]> ReadAsync(Guid workspace, string shortKey, string documentId, CancellationToken cancellationToken) =>
        Verify(await Payload(workspace, shortKey, documentId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new IndexNotFoundException(Unavailable));

    /// <summary>
    /// Lists source metadata of the selected index by title.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The document metadata in title order.</returns>
    internal Task<IndexDocument[]> ListAsync(Guid workspace, string shortKey, CancellationToken cancellationToken) => db.IndexDocuments
        .Where(row => row.WorkspaceId == workspace && row.IndexKey == shortKey)
        .OrderBy(row => row.Title).ThenBy(row => row.DocumentId)
        .Select(row => new IndexDocument(row.DocumentId, row.FolderId, row.Title, row.Description,
            row.Size, row.OriginalFileName)).ToArrayAsync(cancellationToken);

    /// <summary>
    /// Finds the documents of a list that an index does not hold.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentIds">Distinct document identities.</param>
    /// <returns>The identities that name no document of the index, in their order; none for an empty list, without a query.</returns>
    internal string[] MissingAmong(Guid workspace, string shortKey, string[] documentIds)
    {
        if (documentIds.Length == 0)
        {
            return [];
        }

        string[] held = db.IndexDocuments
            .Where(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && documentIds.Contains(row.DocumentId))
            .Select(row => row.DocumentId).ToArray();
        return [.. documentIds.Except(held, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Replaces the title and the description of a document with those of a completed summary.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The document identity within the index.</param>
    /// <param name="title">The title after the summary.</param>
    /// <param name="description">The description after the summary.</param>
    /// <remarks>Runs at once as one statement, inside the open transaction.</remarks>
    internal void ApplySummary(Guid workspace, string shortKey, string documentId, string title, string description) =>
        db.IndexDocuments
            .Where(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && row.DocumentId == documentId)
            .ExecuteUpdate(set => set.SetProperty(row => row.Description, description).SetProperty(row => row.Title, title));

    /// <summary>
    /// Finds the receipt of a committed upload.
    /// </summary>
    /// <param name="workspace">The workspace that owns the receipt.</param>
    /// <param name="uploadId">The identity the caller gave the upload.</param>
    /// <returns>The row, or null when no upload was committed under that identity.</returns>
    internal IndexUploadReceiptRow? FindReceipt(Guid workspace, Guid uploadId) =>
        db.IndexUploadReceipts.SingleOrDefault(row => row.WorkspaceId == workspace && row.RequestId == uploadId);

    /// <summary>
    /// Stages the receipt of an upload that this operation commits.
    /// </summary>
    /// <param name="receipt">The receipt the caller gets.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="requestHash">The hash of the upload request.</param>
    internal void AddReceipt(UploadReceipt receipt, Guid workspace, string requestHash) =>
        db.IndexUploadReceipts.Add(DocumentRowMapper.ToReceiptRow(receipt, workspace, requestHash));

    private IQueryable<StoredPayload> Payload(Guid workspace, string shortKey, string documentId) =>
        from document in db.IndexDocuments
        where document.WorkspaceId == workspace && document.IndexKey == shortKey && document.DocumentId == documentId
        join payload in db.IndexDocumentPayloads on new { document.WorkspaceId, document.IndexKey, document.DocumentId }
            equals new { payload.WorkspaceId, payload.IndexKey, payload.DocumentId } into payloads
        from payload in payloads.DefaultIfEmpty()
        select new StoredPayload(payload == null ? null : payload.MarkdownBytes, document.Size, document.Digest);

    // The metadata of a row as callers see a document, with the folder identity of this store.
    private static IndexDocument ToDocument(IndexDocumentRow row) =>
        new(row.DocumentId, row.FolderId, row.Title, row.Description, row.Size, row.OriginalFileName);

    private static byte[] Verify(StoredPayload stored)
    {
        byte[] bytes = stored.Bytes ?? throw new IndexStorageException("The stored Markdown payload is missing.");
        if (bytes.Length != stored.Size || bytes.Length > MarkdownDocument.MaximumSize
            || Convert.ToHexString(SHA256.HashData(bytes)) != stored.Digest)
        {
            throw new IndexStorageException("The stored Markdown no longer matches its upload.");
        }

        return bytes;
    }

    // The retained bytes of a document with the size and digest they must match.
    private sealed record StoredPayload(byte[]? Bytes, long Size, string Digest);
}
