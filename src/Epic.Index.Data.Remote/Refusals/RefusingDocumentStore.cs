using Epic.Index.Domain;

namespace Epic.Index.Data.Remote.Refusals;

/// <summary>
/// Stands where the local document store stands in standalone mode, for the summaries that read through it. It
/// refuses every call, so a connected installation never reads or writes a local document.
/// </summary>
internal sealed class RefusingDocumentStore : IIndexDocumentStore
{
    public UploadStoreResult<UploadResult> Upload(AdmittedUpload upload, CancellationToken cancellationToken) => throw ConnectedMode.Refusal();

    public Task<byte[]> ReadDocumentAsync(Guid workspaceId, string shortKey, DocumentId id, CancellationToken cancellationToken) =>
        ConnectedMode.Refuse<byte[]>();

    public AdmitDocumentResult AdmitDocument(AdmittedCopy admitted, CancellationToken cancellationToken) => throw ConnectedMode.Refusal();
}
