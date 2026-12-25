using System.Globalization;
using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;
using Epic.Designer.Requests;
using Epic.Requests;

namespace Epic.Designer.Data.Remote.Services;

/// <summary>
/// The Git sources that the host keeps: read by route, registered by typed request.
/// </summary>
/// <param name="host">The Designer API of the host.</param>
/// <param name="requests">Sends the typed requests.</param>
internal sealed class RemoteDesignerSourceRecords(DesignerHost host, DesignerHostRequests requests) : IDesignerSourceRecords
{
    private const string Stored = "The host registered the source";

    /// <inheritdoc />
    /// <remarks>The author is not sent: the host records the person it signed in.</remarks>
    public async Task<GitSourceDetail> RegisterAsync(Guid workspaceId, ResolvedGitSource source, string? author, CancellationToken cancellationToken)
    {
        RequestMade made = await requests.SendAsync(RegisterGitSourceRequest.TypeName, DesignerAddress.OfWorkspace(workspaceId),
            new RegisterGitSourceInput(source.Provider, source.ServiceUrl.AbsoluteUri, source.ProviderOrganization, source.NativeRepositoryId,
                source.RepositoryLocator, source.RepositoryName), cancellationToken).ConfigureAwait(false);
        Guid id = made.Effects.Select(effect => DesignerAddress.ReadSource(effect.Address)).OfType<DesignerSourceTarget>().FirstOrDefault()?.SourceId
            ?? throw DesignerReadBack.Unread(Stored);
        return (await DesignerReadBack.AfterAsync(Stored, () => ReadAsync(workspaceId, id, null, cancellationToken)).ConfigureAwait(false)).Source;
    }

    /// <inheritdoc />
    public Task<RecordedGitSources> ListAsync(Guid workspaceId, int skip, CancellationToken cancellationToken) =>
        host.ReadEvidenceAsync<RecordedGitSources>(DesignerHostPaths.Sources(workspaceId),
            skip == 0 ? [] : [new("skip", skip.ToString(CultureInfo.InvariantCulture))], cancellationToken);

    /// <inheritdoc />
    public Task<RecordedGitSource> ReadAsync(Guid workspaceId, Guid sourceId, string? refName, CancellationToken cancellationToken) =>
        host.ReadEvidenceAsync<RecordedGitSource>(DesignerHostPaths.Source(workspaceId, sourceId),
            refName is null ? [] : [new("ref", refName)], cancellationToken);
}
