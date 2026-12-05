using Epic.Index;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.StoredFormats;
using Epic.Index.Data.Sql.Stores;
using Epic.Index.Domain;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Commits an upload with its bytes and receipt in one transaction, and reads verified document content.
/// </summary>
/// <param name="factory">Creates a context for each operation.</param>
/// <param name="catalog">Resolves the workspaces this host may serve.</param>
internal sealed class SqliteIndexDocumentStore(IDbContextFactory<IndexDbContext> factory, IWorkspaceCatalogQueryService catalog) : IIndexDocumentStore
{
    /// <inheritdoc/>
    /// <remarks>Callers must not mutate the request buffer during the operation.</remarks>
    public UploadStoreResult Upload(AdmittedUpload upload, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using IndexDbContext db = factory.CreateDbContext();
            using IDbContextTransaction transaction = db.Database.BeginTransaction();
            Guid workspace = catalog.RequireWorkspace(upload.Destination.WorkspaceId, cancellationToken);
            MarkdownDocument document = upload.Document;
            var documents = new DocumentStore(db);
            UploadStoreResult result;
            if (documents.FindReceipt(workspace, upload.UploadId) is { } retained)
            {
                result = new UploadStoreResult.Committed(Replay(upload, retained), false);
            }
            else if (documents.TryAdd(workspace, upload.Destination.ShortKey, upload.FolderId, document, upload.Bytes, upload.Digest))
            {
                var receipt = new UploadReceipt(upload.UploadId, upload.Destination, document.Id.Value, upload.FolderId,
                    document.OriginalFileName, document.Size);
                documents.AddReceipt(receipt, workspace, upload.RequestHash);
                result = new UploadStoreResult.Committed(receipt, true);
            }
            else
            {
                result = new UploadStoreResult.IdentityCollision();
            }

            cancellationToken.ThrowIfCancellationRequested();
            db.SaveChanges();
            transaction.Commit();
            return result;
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <inheritdoc/>
    public async Task<byte[]> ReadDocumentAsync(Guid workspaceId, string shortKey, DocumentId id, CancellationToken cancellationToken)
    {
        try
        {
            await using IndexDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            return await new DocumentStore(db).ReadAsync(catalog.RequireWorkspace(workspaceId, cancellationToken), shortKey, id.Value,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    // Within one workspace, a repeated upload ID returns its saved receipt only for the same request.
    private static UploadReceipt Replay(AdmittedUpload upload, IndexUploadReceiptRow retained)
    {
        if (retained.RequestHash != upload.RequestHash)
        {
            throw new UploadConflictException("This upload ID was already used for a different request.");
        }

        UploadReceipt receipt = StoredDocuments.Read<UploadReceipt>(retained.ReceiptJson);
        return receipt.UploadId == upload.UploadId && receipt.DocumentId == retained.DocumentId
            && receipt.Destination == upload.Destination && receipt.FolderId == upload.FolderId
            && receipt.OriginalFileName == upload.Document.OriginalFileName && receipt.Size == upload.Bytes.Length
            ? receipt
            : throw new IndexStorageException("The retained upload receipt is invalid.");
    }
}
