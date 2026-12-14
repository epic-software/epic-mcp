using Epic.Index;
using Epic.Index.Data.EntityFramework.RowMappers;
using Epic.Index.Data.EntityFramework.Rows;
using Epic.Index.Data.EntityFramework.StoredFormats;
using Epic.Index.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.EntityFramework.Repositories;

/// <summary>
/// Finds, lists and stages the Markdown documents of the indexes of one workspace, with their upload receipts.
/// </summary>
/// <remarks>
/// Bound to the context of one operation. Not safe for concurrent use. It decides nothing: whether a document may be
/// stored is the decision of <see cref="DocumentAdmission"/>. The document key and the folder filename index remain
/// the final guards.
/// </remarks>
/// <param name="db">The operation-owned context.</param>
/// <param name="workspace">The workspace every query is bound to.</param>
/// <param name="actor">The account that makes the rows this repository adds, or null when the host knows none.</param>
public sealed class DocumentRepository(IndexDataContext db, Guid workspace, string? actor) : IIndexDocumentRepository
{
    /// <inheritdoc/>
    public async Task<RetainedDocument?> FindAsync(string shortKey, string documentId, CancellationToken cancellationToken) =>
        ToRetained(await Rows(shortKey, documentId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Finds the document of an index under an identity, for a caller that holds a synchronous write.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The document identity within the index.</param>
    /// <returns>The document with the digest of its bytes, or null when the index holds none under that identity.</returns>
    public RetainedDocument? Find(string shortKey, string documentId) => ToRetained(Rows(shortKey, documentId).SingleOrDefault());

    /// <inheritdoc/>
    public Task<bool> IsFileNameTakenAsync(Guid folderId, string fileName, CancellationToken cancellationToken)
    {
        string fileNameKey = IndexNameKey.Write(fileName);
        return db.IndexDocuments.AnyAsync(row => row.FolderId == folderId && IndexDataContext.SameText(row.FileNameKey, fileNameKey), cancellationToken);
    }

    /// <summary>
    /// Tells whether a folder already holds a document under a filename, for a caller that holds a synchronous write.
    /// </summary>
    /// <param name="folderId">The identity of the folder.</param>
    /// <param name="fileName">The filename a new document asks for.</param>
    /// <returns>True when the filename is in use in that folder.</returns>
    public bool IsFileNameTaken(Guid folderId, string fileName)
    {
        string fileNameKey = IndexNameKey.Write(fileName);
        return db.IndexDocuments.Any(row => row.FolderId == folderId && IndexDataContext.SameText(row.FileNameKey, fileNameKey));
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<IndexDocument>> ListAsync(string shortKey, CancellationToken cancellationToken) => await db.IndexDocuments
        .Where(row => row.WorkspaceId == workspace && IndexDataContext.SameText(row.IndexKey, shortKey))
        .OrderBy(row => row.Title).ThenBy(row => row.DocumentId)
        .Select(row => new IndexDocument(row.DocumentId, row.FolderId, row.Title, row.Description,
            row.Size, row.OriginalFileName)).ToArrayAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public Task<DossierSource[]> ForDossierAsync(string shortKey, IReadOnlyCollection<string> documentIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        if (documentIds.Count == 0)
        {
            return Task.FromResult<DossierSource[]>([]);
        }

        string[] ids = [.. documentIds];
        return db.IndexDocuments
            .Where(row => row.WorkspaceId == workspace && IndexDataContext.SameText(row.IndexKey, shortKey) && ids.Contains(row.DocumentId))
            .Select(static row => new DossierSource(row.DocumentId, row.OriginalFileName, row.Size, row.Digest)).ToArrayAsync(cancellationToken);
    }

    /// <inheritdoc/>
    /// <remarks>The bytes go to the storage, which stages them with the row when it keeps both in one transaction.</remarks>
    public IndexDocument Add(string shortKey, Guid folderId, MarkdownDocument document, string digest, ReadOnlyMemory<byte> bytes)
    {
        ArgumentNullException.ThrowIfNull(document);
        IndexDocumentRow staged = DocumentRowMapper.ToRow(document, workspace, shortKey, folderId, digest, actor);
        db.IndexDocuments.Add(staged);
        db.StagePayload(workspace, shortKey, document.Id.Value, bytes);
        return ToDocument(staged);
    }

    /// <inheritdoc/>
    public async Task<RetainedUpload?> FindReceiptAsync(Guid uploadId, CancellationToken cancellationToken) =>
        ToRetained(await Receipts(uploadId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Finds the receipt of a committed upload, for a caller that holds a synchronous write.
    /// </summary>
    /// <param name="uploadId">The identity of the upload.</param>
    /// <returns>What is retained of the upload, or null when none was committed under that identity.</returns>
    public RetainedUpload? FindReceipt(Guid uploadId) => ToRetained(Receipts(uploadId).SingleOrDefault());

    /// <inheritdoc/>
    public void AddReceipt(UploadReceipt receipt, string requestHash)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        db.IndexUploadReceipts.Add(DocumentRowMapper.ToReceiptRow(receipt, workspace, requestHash, actor));
    }

    private IQueryable<IndexDocumentRow> Rows(string shortKey, string documentId) =>
        db.IndexDocuments.Where(row => row.WorkspaceId == workspace && IndexDataContext.SameText(row.IndexKey, shortKey) && row.DocumentId == documentId);

    private IQueryable<IndexUploadReceiptRow> Receipts(Guid uploadId) =>
        db.IndexUploadReceipts.Where(row => row.WorkspaceId == workspace && row.RequestId == uploadId);

    private static RetainedDocument? ToRetained(IndexDocumentRow? row) => row is null ? null : new(ToDocument(row), row.Digest);

    private static RetainedUpload? ToRetained(IndexUploadReceiptRow? row) => row is null
        ? null
        : new(row.IndexKey, row.DocumentId, row.RequestHash, () => StoredDocuments.Read<UploadReceipt>(row.ReceiptJson));

    // The metadata of a row as callers see a document, with the folder identity of this storage.
    private static IndexDocument ToDocument(IndexDocumentRow row) =>
        new(row.DocumentId, row.FolderId, row.Title, row.Description, row.Size, row.OriginalFileName);
}
