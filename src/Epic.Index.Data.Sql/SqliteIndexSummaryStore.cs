using Epic.Index;
using Epic.Index.Data.Sql.Projections;
using Epic.Index.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Persists summary reservations and applies a completed summary to its document.
/// </summary>
/// <param name="database">Runs each operation in its own transaction.</param>
/// <param name="catalog">Resolves workspaces and publishes the operator's workspace limit.</param>
internal sealed class SqliteIndexSummaryStore(IndexUnitOfWork database, IWorkspaceCatalogQueryService catalog) : IIndexSummaryStore
{
    /// <inheritdoc/>
    public byte[] ReadSummarySource(Guid requestId) => database.Read(session =>
    {
        SummaryRequest request = Find(session, requestId);
        return session.Documents.Read(request.WorkspaceId, request.IndexKey, request.DocumentId);
    });

    /// <inheritdoc/>
    public void ReserveSummary(Guid workspaceId, string shortKey, DocumentId id, IndexSummaryReservation reservation) =>
        database.Write(session => session.SummaryRequests.Reserve(catalog.RequireWorkspace(workspaceId), shortKey, id.Value, reservation));

    /// <inheritdoc/>
    public IndexSummaryStatus SummaryStatus(Guid requestId) => database.Read(session =>
    {
        SummaryRequest request = Find(session, requestId);
        return new IndexSummaryStatus(request.Completed, request.Title, request.Description);
    });

    /// <inheritdoc/>
    public IndexDocumentSummary CompleteSummary(Guid requestId, IndexSummaryUpdate update) => database.Write(session =>
    {
        SummaryRequest request = Find(session, requestId);
        if (request.Completed)
        {
            return new IndexDocumentSummary(request.Title, request.Description);
        }

        var title = update.TitleFor(request.SuggestTitle, request.Title);
        session.Documents.ApplySummary(request.WorkspaceId, request.IndexKey, request.DocumentId, title, update.Description);
        session.SummaryRequests.Complete(requestId);
        return new IndexDocumentSummary(title, update.Description);
    });

    private SummaryRequest Find(IndexSession session, Guid requestId)
    {
        SummaryRequest? request = session.SummaryRequests.Find(requestId);
        // A request ID names no workspace, so it must not reach a document outside the operator's limit.
        return request is not null && catalog.Access.Allows(request.WorkspaceId)
            ? request
            : throw new ArgumentException("The Index summary request is unavailable or superseded.");
    }
}
