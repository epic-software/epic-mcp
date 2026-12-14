using Epic.Index;
using Epic.Index.Data.Sql.Extensions;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.StoredFormats;
using Epic.Index.Data.Sql.Stores;
using Epic.Index.Domain;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Commits an upload with its bytes and receipt in one transaction, admits a document under a given identity,
/// and reads verified document content.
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

            if (documents.Stage(workspace, upload.Destination.ShortKey, new FolderChoice.ById(upload.FolderId), document, upload.Bytes, upload.Digest)
                .ToUploadRejection() is { } refusal)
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
    /// <remarks>
    /// The lookups and the write share the writer lock, so two callers that admit the same identity at the same
    /// moment store it once: the second waits for the lock and then finds the document. A call that finds the
    /// document writes nothing, and no upload receipt is kept: the identity is what a repeat is told by.
    /// Callers must not mutate the request buffer during the operation.
    /// </remarks>
    public AdmitDocumentResult AdmitDocument(AdmittedCopy admitted, CancellationToken cancellationToken) =>
        _work.Write<AdmitDocumentResult>(db =>
        {
            Guid workspace = catalog.RequireWorkspace(admitted.Destination.WorkspaceId, cancellationToken);
            AdmitDocumentResult result = new DocumentStore(db).Stage(workspace, admitted.Destination.ShortKey,
                new FolderChoice.Named(admitted.Folder, MakeWhenMissing: false), admitted.Document, admitted.Bytes, admitted.Digest) switch
            {
                DocumentStaging.Staged staged => new(staged.Document, Created: true),
                DocumentStaging.AlreadyThere there => new(there.Document, Created: false),
                DocumentStaging.Refused refused => throw RefusalOfCopy(refused.Reason, admitted.Document.Id)
            };
            return new(result, HasWrite: result.Created);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase,
            $"The Index commit could not be confirmed. Admit document {admitted.Document.Id.Value} again with the same content."), cancellationToken);

    // A copy keeps the ID it has elsewhere, so its caller is told whether the ID or the filename is in the way.
    private static Exception RefusalOfCopy(DocumentRefusal reason, DocumentId documentId) => reason switch
    {
        DocumentRefusal.IndexMissing => new IndexNotFoundException(IndexStore.Unavailable),
        DocumentRefusal.FolderMissing => new IndexNotFoundException("This index has no folder with that name."),
        DocumentRefusal.IdentityUsed => new IndexConflictException(
            $"The document ID {documentId.Value} already holds other content in this index.", AdmitDocumentConflicts.DocumentId),
        DocumentRefusal.FileNameTaken => new IndexConflictException(DocumentStore.FileNameTaken, AdmitDocumentConflicts.FileName),
        _ => new InvalidOperationException($"The refusal {reason} has no answer for a copy.")
    };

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
