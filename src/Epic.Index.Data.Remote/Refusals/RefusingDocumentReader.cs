using Epic.Index.Domain;

namespace Epic.Index.Data.Remote.Refusals;

/// <summary>
/// Stands where the local document store stands in standalone mode, for the summaries that read through it. It
/// refuses every read, so a connected installation never reads a local document for a summary.
/// </summary>
internal sealed class RefusingDocumentReader : IIndexDocumentReader
{
    public Task<byte[]> ReadDocumentAsync(Guid workspaceId, string shortKey, DocumentId id, CancellationToken cancellationToken) =>
        ConnectedMode.Refuse<byte[]>();
}
