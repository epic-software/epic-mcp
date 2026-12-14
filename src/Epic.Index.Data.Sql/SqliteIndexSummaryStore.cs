using Epic.Index;
using Epic.Index.Data.EntityFramework.Payloads;
using Epic.Index.Data.EntityFramework.Repositories;
using Epic.Index.Data.EntityFramework.Summaries;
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
    public Task<byte[]> ReadSummarySourceAsync(Guid requestId, CancellationToken cancellationToken) =>
        _work.ReadAsync(async db =>
        {
            SummaryRequest request = Admit(await new SummaryRequestStore(db).FindAsync(requestId, cancellationToken).ConfigureAwait(false));
            RetainedDocument retained = await new DocumentRepository(db, request.WorkspaceId, actor: null)
                .FindAsync(request.IndexKey, request.DocumentId, cancellationToken).ConfigureAwait(false)
                ?? throw new IndexNotFoundException(DocumentAdmission.Unavailable);
            return PayloadReference.Of(new(request.WorkspaceId), request.IndexKey, retained).Verify(await DocumentPayloadTable
                .FindAsync(db, request.WorkspaceId, request.IndexKey, request.DocumentId, cancellationToken).ConfigureAwait(false));
        }, IndexStorageFailures.Translate, cancellationToken);

    /// <inheritdoc/>
    public void ReserveSummary(Guid workspaceId, string shortKey, DocumentId id, IndexSummaryReservation reservation) =>
        _work.Write<bool>(db =>
        {
            new SummaryRequestStore(db).Reserve(catalog.RequireWorkspace(workspaceId), shortKey, id.Value, reservation);

            return new(true, HasWrite: true);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase,
            $"The Index commit could not be confirmed. Check summary request {reservation.RequestId} before making a new reservation."), CancellationToken.None);

    /// <inheritdoc/>
    public Task<IndexSummaryStatus> SummaryStatusAsync(Guid requestId, CancellationToken cancellationToken) =>
        _work.ReadAsync(async db =>
        {
            SummaryRequest request = Admit(await new SummaryRequestStore(db).FindAsync(requestId, cancellationToken).ConfigureAwait(false));
            return new IndexSummaryStatus(request.Completed, request.Title, request.Description);
        }, IndexStorageFailures.Translate, cancellationToken);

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
                requests.ApplyToDocument(request, title, description);
                requests.Complete(requestId);
            }

            return new(new IndexDocumentSummary(title, description), HasWrite: !request.Completed);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase,
            $"The Index commit could not be confirmed. Check summary request {requestId} before saving it again."), CancellationToken.None);

    private SummaryRequest Find(SummaryRequestStore requests, Guid requestId) => Admit(requests.Find(requestId));

    private SummaryRequest Admit(SummaryRequest? request) =>
        // A request ID names no workspace, so it must not reach a document outside the operator's limit.
        request is not null && catalog.Access.Allows(request.WorkspaceId)
            ? request
            : throw new IndexNotFoundException("The Index summary request is unavailable or superseded.");
}
