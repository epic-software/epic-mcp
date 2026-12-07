using Epic.Index;
using Epic.Index.Data.Sql.Projections;
using Epic.Index.Data.Sql.RowMappers;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql.Stores;

/// <summary>
/// Finds, reserves and completes the summary reservations of documents.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
internal sealed class SummaryRequestStore(IndexDbContext db)
{
    /// <summary>
    /// Finds a reservation with the current metadata of its document.
    /// </summary>
    /// <param name="requestId">The identity of the reservation.</param>
    /// <returns>The reservation, or null when it is unknown or was replaced by a newer one.</returns>
    /// <remarks>A reservation names no workspace. The caller applies the workspace limit of the host.</remarks>
    internal SummaryRequest? Find(Guid requestId) => Query(requestId).SingleOrDefault();

    /// <summary>
    /// Finds a reservation with the current metadata of its document, for a read operation.
    /// </summary>
    /// <param name="requestId">The identity of the reservation.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The reservation, or null when it is unknown or was replaced by a newer one.</returns>
    /// <remarks>A reservation names no workspace. The caller applies the workspace limit of the host.</remarks>
    internal Task<SummaryRequest?> FindAsync(Guid requestId, CancellationToken cancellationToken) =>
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
    internal void Reserve(Guid workspace, string shortKey, string documentId, IndexSummaryReservation reservation)
    {
        Guid requestId = reservation.RequestId;
        var superseded = db.IndexSummaryRequests
            .Where(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && row.DocumentId == documentId)
            .ExecuteUpdate(set => set.SetProperty(row => row.RequestId, requestId)
                .SetProperty(row => row.SuggestTitle, reservation.SuggestTitle)
                .SetProperty(row => row.Completed, false));
        if (superseded == 0)
        {
            db.IndexSummaryRequests.Add(DocumentRowMapper.ToSummaryRequestRow(workspace, shortKey, documentId, reservation));
        }
    }

    /// <summary>
    /// Marks a reservation as completed.
    /// </summary>
    /// <param name="requestId">The identity of the reservation.</param>
    /// <remarks>Runs at once as one statement, inside the open transaction.</remarks>
    internal void Complete(Guid requestId) =>
        db.IndexSummaryRequests.Where(row => row.RequestId == requestId)
            .ExecuteUpdate(set => set.SetProperty(row => row.Completed, true));

    private IQueryable<SummaryRequest> Query(Guid requestId) => db.IndexSummaryRequests
        .Where(reservation => reservation.RequestId == requestId)
        .Select(reservation => new SummaryRequest(reservation.WorkspaceId, reservation.IndexKey, reservation.DocumentId,
            reservation.SuggestTitle, reservation.Completed, reservation.Document.Title, reservation.Document.Description));
}
