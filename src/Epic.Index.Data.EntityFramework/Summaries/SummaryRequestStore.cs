using Epic.Index;
using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.EntityFramework.Summaries;

/// <summary>
/// Finds, reserves and completes the summary reservations of documents.
/// </summary>
/// <remarks>
/// For a storage whose model has the table, see <see cref="IndexStorageModel.ConfigureSummaryRequests"/>. Bound to the
/// context of one operation. Not safe for concurrent use.
/// </remarks>
/// <param name="db">The operation-owned context.</param>
public sealed class SummaryRequestStore(IndexDataContext db)
{
    /// <summary>
    /// Finds a reservation with the current metadata of its document.
    /// </summary>
    /// <param name="requestId">The identity of the reservation.</param>
    /// <returns>The reservation, or null when it is unknown or was replaced by a newer one.</returns>
    /// <remarks>A reservation names no workspace. The caller applies the workspace limit of the host.</remarks>
    public SummaryRequest? Find(Guid requestId) => Query(requestId).SingleOrDefault();

    /// <summary>
    /// Finds a reservation with the current metadata of its document, for a read operation.
    /// </summary>
    /// <param name="requestId">The identity of the reservation.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The reservation, or null when it is unknown or was replaced by a newer one.</returns>
    /// <remarks>A reservation names no workspace. The caller applies the workspace limit of the host.</remarks>
    public Task<SummaryRequest?> FindAsync(Guid requestId, CancellationToken cancellationToken) =>
        Query(requestId).SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Makes a reservation the current one of its document.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The document the summary is reserved for.</param>
    /// <param name="reservation">The reservation with its identity and title policy.</param>
    /// <remarks>
    /// A document has one reservation row. Call it under the writer lock, which keeps the update of a
    /// retained row and the insert of a first one together.
    /// </remarks>
    public void Reserve(Guid workspace, string shortKey, string documentId, IndexSummaryReservation reservation)
    {
        Guid requestId = reservation.RequestId;
        var superseded = Requests
            .Where(row => row.WorkspaceId == workspace && IndexDataContext.SameText(row.IndexKey, shortKey) && row.DocumentId == documentId)
            .ExecuteUpdate(set => set.SetProperty(row => row.RequestId, requestId)
                .SetProperty(row => row.SuggestTitle, reservation.SuggestTitle)
                .SetProperty(row => row.Completed, false));
        if (superseded == 0)
        {
            Requests.Add(new()
            {
                WorkspaceId = workspace,
                IndexKey = shortKey,
                DocumentId = documentId,
                RequestId = reservation.RequestId,
                SuggestTitle = reservation.SuggestTitle,
                Completed = false
            });
        }
    }

    /// <summary>
    /// Replaces the title and the description of the document of a reservation with those of its completed summary.
    /// </summary>
    /// <param name="request">The reservation, which names the document.</param>
    /// <param name="title">The title after the summary.</param>
    /// <param name="description">The description after the summary.</param>
    /// <remarks>Runs at once as one statement, inside the open transaction.</remarks>
    public void ApplyToDocument(SummaryRequest request, string title, string description) =>
        db.IndexDocuments
            .Where(row => row.WorkspaceId == request.WorkspaceId && IndexDataContext.SameText(row.IndexKey, request.IndexKey) && row.DocumentId == request.DocumentId)
            .ExecuteUpdate(set => set.SetProperty(row => row.Description, description).SetProperty(row => row.Title, title));

    /// <summary>
    /// Marks a reservation as completed.
    /// </summary>
    /// <param name="requestId">The identity of the reservation.</param>
    /// <remarks>Runs at once as one statement, inside the open transaction.</remarks>
    public void Complete(Guid requestId) =>
        Requests.Where(row => row.RequestId == requestId)
            .ExecuteUpdate(set => set.SetProperty(row => row.Completed, true));

    // The context declares no set for the reservations, so a storage without their table has no entity type for them.
    private DbSet<IndexSummaryRequestRow> Requests => db.Set<IndexSummaryRequestRow>();

    private IQueryable<SummaryRequest> Query(Guid requestId) => Requests
        .Where(reservation => reservation.RequestId == requestId)
        .Select(reservation => new SummaryRequest(reservation.WorkspaceId, reservation.IndexKey, reservation.DocumentId,
            reservation.SuggestTitle, reservation.Completed, reservation.Document.Title, reservation.Document.Description));
}
