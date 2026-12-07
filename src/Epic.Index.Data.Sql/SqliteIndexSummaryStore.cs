using Epic.Index;
using Epic.Index.Data.Sql.Projections;
using Epic.Index.Data.Sql.Stores;
using Epic.Index.Domain;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Persists summary reservations and applies a completed summary to its document.
/// </summary>
/// <param name="factory">Creates a context for each operation.</param>
/// <param name="catalog">Resolves workspaces and publishes the operator's workspace limit.</param>
internal sealed class SqliteIndexSummaryStore(IDbContextFactory<IndexDbContext> factory, IWorkspaceCatalogQueryService catalog) : IIndexSummaryStore
{
    private readonly SqliteUnitOfWork<IndexDbContext> _work = new(factory, QueryTrackingBehavior.NoTracking);

    /// <inheritdoc/>
    public byte[] ReadSummarySource(Guid requestId) =>
        _work.Read<byte[]>(db =>
        {
            SummaryRequest request = Find(new SummaryRequestStore(db), requestId);
            byte[] bytes = new DocumentStore(db).Read(request.WorkspaceId, request.IndexKey, request.DocumentId);
            return bytes;
        }, IndexStorageFailures.Translate, CancellationToken.None);

    /// <inheritdoc/>
    public void ReserveSummary(Guid workspaceId, string shortKey, DocumentId id, IndexSummaryReservation reservation) =>
        _work.Write<bool>(db =>
        {
            new SummaryRequestStore(db).Reserve(catalog.RequireWorkspace(workspaceId), shortKey, id.Value, reservation);

            return new(true, HasWrite: true);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase,
            $"The Index commit could not be confirmed. Check summary request {reservation.RequestId} before making a new reservation."), CancellationToken.None);

    /// <inheritdoc/>
    public IndexSummaryStatus SummaryStatus(Guid requestId) =>
        _work.Read<IndexSummaryStatus>(db =>
        {
            SummaryRequest request = Find(new SummaryRequestStore(db), requestId);
            return new IndexSummaryStatus(request.Completed, request.Title, request.Description);
        }, IndexStorageFailures.Translate, CancellationToken.None);

    /// <inheritdoc/>
    public IndexDocumentSummary CompleteSummary(Guid requestId, IndexSummaryUpdate update) =>
        _work.Write<IndexDocumentSummary>(db =>
        {
            var requests = new SummaryRequestStore(db);
            SummaryRequest request = Find(requests, requestId);
            var title = request.Title;
            var description = request.Description;
            if (!request.Completed)
            {
                title = update.TitleFor(request.SuggestTitle, request.Title);
                description = update.Description;
                new DocumentStore(db).ApplySummary(request.WorkspaceId, request.IndexKey, request.DocumentId, title, description);
                requests.Complete(requestId);
            }

            return new(new IndexDocumentSummary(title, description), HasWrite: !request.Completed);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase,
            $"The Index commit could not be confirmed. Check summary request {requestId} before saving it again."), CancellationToken.None);

    private SummaryRequest Find(SummaryRequestStore requests, Guid requestId)
    {
        SummaryRequest? request = requests.Find(requestId);
        // A request ID names no workspace, so it must not reach a document outside the operator's limit.
        return request is not null && catalog.Access.Allows(request.WorkspaceId)
            ? request
            : throw new ArgumentException("The Index summary request is unavailable or superseded.");
    }
}
