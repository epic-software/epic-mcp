using System.Security.Cryptography;
using Epic.Index;
using Epic.Index.Data.Sql.RowMappers;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.StoredFormats;
using Epic.Index.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql.Stores;

/// <summary>
/// Admits, reads and lists the Markdown documents of an index, with their bytes and upload receipts.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
/// <param name="indexes">Tells whether the destination index is retained.</param>
/// <param name="folders">Tells whether the destination folder is in that index.</param>
internal sealed class DocumentStore(IndexDbContext db, IndexStore indexes, FolderStore folders)
{
    /// <summary>
    /// Admits an upload against retained membership and stages its metadata and bytes.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="folderId">The destination folder.</param>
    /// <param name="document">The validated metadata with its candidate identity.</param>
    /// <param name="bytes">The original file bytes.</param>
    /// <param name="digest">The SHA-256 digest of the bytes, as uppercase hexadecimal.</param>
    /// <returns>False when the candidate identity already belongs to the index; nothing is staged then.</returns>
    /// <exception cref="ArgumentException">The index is unknown, or the folder is not in it.</exception>
    /// <exception cref="IndexConflictException">The folder already holds that filename, compared without case.</exception>
    /// <remarks>
    /// Call it under the writer lock. Each rule is one indexed lookup, so the cost does not grow with the
    /// inventory of the index. The document key and the folder filename index remain the final guards.
    /// </remarks>
    internal bool TryAdd(Guid workspace, string shortKey, Guid folderId, MarkdownDocument document, byte[] bytes, string digest)
    {
        var documentId = document.Id.Value;
        var fileNameKey = StoredNameKey.Write(document.OriginalFileName);
        if (!indexes.Exists(workspace, shortKey))
        {
            throw new ArgumentException("Choose an index in this workspace.");
        }

        if (!folders.Exists(workspace, shortKey, folderId))
        {
            throw new ArgumentException("Choose a folder in this index.", nameof(folderId));
        }

        if (db.IndexDocuments.Any(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && row.DocumentId == documentId))
        {
            return false;
        }

        if (db.IndexDocuments.Any(row => row.FolderId == folderId && row.FileNameKey == fileNameKey))
        {
            throw new IndexConflictException("A document with that filename already exists in this folder.");
        }

        db.IndexDocuments.Add(DocumentRowMapper.ToRow(document, workspace, shortKey, folderId, digest));
        db.IndexDocumentPayloads.Add(DocumentRowMapper.ToPayloadRow(document, workspace, shortKey, bytes));
        return true;
    }

    /// <summary>
    /// Reads the original bytes of a document and verifies them against the retained size and digest.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The document identity within the index.</param>
    /// <returns>The verified bytes.</returns>
    /// <exception cref="ArgumentException">The index holds no such document.</exception>
    /// <exception cref="IndexStorageException">The stored bytes no longer match the upload.</exception>
    internal byte[] Read(Guid workspace, string shortKey, string documentId)
    {
        var stored = db.IndexDocumentPayloads
            .Where(payload => payload.WorkspaceId == workspace && payload.IndexKey == shortKey && payload.DocumentId == documentId)
            .Select(payload => new { payload.MarkdownBytes, payload.Document.Size, payload.Document.Digest })
            .SingleOrDefault()
            ?? throw new ArgumentException("The document is unavailable in this index.");
        byte[] bytes = stored.MarkdownBytes;
        if (bytes.Length != stored.Size || bytes.Length > MarkdownDocument.MaximumSize
            || Convert.ToHexString(SHA256.HashData(bytes)) != stored.Digest)
        {
            throw new IndexStorageException("The stored Markdown no longer matches its upload.");
        }

        return bytes;
    }

    /// <summary>
    /// Lists documents by title, without their bytes.
    /// </summary>
    /// <param name="workspaces">The workspaces to list for, or null for every workspace.</param>
    /// <returns>The documents in title order, then identity order.</returns>
    internal IndexDocument[] List(IReadOnlyCollection<Guid>? workspaces)
    {
        IQueryable<IndexDocumentRow> documents = db.IndexDocuments;
        if (workspaces is not null)
        {
            Guid[] allowed = workspaces.ToArray();
            documents = documents.Where(row => allowed.Contains(row.WorkspaceId));
        }

        return documents.OrderBy(row => row.Title).ThenBy(row => row.DocumentId)
            .Select(row => new IndexDocument(row.DocumentId, row.FolderId, row.Title, row.Description,
                row.Size, row.OriginalFileName)).ToArray();
    }

    /// <summary>
    /// Tells whether an index holds every document of a list.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentIds">Distinct document identities.</param>
    /// <returns>True when each identity is a document of the index; true for an empty list, without a query.</returns>
    internal bool ContainsAll(Guid workspace, string shortKey, string[] documentIds) =>
        documentIds.Length == 0 || db.IndexDocuments.Count(row => row.WorkspaceId == workspace
            && row.IndexKey == shortKey && documentIds.Contains(row.DocumentId)) == documentIds.Length;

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
    /// <param name="uploadId">The identity the caller gave the upload.</param>
    /// <returns>The row, or null when no upload was committed under that identity.</returns>
    internal IndexUploadReceiptRow? FindReceipt(Guid uploadId) =>
        db.IndexUploadReceipts.SingleOrDefault(row => row.UploadId == uploadId);

    /// <summary>
    /// Stages the receipt of an upload that this operation commits.
    /// </summary>
    /// <param name="receipt">The receipt the caller gets.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="requestHash">The hash of the upload request.</param>
    internal void AddReceipt(UploadReceipt receipt, Guid workspace, string requestHash) =>
        db.IndexUploadReceipts.Add(DocumentRowMapper.ToReceiptRow(receipt, workspace, requestHash));
}
