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
    /// Stages a document with its bytes, when the rules of the index let it in.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="folder">The folder, in the way the caller names it.</param>
    /// <param name="document">The validated metadata, with an ID the caller made or one the document has elsewhere.</param>
    /// <param name="bytes">The original file bytes.</param>
    /// <param name="digest">The SHA-256 digest of the bytes, as uppercase hexadecimal.</param>
    /// <returns>That the document is staged, that the index holds it already, or the rule that keeps it out.</returns>
    /// <exception cref="IndexRuleException">The name of a folder that has to be made breaks a rule.</exception>
    /// <remarks>
    /// <para>
    /// Every way to store a document ends here: an upload, a typed request, a copy under the ID it has elsewhere, and
    /// a source of a dossier. Call it under the writer lock, after looking for a committed replay. Each rule is one
    /// indexed lookup. The document key and the folder filename index remain the final guards.
    /// </para>
    /// <para>
    /// The ID is looked up before the filename. A document does not change, so the same ID with the same digest is the
    /// same document, whatever folder and filename a repeat names, and it must not clash with its own filename.
    /// </para>
    /// </remarks>
    internal DocumentStaging Stage(Guid workspace, string shortKey, FolderChoice folder, MarkdownDocument document, byte[] bytes, string digest)
    {
        if (new IndexStore(db).Find(workspace, shortKey) is not { } index)
        {
            return new DocumentStaging.Refused(DocumentRefusal.IndexMissing);
        }

        if (new FolderStore(db).Choose(index, folder, out bool made) is not { } folderId)
        {
            return new DocumentStaging.Refused(DocumentRefusal.FolderMissing);
        }

        string documentId = document.Id.Value;
        if (db.IndexDocuments.SingleOrDefault(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && row.DocumentId == documentId)
            is { } retained)
        {
            return string.Equals(retained.Digest, digest, StringComparison.Ordinal)
                ? new DocumentStaging.AlreadyThere(ToDocument(retained))
                : new DocumentStaging.Refused(DocumentRefusal.IdentityUsed);
        }

        string fileNameKey = IndexNameKey.Write(document.OriginalFileName);
        if (db.IndexDocuments.Any(row => row.FolderId == folderId && row.FileNameKey == fileNameKey))
        {
            return new DocumentStaging.Refused(DocumentRefusal.FileNameTaken);
        }

        IndexDocumentRow staged = DocumentRowMapper.ToRow(document, workspace, shortKey, folderId, digest);
        db.IndexDocuments.Add(staged);
        db.IndexDocumentPayloads.Add(DocumentRowMapper.ToPayloadRow(document, workspace, shortKey, bytes));
        return new DocumentStaging.Staged(ToDocument(staged), made);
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
