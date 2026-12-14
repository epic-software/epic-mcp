using Epic.Index.Data.Sql.Extensions;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.Stores;
using Epic.Index.Domain;
using Epic.Infra.Sqlite;
using Epic.Requests;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Commits the change of one typed request in one transaction, with the row of the request in the record of requests.
/// </summary>
/// <remarks>
/// The order of the steps is that of <see cref="RequestWriter{TContext}"/>. An operation here tells what Index knows of an
/// earlier send, applies the rules on retained state and stages its change. Every operation creates one thing.
/// </remarks>
/// <param name="factory">Creates a context for each operation.</param>
/// <param name="catalog">Resolves the workspaces this host may serve.</param>
/// <param name="clock">Gives the time of a commit.</param>
internal sealed class SqliteIndexChangeStore(IDbContextFactory<IndexDbContext> factory, IWorkspaceCatalogQueryService catalog, TimeProvider clock)
    : IIndexChangeStore
{
    private readonly RequestWriter<IndexDbContext> _requests = new(new(factory, QueryTrackingBehavior.NoTracking), clock);

    /// <inheritdoc/>
    public IndexChange CreateIndex(KnowledgeIndex index, IndexRequest request, CancellationToken cancellationToken) =>
        Write(index.WorkspaceId, request, _ => new(Created(IndexAddress.OfIndex(index.WorkspaceId, index.ShortKey))), db =>
        {
            var indexes = new IndexStore(db);
            if (indexes.Exists(index.WorkspaceId, index.ShortKey))
            {
                return Refuse(new IndexChangeRefusal.AlreadyExists("An index with that key already exists in this workspace."));
            }

            indexes.Add(index, index.WorkspaceId);
            return new RequestStaging<IndexChangeRefusal>.Staged(IndexReceipts.IndexCreated(index.WorkspaceId, index));
        }, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>Callers must not mutate the byte buffer of the document during the operation.</remarks>
    public IndexChange AddDocument(AdmittedDocument document, IndexRequest request, CancellationToken cancellationToken)
    {
        (Guid workspace, string shortKey) = document.Destination;
        return Write(workspace, request, db =>
        {
            // The first send derived the ID of the document. The upload that it wrote in the same commit, under the request
            // ID, still says which one that was, so a repeat answers with the address of that document and of no other. An
            // upload without a row in the record of requests came through another door, and it took the ID.
            IndexUploadReceiptRow? upload = new DocumentStore(db).FindReceipt(workspace, document.RequestId);
            return new(upload is not null && upload.IndexKey == shortKey
                ? Created(IndexAddress.OfDocument(workspace, shortKey, upload.DocumentId))
                : null, IsTaken: upload is not null);
        }, db =>
        {
            var documents = new DocumentStore(db);
            MarkdownDocument metadata = document.Document;
            DocumentStaging staging = documents.Stage(workspace, shortKey, new FolderChoice.Named(document.FolderName, MakeWhenMissing: true),
                metadata, document.Bytes, document.Digest);
            if (staging.ToUploadRejection() is { } rejection)
            {
                // Nothing is saved, so a folder that was staged for this document is not made either.
                return Refuse(rejection switch
                {
                    UploadRejection.IdentityCollision => new IndexChangeRefusal.IdentityCollision(),
                    UploadRejection.Conflict conflict => new IndexChangeRefusal.AlreadyExists(conflict.Message),
                    UploadRejection.DestinationMissing missing => new IndexChangeRefusal.NotFound(missing.Message)
                });
            }

            var staged = (DocumentStaging.Staged)staging;

            // The request ID is also the upload ID, so an upload through another door cannot take it afterwards.
            documents.AddReceipt(new(document.RequestId, document.Destination, metadata.Id.Value, staged.Document.FolderId, metadata.OriginalFileName,
                metadata.Size), workspace, request.Entry.Fingerprint);
            return new RequestStaging<IndexChangeRefusal>.Staged(IndexReceipts.DocumentAdded(document, staged.FolderMade));
        }, cancellationToken);
    }

    private IndexChange Write(Guid workspace, IndexRequest request, Func<IndexDbContext, RequestTrace> trace,
        Func<IndexDbContext, RequestStaging<IndexChangeRefusal>> stage, CancellationToken cancellationToken) =>
        _requests.Write(request.Entry, request.Budget, () => catalog.RequireWorkspace(workspace, cancellationToken), trace, stage,
            (error, phase) => IndexStorageFailures.Translate(error, phase, Unconfirmed(request.Entry.RequestId)), cancellationToken) switch
        {
            RequestWrite<IndexChangeRefusal>.Committed committed => new IndexChange.Committed(committed.Made, committed.Repeated),
            RequestWrite<IndexChangeRefusal>.Refused refused => new IndexChange.Refused(refused.Reason),
            RequestWrite<IndexChangeRefusal>.Reused => new IndexChange.Refused(new IndexChangeRefusal.RequestIdReused()),
            RequestWrite<IndexChangeRefusal>.Damaged damaged => throw new IndexKeptReceiptException(request.Entry.RequestId, damaged.Cause)
        };

    private static RequestEffect Created(string address) => new(IndexReceipts.Created, address);

    private static RequestStaging<IndexChangeRefusal>.Refused Refuse(IndexChangeRefusal reason) => new(reason);

    private static string Unconfirmed(Guid requestId) =>
        $"The Index commit could not be confirmed. Send request {requestId} again with the same requestId and the same content.";
}
