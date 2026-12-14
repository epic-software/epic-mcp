using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.EntityFramework.Payloads;

/// <summary>
/// Keeps the bytes of documents in a table of the database, for a storage that commits them with their document.
/// </summary>
/// <remarks>
/// For a storage whose model has the table, see <see cref="IndexStorageModel.ConfigureDocumentPayloads"/>. The
/// functions hold no state. Each works on the context of one operation.
/// </remarks>
public static class DocumentPayloadTable
{
    /// <summary>
    /// Stages the bytes of a document, to be committed by the write that stages its row.
    /// </summary>
    /// <param name="db">The operation-owned context.</param>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The document the bytes belong to.</param>
    /// <param name="bytes">The original bytes. A whole array is kept as it is and not copied.</param>
    public static void Stage(IndexDataContext db, Guid workspaceId, string shortKey, string documentId, ReadOnlyMemory<byte> bytes)
    {
        ArgumentNullException.ThrowIfNull(db);
        db.Set<IndexDocumentPayloadRow>().Add(new IndexDocumentPayloadRow
        {
            WorkspaceId = workspaceId,
            IndexKey = shortKey,
            DocumentId = documentId,
            MarkdownBytes = PayloadBytes.Of(bytes)
        });
    }

    /// <summary>
    /// Reads the bytes of one document.
    /// </summary>
    /// <param name="db">The operation-owned context.</param>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The document to read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The bytes as they are kept, or null when the table has none for the document.</returns>
    public static Task<byte[]?> FindAsync(IndexDataContext db, Guid workspaceId, string shortKey, string documentId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Set<IndexDocumentPayloadRow>()
            .Where(payload => payload.WorkspaceId == workspaceId && IndexDataContext.SameText(payload.IndexKey, shortKey) && payload.DocumentId == documentId)
            .Select(payload => (byte[]?)payload.MarkdownBytes).SingleOrDefaultAsync(cancellationToken);
    }
}
