namespace Epic.Workspace.Contracts;

/// <summary>Admits repository addresses and discovers candidates for Workspace.</summary>
public interface IWorkspaceHostedRepositoryDiscovery
{
    /// <summary>
    /// Identifies the endpoint and provider locator of a supported repository HTTPS address.
    /// </summary>
    /// <exception cref="WorkspaceProviderException">The address does not name a supported HTTPS repository.</exception>
    HostedRepositoryAddress ParseAddress(Uri address);

    /// <summary>
    /// Lists repositories that the selected connection can discover without reading any checkout.
    /// </summary>
    /// <exception cref="WorkspaceProviderException">The connection cannot enumerate repositories or returned an incomplete list.</exception>
    Task<ResolvedHostedRepository[]> ListAsync(WorkspaceProviderConnection connection, CancellationToken cancellationToken);
}
