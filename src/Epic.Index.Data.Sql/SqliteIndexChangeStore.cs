using Epic.Index.Data.EntityFramework.Repositories;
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
/// <para>
/// The order of the steps is that of <see cref="RequestWriter{TContext}"/>. An operation here tells what Index knows of an
/// earlier send, gathers what the database retains and stages its change. Every operation creates one thing.
/// </para>
/// <para>
/// Whether a document may be stored is decided by <see cref="DocumentAdmission"/>, as it is for every other way to
/// store one. This store only gathers the facts, with synchronous queries, because the record of requests is written
/// under a synchronous writer lock.
/// </para>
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
            var indexes = new IndexRepository(db, index.WorkspaceId);
            if (indexes.Find(index.ShortKey) is not null)
            {
                return Refuse(new IndexChangeRefusal.AlreadyExists("An index with that key already exists in this workspace."));
            }

            indexes.Add(index);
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
            RetainedUpload? upload = new DocumentRepository(db, workspace, actor: null).FindReceipt(document.RequestId);
            return new(upload is not null && upload.IndexKey == shortKey
                ? Created(IndexAddress.OfDocument(workspace, shortKey, upload.DocumentId))
                : null, IsTaken: upload is not null);
        }, db =>
        {
            // The person who asked, as the door named them, is kept on the document and on its upload.
            var documents = new DocumentRepository(db, workspace, request.Entry.Origin.Asker);
            var folders = new FolderRepository(db, workspace);
            MarkdownDocument metadata = document.Document;
            var folder = new FolderChoice.Named(document.FolderName, MakeWhenMissing: true);
            IndexEntry? index = new IndexRepository(db, workspace).Find(shortKey);
            Guid? folderId = index is null ? null : folders.Find(shortKey, folder.Name);
            var facts = new DocumentAdmissionFacts(index, index is null ? null : documents.Find(shortKey, metadata.Id.Value), folderId,
                folderId is { } retained && documents.IsFileNameTaken(retained, metadata.OriginalFileName));
            DocumentAdmissionDecision decision = DocumentAdmission.Decide(facts, document.Digest, folder);
            if (decision.ToUploadRejection() is { } rejection)
            {
                return Refuse(rejection switch
                {
                    UploadRejection.IdentityCollision => new IndexChangeRefusal.IdentityCollision(),
                    UploadRejection.Conflict conflict => new IndexChangeRefusal.AlreadyExists(conflict.Message),
                    UploadRejection.DestinationMissing missing => new IndexChangeRefusal.NotFound(missing.Message)
                });
            }

            var admit = (DocumentAdmissionDecision.Admit)decision;
            Guid destination = admit.FolderId ?? Make(folders, shortKey, folder.Name);
            IndexDocument staged = documents.Add(shortKey, destination, metadata, document.Digest, document.Bytes);

            // The request ID is also the upload ID, so an upload through another door cannot take it afterwards.
            documents.AddReceipt(new(document.RequestId, document.Destination, metadata.Id.Value, staged.FolderId, metadata.OriginalFileName,
                metadata.Size), request.Entry.Fingerprint);
            return new RequestStaging<IndexChangeRefusal>.Staged(IndexReceipts.DocumentAdded(document, folderMade: admit.FolderId is null));
        }, cancellationToken);
    }

    // The folder is admitted as one that is made on its own, and commits with its first document.
    private static Guid Make(FolderRepository folders, string shortKey, string name)
    {
        var added = Folder.Admit(name);
        folders.Add(shortKey, added);
        return added.Id;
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
