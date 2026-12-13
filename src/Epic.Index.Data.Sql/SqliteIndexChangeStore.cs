using System.Text.Json;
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
/// <para>
/// Each operation runs under the writer lock, in one order: it looks the request up in the record of requests,
/// applies the rules on retained state, draws the budget of the effect, writes, and adds the row of the request.
/// So the lookup sees the state that the commit changes, a repeat and a refused request draw no budget of the
/// effect, and two identical requests at the same moment commit once: the second waits for the lock and then finds
/// the row.
/// </para>
/// <para>
/// An operation that refuses writes nothing: what it staged is dropped with its context.
/// </para>
/// </remarks>
/// <param name="factory">Creates a context for each operation.</param>
/// <param name="catalog">Resolves the workspaces this host may serve.</param>
/// <param name="clock">Gives the time of a commit.</param>
internal sealed class SqliteIndexChangeStore(IDbContextFactory<IndexDbContext> factory, IWorkspaceCatalogQueryService catalog, TimeProvider clock)
    : IIndexChangeStore
{
    private readonly SqliteUnitOfWork<IndexDbContext> _work = new(factory, QueryTrackingBehavior.NoTracking);

    /// <inheritdoc/>
    public IndexChange CreateIndex(KnowledgeIndex index, IndexRequest request, CancellationToken cancellationToken) =>
        _work.Write<IndexChange>(db =>
        {
            Guid workspace = catalog.RequireWorkspace(index.WorkspaceId, cancellationToken);
            string created = IndexAddress.OfIndex(workspace, index.ShortKey);
            if (Settled(db, request.Entry, created) is { } settled)
            {
                return new(settled, HasWrite: false);
            }

            var indexes = new IndexStore(db);
            if (indexes.Exists(workspace, index.ShortKey))
            {
                return new(Refuse(new IndexChangeRefusal.AlreadyExists("An index with that key already exists in this workspace.")),
                    HasWrite: false);
            }

            request.Budget.Draw();
            indexes.Add(index, workspace);
            return new(Commit(db, request.Entry, workspace, IndexReceipts.IndexCreated(workspace, index)), HasWrite: true);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase, Unconfirmed(request.Entry.RequestId)), cancellationToken);

    /// <inheritdoc/>
    /// <remarks>Callers must not mutate the byte buffer of the document during the operation.</remarks>
    public IndexChange AddDocument(AdmittedDocument document, IndexRequest request, CancellationToken cancellationToken) =>
        _work.Write<IndexChange>(db =>
        {
            Guid workspace = catalog.RequireWorkspace(document.Destination.WorkspaceId, cancellationToken);
            string shortKey = document.Destination.ShortKey;
            var documents = new DocumentStore(db);
            // The first send derived the ID of the document. The upload that it wrote in the same commit, under the request
            // ID, still says which one that was, so a repeat answers with the address of that document and of no other.
            IndexUploadReceiptRow? upload = documents.FindReceipt(workspace, document.RequestId);
            string? stored = upload is not null && upload.IndexKey == shortKey
                ? IndexAddress.OfDocument(workspace, shortKey, upload.DocumentId)
                : null;
            if (Settled(db, request.Entry, stored) is { } settled)
            {
                return new(settled, HasWrite: false);
            }

            if (upload is not null)
            {
                // The ID has no row in the record of requests, so an upload through another door used it.
                return new(Refuse(new IndexChangeRefusal.RequestIdReused()), HasWrite: false);
            }

            if (new IndexStore(db).Find(workspace, shortKey) is not { } index)
            {
                return new(Refuse(new IndexChangeRefusal.NotFound(IndexStore.Unavailable)), HasWrite: false);
            }

            Guid folderId = FindOrStageFolder(new FolderStore(db), index, document.FolderName, out bool folderMade);
            MarkdownDocument metadata = document.Document;
            if (documents.StageUpload(workspace, shortKey, folderId, metadata, document.Bytes, document.Digest) is { } rejection)
            {
                // Nothing is saved, so a folder that was staged for this document is not made either.
                return new(Refuse(rejection switch
                {
                    UploadRejection.IdentityCollision => new IndexChangeRefusal.IdentityCollision(),
                    UploadRejection.Conflict conflict => new IndexChangeRefusal.AlreadyExists(conflict.Message),
                    UploadRejection.DestinationMissing missing => new IndexChangeRefusal.NotFound(missing.Message)
                }), HasWrite: false);
            }

            request.Budget.Draw();
            // The request ID is also the upload ID, so an upload through another door cannot take it afterwards.
            documents.AddReceipt(new(document.RequestId, document.Destination, metadata.Id.Value, folderId, metadata.OriginalFileName,
                metadata.Size), workspace, request.Entry.Fingerprint);
            return new(Commit(db, request.Entry, workspace, IndexReceipts.DocumentAdded(document, folderMade)), HasWrite: true);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase, Unconfirmed(request.Entry.RequestId)), cancellationToken);

    // The first step inside the write: what the record of requests settles about this request ID, or null for a new request.
    // Every operation here creates one thing, and the address is that of the thing that this request ID created, as far as
    // the rest of the database knows it; null when it knows none. A kept receipt that names anything else gives the caller
    // a wrong address to go on with, so it is reported as invalid data and never as a repeat that succeeded.
    private static IndexChange? Settled(IndexDbContext db, RequestEntry request, string? created) =>
        Find(db, request) switch
        {
            RequestLookup.Repeat { Made: { Effects: [{ Kind: "created" } effect] } made }
                when created is not null && string.Equals(effect.Address, created, StringComparison.Ordinal) =>
                new IndexChange.Committed(made, Repeated: true),
            RequestLookup.Repeat => throw new IndexKeptReceiptException(request.RequestId),
            RequestLookup.Reused => Refuse(new IndexChangeRefusal.RequestIdReused()),
            RequestLookup.Unused => null
        };

    // The record reads a receipt only for the same request, so one that cannot be read belongs to a request that is committed.
    private static RequestLookup Find(IndexDbContext db, RequestEntry request)
    {
        try
        {
            return RequestLedger.Find(db, request);
        }
        catch (JsonException unreadable)
        {
            throw new IndexKeptReceiptException(request.RequestId, unreadable);
        }
    }

    // The last step before the commit: the row of the request, with the receipt that a repeat gets back.
    private IndexChange.Committed Commit(IndexDbContext db, RequestEntry request, Guid workspace, RequestMade made)
    {
        RequestLedger.Add(db, request, workspace, made, clock.GetUtcNow());
        return new(made, Repeated: false);
    }

    // The retained folder with that name, or a new one that is staged to commit with its first document.
    private static Guid FindOrStageFolder(FolderStore folders, IndexRow index, string name, out bool made)
    {
        if (folders.Find(index.WorkspaceId, index.IndexKey, name) is { } retained)
        {
            made = false;
            return retained;
        }

        // The index admits the name, as it does for a folder that is made on its own.
        Folder folder = new KnowledgeIndex(index.WorkspaceId, index.IndexKey, index.Title, index.Description).CreateFolder(name);
        folders.Add(folder, index.WorkspaceId, index.IndexKey);
        made = true;
        return folder.Id;
    }

    private static IndexChange.Refused Refuse(IndexChangeRefusal reason) => new(reason);

    private static string Unconfirmed(Guid requestId) =>
        $"The Index commit could not be confirmed. Send request {requestId} again with the same requestId and the same content.";
}
