using Epic.Index.Data.Remote.Api;

namespace Epic.Index.Data.Remote.Operations;

/// <summary>
/// Gets view tickets from the host, when the host states that it issues them.
/// </summary>
/// <param name="api">The same API that serves the storage operations.</param>
internal sealed class RemoteIndexViewAccess(IndexApi api) : IIndexViewAccess
{
    /// <inheritdoc/>
    public async ValueTask<IndexViewTicket?> IssueAsync(CancellationToken cancellationToken) =>
        await api.IssueViewTicketAsync(cancellationToken).ConfigureAwait(false);
}
