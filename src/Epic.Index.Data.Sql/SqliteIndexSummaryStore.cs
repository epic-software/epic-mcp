using Epic.Index;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Domain;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Persists summary reservations and applies a completed summary to its document.
/// </summary>
/// <param name="database">Runs each operation in its own transaction.</param>
/// <param name="catalog">Resolves workspaces and publishes the operator's workspace limit.</param>
internal sealed class SqliteIndexSummaryStore(IndexUnitOfWork database, IWorkspaceCatalogQueryService catalog) : IIndexSummaryStore
{
    /// <inheritdoc/>
    public byte[] ReadSummarySource(Guid requestId) => database.Read(db =>
    {
        SummaryRequest request = Find(db, requestId);
        return StoredMarkdown.Read(db, request.WorkspaceId, request.IndexKey, request.DocumentId);
    });

    /// <inheritdoc/>
    public void ReserveSummary(Guid workspaceId, string shortKey, DocumentId id, IndexSummaryReservation reservation) => database.Write(db =>
    {
        Guid workspace = catalog.RequireWorkspace(workspaceId);
        var documentId = id.Value;
        Guid requestId = reservation.RequestId;
        // A document has one reservation row. The writer lock keeps the update and the insert that follows it together.
        var superseded = db.IndexSummaryRequests
            .Where(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && row.DocumentId == documentId)
            .ExecuteUpdate(set => set.SetProperty(row => row.RequestId, requestId)
                .SetProperty(row => row.SuggestTitle, reservation.SuggestTitle)
                .SetProperty(row => row.Completed, false));
        if (superseded == 0)
        {
            db.Add(new IndexSummaryRequestRow
            {
                WorkspaceId = workspace,
                IndexKey = shortKey,
                DocumentId = documentId,
                RequestId = requestId,
                SuggestTitle = reservation.SuggestTitle,
                Completed = false
            });
        }
    });

    /// <inheritdoc/>
    public IndexSummaryStatus SummaryStatus(Guid requestId) => database.Read(db =>
    {
        SummaryRequest request = Find(db, requestId);
        return new IndexSummaryStatus(request.Completed, request.Title, request.Description);
    });

    /// <inheritdoc/>
    public IndexDocumentSummary CompleteSummary(Guid requestId, IndexSummaryUpdate update) => database.Write(db =>
    {
        SummaryRequest request = Find(db, requestId);
        if (request.Completed)
        {
            return new IndexDocumentSummary(request.Title, request.Description);
        }

        var title = update.TitleFor(request.SuggestTitle, request.Title);
        db.IndexDocuments
            .Where(row => row.WorkspaceId == request.WorkspaceId && row.IndexKey == request.IndexKey && row.DocumentId == request.DocumentId)
            .ExecuteUpdate(set => set.SetProperty(row => row.Description, update.Description).SetProperty(row => row.Title, title));
        db.IndexSummaryRequests.Where(row => row.RequestId == requestId)
            .ExecuteUpdate(set => set.SetProperty(row => row.Completed, true));
        return new IndexDocumentSummary(title, update.Description);
    });

    private SummaryRequest Find(IndexDbContext db, Guid requestId)
    {
        IQueryable<SummaryRequest> requests =
            from reservation in db.IndexSummaryRequests
            join document in db.IndexDocuments
                on new { reservation.WorkspaceId, reservation.IndexKey, reservation.DocumentId }
                equals new { document.WorkspaceId, document.IndexKey, document.DocumentId }
            where reservation.RequestId == requestId
            select new SummaryRequest(reservation.WorkspaceId, reservation.IndexKey, reservation.DocumentId,
                reservation.SuggestTitle, reservation.Completed, document.Title, document.Description);
        SummaryRequest? request = requests.SingleOrDefault();
        // A request ID names no workspace, so it must not reach a document outside the operator's limit.
        return request is not null && catalog.Access.Allows(request.WorkspaceId)
            ? request
            : throw new ArgumentException("The Index summary request is unavailable or superseded.");
    }

    private sealed record SummaryRequest(Guid WorkspaceId, string IndexKey, string DocumentId,
        bool SuggestTitle, bool Completed, string Title, string Description);
}
