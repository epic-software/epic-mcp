using Epic.Index;
using Epic.Index.Data.Sql.Projections;
using Epic.Index.Data.Sql.Stores;
using Epic.Index.Domain;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Persists summary reservations and applies a completed summary to its document.
/// </summary>
/// <param name="factory">Creates a context for each operation.</param>
/// <param name="catalog">Resolves workspaces and publishes the operator's workspace limit.</param>
internal sealed class SqliteIndexSummaryStore(IDbContextFactory<IndexDbContext> factory, IWorkspaceCatalogQueryService catalog) : IIndexSummaryStore
{
    /// <inheritdoc/>
    public async Task<byte[]> ReadSummarySourceAsync(Guid requestId, CancellationToken cancellationToken)
    {
        try
        {
            await using IndexDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using SqliteTransaction transaction = await db.BeginDeferredTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using IDbContextTransaction? enlistment = await db.Database.UseTransactionAsync(transaction, cancellationToken).ConfigureAwait(false);
            SummaryRequest request = Admit(await new SummaryRequestStore(db).FindAsync(requestId, cancellationToken).ConfigureAwait(false));
            byte[] bytes = await new DocumentStore(db).ReadAsync(request.WorkspaceId, request.IndexKey, request.DocumentId, cancellationToken)
                .ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return bytes;
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <inheritdoc/>
    public void ReserveSummary(Guid workspaceId, string shortKey, DocumentId id, IndexSummaryReservation reservation)
    {
        try
        {
            using IndexDbContext db = factory.CreateDbContext();
            using IDbContextTransaction transaction = db.Database.BeginTransaction();
            new SummaryRequestStore(db).Reserve(catalog.RequireWorkspace(workspaceId), shortKey, id.Value, reservation);
            db.SaveChanges();
            transaction.Commit();
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <inheritdoc/>
    public async Task<IndexSummaryStatus> SummaryStatusAsync(Guid requestId, CancellationToken cancellationToken)
    {
        try
        {
            await using IndexDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            SummaryRequest request = Admit(await new SummaryRequestStore(db).FindAsync(requestId, cancellationToken).ConfigureAwait(false));
            return new IndexSummaryStatus(request.Completed, request.Title, request.Description);
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <inheritdoc/>
    public IndexDocumentSummary CompleteSummary(Guid requestId, IndexSummaryUpdate update)
    {
        try
        {
            using IndexDbContext db = factory.CreateDbContext();
            using IDbContextTransaction transaction = db.Database.BeginTransaction();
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

            transaction.Commit();
            return new IndexDocumentSummary(title, description);
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    private SummaryRequest Find(SummaryRequestStore requests, Guid requestId) => Admit(requests.Find(requestId));

    private SummaryRequest Admit(SummaryRequest? request) =>
        // A request ID names no workspace, so it must not reach a document outside the operator's limit.
        request is not null && catalog.Access.Allows(request.WorkspaceId)
            ? request
            : throw new ArgumentException("The Index summary request is unavailable or superseded.");
}
