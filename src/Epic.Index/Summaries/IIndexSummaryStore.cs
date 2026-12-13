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
    /// <param name="requestId">The identity of the reservation.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The original bytes of the reserved document.</returns>
    Task<byte[]> ReadSummarySourceAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces a document's previous request with a new reservation.
    /// </summary>
    void ReserveSummary(Guid workspaceId, string shortKey, DocumentId id, IndexSummaryReservation reservation);

    /// <summary>
    /// Reads the current status of a summary request.
    /// </summary>
    /// <param name="requestId">The identity of the reservation.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Whether the reservation completed, with the current document metadata.</returns>
    Task<IndexSummaryStatus> SummaryStatusAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>
    /// Completes a request atomically or returns its previously committed summary.
    /// </summary>
    IndexDocumentSummary CompleteSummary(Guid requestId, IndexSummaryUpdate update);
}
