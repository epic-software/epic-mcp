using Epic.Index;
using Epic.Index.Domain;

namespace Epic.ContractTests.Pairing;

/// <summary>
/// Stands in for the stores of the summaries of an <see cref="InMemoryPlace"/>.
/// </summary>
/// <remarks>
/// The operations over a place carry summaries, and the pairing never asks for one. A call fails the test.
/// </remarks>
internal sealed class UncalledSummaries : IIndexSummaryStore, IIndexDocumentStore
{
    /// <inheritdoc/>
    public Task<byte[]> ReadSummarySourceAsync(Guid requestId, CancellationToken cancellationToken) => throw NotCalled();

    /// <inheritdoc/>
    public void ReserveSummary(Guid workspaceId, string shortKey, DocumentId id, IndexSummaryReservation reservation) => throw NotCalled();

    /// <inheritdoc/>
    public Task<IndexSummaryStatus> SummaryStatusAsync(Guid requestId, CancellationToken cancellationToken) => throw NotCalled();

    /// <inheritdoc/>
    public IndexDocumentSummary CompleteSummary(Guid requestId, IndexSummaryUpdate update) => throw NotCalled();

    /// <inheritdoc/>
    public UploadStoreResult<UploadResult> Upload(AdmittedUpload upload, CancellationToken cancellationToken) => throw NotCalled();

    /// <inheritdoc/>
    public Task<byte[]> ReadDocumentAsync(Guid workspaceId, string shortKey, DocumentId id, CancellationToken cancellationToken) =>
        throw NotCalled();

    /// <inheritdoc/>
    public AdmitDocumentResult AdmitDocument(AdmittedCopy admitted, CancellationToken cancellationToken) => throw NotCalled();

    private static NotSupportedException NotCalled() => new("The pairing has no use for summaries.");
}
