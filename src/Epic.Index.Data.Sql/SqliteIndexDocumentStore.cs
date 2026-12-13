using Epic.Index;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.StoredFormats;
using Epic.Index.Data.Sql.Stores;
using Epic.Index.Domain;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Commits an upload with its bytes and receipt in one transaction, and reads verified document content.
/// </summary>
/// <param name="factory">Creates a context for each operation.</param>
/// <param name="catalog">Resolves the workspaces this host may serve.</param>
internal sealed class SqliteIndexDocumentStore(IDbContextFactory<IndexDbContext> factory, IWorkspaceCatalogQueryService catalog) : IIndexDocumentStore
{
    private readonly SqliteUnitOfWork<IndexDbContext> _work = new(factory, QueryTrackingBehavior.NoTracking);

    /// <inheritdoc/>
    /// <remarks>Callers must not mutate the request buffer during the operation.</remarks>
    public UploadStoreResult<UploadResult> Upload(AdmittedUpload upload, CancellationToken cancellationToken) =>
        _work.Write<UploadStoreResult<UploadResult>>(db =>
        {
            Guid workspace = catalog.RequireWorkspace(upload.Destination.WorkspaceId, cancellationToken);
            MarkdownDocument document = upload.Document;
            var documents = new DocumentStore(db);
            if (documents.FindReceipt(workspace, upload.UploadId) is { } retained)
            {
                return new(Replay(upload, retained), HasWrite: false);
            }

            if (documents.StageUpload(workspace, upload.Destination.ShortKey, upload.FolderId, document, upload.Bytes, upload.Digest) is { } refusal)
            {
                return new(new UploadStoreResult<UploadResult>.Refused(refusal), HasWrite: false);
            }

            var receipt = new UploadReceipt(upload.UploadId, upload.Destination, document.Id.Value, upload.FolderId,
                document.OriginalFileName, document.Size);
            documents.AddReceipt(receipt, workspace, upload.RequestHash);
            return new(new UploadStoreResult<UploadResult>.Committed(new(receipt, Created: true)), HasWrite: true);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase,
            $"The Index commit could not be confirmed. Retry upload {upload.UploadId} with the same request."), cancellationToken);

    /// <inheritdoc/>
    public Task<byte[]> ReadDocumentAsync(Guid workspaceId, string shortKey, DocumentId id, CancellationToken cancellationToken) =>
        _work.ReadAsync(db => new DocumentStore(db).ReadAsync(catalog.RequireWorkspace(workspaceId, cancellationToken), shortKey, id.Value,
            cancellationToken), IndexStorageFailures.Translate, cancellationToken);

    /// <inheritdoc/>
    public AdmitDocumentResult AdmitDocument(AdmittedCopy admitted, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Admitting a document under a given ID is not built yet.");

    // Within one workspace, a repeated upload ID returns its saved receipt only for the same request.
    private static UploadStoreResult<UploadResult> Replay(AdmittedUpload upload, IndexUploadReceiptRow retained)
    {
        if (retained.RequestHash != upload.RequestHash)
        {
            return new UploadStoreResult<UploadResult>.Refused(
                new UploadRejection.Conflict("This upload ID was already used for a different request."));
        }

        UploadReceipt receipt = StoredDocuments.Read<UploadReceipt>(retained.ReceiptJson);
        return receipt.UploadId == upload.UploadId && receipt.DocumentId == retained.DocumentId
            && receipt.Destination == upload.Destination && receipt.FolderId == upload.FolderId
            && receipt.OriginalFileName == upload.Document.OriginalFileName && receipt.Size == upload.Bytes.Length
            ? new UploadStoreResult<UploadResult>.Committed(new(receipt, Created: false))
            : throw new IndexStorageException("The retained upload receipt is invalid.");
    }
}
