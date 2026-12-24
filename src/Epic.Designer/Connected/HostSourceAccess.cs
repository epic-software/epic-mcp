using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Opens a source of the host with the provider connection that this PC has for the same service.
/// </summary>
/// <param name="connections">The provider connections of the workspace on this PC.</param>
/// <param name="access">Checks access at the provider with the credentials of this PC.</param>
internal sealed class HostSourceAccess(IWorkspaceProviderConnections connections, HostedSourceAccess access)
{
    /// <summary>
    /// Checks at the provider that this PC may read the source.
    /// </summary>
    /// <param name="source">The source as the host recorded it.</param>
    /// <param name="cancellationToken">Cancels the provider read.</param>
    /// <returns>The source under the connection of this PC, that connection, and the repository as the provider reports it now.</returns>
    /// <exception cref="DesignerNotFoundException">This PC has no connection to the service, or may not read the repository.</exception>
    /// <exception cref="DesignerSourceException">The provider failed or returned another repository.</exception>
    internal async Task<(GitRepositorySource Source, WorkspaceProviderConnection Connection, ResolvedHostedRepository Repository)> OpenAsync(
        GitSourceDetail source, CancellationToken cancellationToken)
    {
        WorkspaceProviderConnection own = connections.List(source.WorkspaceId, cancellationToken).FirstOrDefault(connection =>
                source.ServiceUrl is { } service && ProviderService.OfRepository(connection.Provider) == source.Provider
                && ProviderService.IdentityOf(connection.Provider, connection.ServiceUrl) == ProviderService.IdentityOf(connection.Provider, service))
            ?? throw new DesignerNotFoundException(
                $"This PC has no provider connection to {source.ServiceUrl?.AbsoluteUri ?? source.Provider} in the workspace. Register it on this PC first.");
        var local = new GitRepositorySource(source.Id, source.WorkspaceId, own.Id, source.Provider, source.ProviderOrganization,
            source.NativeRepositoryId, source.RepositoryLocator, source.RepositoryName)
        {
            ServiceUrl = source.ServiceUrl?.AbsoluteUri,
            RecordedAtUtc = source.RecordedAtUtc
        };
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = await access.ResolveAsync(local, cancellationToken)
            .ConfigureAwait(false);
        return (local, connection, repository);
    }
}
