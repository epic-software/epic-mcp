using System.Security.Cryptography;
using Epic.Index;
using Epic.Index.Domain;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Admits and reads the Markdown documents of an index for every store that uploads or cites them.
/// </summary>
internal static class StoredMarkdown
{
    /// <summary>
    /// Admits an upload against retained membership and stages its metadata and bytes.
    /// </summary>
    /// <param name="db">The context of a write operation, which holds the writer lock.</param>
    /// <param name="workspace">The stored workspace key.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="folderId">The destination folder.</param>
    /// <param name="document">The validated metadata with its candidate identity.</param>
    /// <param name="bytes">The original file bytes.</param>
    /// <param name="digest">The SHA-256 digest of the bytes, as uppercase hexadecimal.</param>
    /// <returns>False when the candidate identity already belongs to the index; nothing is staged then.</returns>
    /// <exception cref="ArgumentException">The index is unknown, or the folder is not in it.</exception>
    /// <exception cref="IndexConflictException">The folder already holds that filename, compared without case.</exception>
    /// <remarks>
    /// Each rule is one indexed lookup, so the cost does not grow with the inventory of the index.
    /// The document key and the folder filename index remain the final guards.
    /// </remarks>
    internal static bool TryAdd(IndexDbContext db, string workspace, string shortKey, Guid folderId,
        MarkdownDocument document, byte[] bytes, string digest)
    {
        var folder = folderId.ToString("D");
        var documentId = document.Id.Value;
        var fileNameKey = document.OriginalFileName.ToUpperInvariant();
        if (!db.Set<IndexRow>().Any(row => row.WorkspaceId == workspace && row.IndexKey == shortKey))
        {
            throw new ArgumentException("Choose an index in this workspace.");
        }

        if (!db.Set<IndexFolderRow>().Any(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && row.FolderId == folder))
        {
            throw new ArgumentException("Choose a folder in this index.", nameof(folderId));
        }

        if (db.Set<IndexDocumentRow>().Any(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && row.DocumentId == documentId))
        {
            return false;
        }

        if (db.Set<IndexDocumentRow>().Any(row => row.FolderId == folder && row.FileNameKey == fileNameKey))
        {
            throw new IndexConflictException("A document with that filename already exists in this folder.");
        }

        db.Add(new IndexDocumentRow(workspace, shortKey, documentId, folder, document.OriginalFileName, fileNameKey,
            document.Title, document.Description, document.Size, digest));
        db.Add(new IndexDocumentPayloadRow(workspace, shortKey, documentId, bytes));
        return true;
    }

    /// <summary>
    /// Reads the original bytes of a document and verifies them against the retained size and digest.
    /// </summary>
    /// <param name="db">The context of the operation.</param>
    /// <param name="workspace">The stored workspace key.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The document identity within the index.</param>
    /// <returns>The verified bytes.</returns>
    /// <exception cref="ArgumentException">The index holds no such document.</exception>
    /// <exception cref="IndexStorageException">The stored bytes no longer match the upload.</exception>
    internal static byte[] Read(IndexDbContext db, string workspace, string shortKey, string documentId)
    {
        var stored = (
            from document in db.Set<IndexDocumentRow>()
            join payload in db.Set<IndexDocumentPayloadRow>()
                on new { document.WorkspaceId, document.IndexKey, document.DocumentId }
                equals new { payload.WorkspaceId, payload.IndexKey, payload.DocumentId }
            where document.WorkspaceId == workspace && document.IndexKey == shortKey && document.DocumentId == documentId
            select new { payload.MarkdownBytes, document.Size, document.Digest }).SingleOrDefault()
            ?? throw new ArgumentException("The document is unavailable in this index.");
        byte[] bytes = stored.MarkdownBytes;
        if (bytes.Length != stored.Size || bytes.Length > MarkdownDocument.MaximumSize
            || Convert.ToHexString(SHA256.HashData(bytes)) != stored.Digest)
        {
            throw new IndexStorageException("The stored Markdown no longer matches its upload.");
        }

        return bytes;
    }
}
