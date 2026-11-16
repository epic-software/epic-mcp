using Epic.Index;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.StoredFormats;
using Epic.Index.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Commits an upload with its bytes and receipt in one transaction, and reads verified document content.
/// </summary>
/// <param name="database">Runs each operation in its own transaction.</param>
/// <param name="catalog">Resolves the workspaces this host may serve.</param>
internal sealed class SqliteIndexDocumentStore(IndexUnitOfWork database, IWorkspaceCatalogQueryService catalog) : IIndexDocumentStore
{
    /// <inheritdoc/>
    /// <remarks>Callers must not mutate the request buffer during the operation.</remarks>
    public UploadStoreResult Upload(AdmittedUpload upload, CancellationToken cancellationToken) => database.Write<UploadStoreResult>(session =>
    {
        Guid workspace = catalog.RequireWorkspace(upload.Destination.WorkspaceId);
        MarkdownDocument document = upload.Document;
        if (session.Documents.FindReceipt(upload.UploadId) is { } retained)
        {
            return new UploadStoreResult.Committed(Replay(upload, retained), false);
        }

        if (!session.Documents.TryAdd(workspace, upload.Destination.ShortKey, upload.FolderId, document, upload.Bytes, upload.Digest))
        {
            return new UploadStoreResult.IdentityCollision();
        }

        var receipt = new UploadReceipt(upload.UploadId, upload.Destination, document.Id.Value, upload.FolderId,
            document.OriginalFileName, document.Size);
        session.Documents.AddReceipt(receipt, workspace, upload.RequestHash);
        return new UploadStoreResult.Committed(receipt, true);
    }, cancellationToken);

    /// <inheritdoc/>
    public byte[] ReadDocument(Guid workspaceId, string shortKey, DocumentId id) =>
        database.Read(session => session.Documents.Read(catalog.RequireWorkspace(workspaceId), shortKey, id.Value));

    // A repeated upload ID returns its saved receipt only for the same request; any other use of the ID is a conflict.
    private static UploadReceipt Replay(AdmittedUpload upload, IndexUploadReceiptRow retained)
    {
        if (retained.RequestHash != upload.RequestHash)
        {
            throw new IndexConflictException("This upload ID was already used for a different request.");
        }

        UploadReceipt receipt = StoredDocuments.Read<UploadReceipt>(retained.ReceiptJson);
        return receipt.UploadId == upload.UploadId && receipt.DocumentId == retained.DocumentId
            && receipt.Destination == upload.Destination && receipt.FolderId == upload.FolderId
            && receipt.OriginalFileName == upload.Document.OriginalFileName && receipt.Size == upload.Bytes.Length
            ? receipt
            : throw new IndexStorageException("The retained upload receipt is invalid.");
    }
}
