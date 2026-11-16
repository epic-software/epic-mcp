using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Persists the reservation lifecycle independently of document admission.
/// </summary>
public interface IIndexSummaryStore
{
    /// <summary>
    /// Reads the verified bytes tied to an active summary request.
    /// </summary>
    byte[] ReadSummarySource(Guid requestId);

    /// <summary>
    /// Replaces a document's previous request with a new reservation.
    /// </summary>
    void ReserveSummary(Guid workspaceId, string shortKey, DocumentId id, IndexSummaryReservation reservation);

    /// <summary>
    /// Reads the current status of a summary request.
    /// </summary>
    IndexSummaryStatus SummaryStatus(Guid requestId);

    /// <summary>
    /// Completes a request atomically or returns its previously committed summary.
    /// </summary>
    IndexDocumentSummary CompleteSummary(Guid requestId, IndexSummaryUpdate update);
}
