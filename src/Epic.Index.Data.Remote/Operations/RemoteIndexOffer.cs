using Epic.Index.Data.Remote.Api;

namespace Epic.Index.Data.Remote.Operations;

/// <summary>
/// Checks the host contract before a caller spends its budget or creates anything for a document that will not fit.
/// </summary>
/// <param name="api">The same API that serves the storage operations.</param>
internal sealed class RemoteIndexOffer(IndexApi api) : IIndexOffer
{
    /// <inheritdoc/>
    public Task RequireAsync(string operation, CancellationToken cancellationToken) => api.RequireAsync(operation, cancellationToken);

    /// <inheritdoc/>
    public Task<bool> HasRoomForAsync(AdmitDocumentCommand document, long size, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        return api.HasRoomForAsync(AdmitDocumentBody.Of(document), size, cancellationToken);
    }
}
