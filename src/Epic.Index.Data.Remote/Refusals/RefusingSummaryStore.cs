using Epic.Index.Domain;

namespace Epic.Index.Data.Remote.Refusals;

/// <summary>
/// Refuses every summary operation in connected mode.
/// </summary>
internal sealed class RefusingSummaryStore : IIndexSummaryStore
{
    public Task<byte[]> ReadSummarySourceAsync(Guid requestId, CancellationToken cancellationToken) => ConnectedMode.Refuse<byte[]>();

    public void ReserveSummary(Guid workspaceId, string shortKey, DocumentId id, IndexSummaryReservation reservation) =>
        throw ConnectedMode.Refusal();

    public Task<IndexSummaryStatus> SummaryStatusAsync(Guid requestId, CancellationToken cancellationToken) =>
        ConnectedMode.Refuse<IndexSummaryStatus>();

    public IndexDocumentSummary CompleteSummary(Guid requestId, IndexSummaryUpdate update) => throw ConnectedMode.Refusal();
}
