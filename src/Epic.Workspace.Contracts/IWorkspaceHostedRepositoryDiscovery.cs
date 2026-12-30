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
    /// <remarks>
    /// A disabled repository of Azure DevOps is not listed. One of GitHub is, with
    /// <see cref="ResolvedHostedRepository.IsDisabled"/> true, although a find of it fails.
    /// </remarks>
    /// <exception cref="WorkspaceProviderException">
    /// The connection cannot enumerate repositories or returned an incomplete list. On Azure DevOps an
    /// organization that does not exist or that the connection cannot see fails as
    /// <see cref="WorkspaceProviderFailure.NotFound"/>.
    /// </exception>
    Task<ResolvedHostedRepository[]> ListAsync(WorkspaceProviderConnection connection, CancellationToken cancellationToken);

    /// <summary>
    /// Lists one page of the repositories that the selected connection can discover.
    /// </summary>
    /// <param name="connection">The provider connection to list through.</param>
    /// <param name="cursor">
    /// Null for the first page, or the <see cref="HostedRepositoryPage.NextCursor"/> that this member returned
    /// for the same connection.
    /// </param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>
    /// At most 100 repositories and the cursor of the next page. The caller does not choose the size. GitHub
    /// repositories come in the order of the provider and Azure DevOps repositories in the order of their native
    /// IDs, without the disabled ones.
    /// </returns>
    /// <exception cref="WorkspaceProviderException">
    /// <see cref="WorkspaceProviderFailure.InvalidRequest"/> for a cursor this member does not write for the
    /// provider of the connection. It is refused before a credential is asked for.
    /// <see cref="WorkspaceProviderFailure.NotFound"/> on Azure DevOps when the organization does not exist or the
    /// connection cannot see it.
    /// <see cref="WorkspaceProviderFailure.Unavailable"/> when the connection may not list repositories, when the
    /// provider could not answer, and when the list cannot be continued or completed: it ends below the number of
    /// repositories GitHub announced, a full page passes that number, a page of an installation repeats a repository
    /// of its own, it is longer than the reader follows, or the kind of the credential changed since the page before.
    /// <see cref="WorkspaceProviderFailure.InvalidMetadata"/> when the answer holds no usable list.
    /// </exception>
    /// <remarks>
    /// Each call is one read of the provider and nothing is kept between calls. The list can change between two
    /// pages, so a repository can appear on two pages or be missed. A caller that needs each repository once
    /// compares the native IDs. A cursor names a position and not a connection: passed with another connection of
    /// the same provider, it reads that position in the list of the other connection. A cursor holds no state and
    /// does not expire, so after a failed page the same cursor can be sent again. When the page failed because the
    /// kind of the credential changed, only a new walk from null works.
    /// </remarks>
    Task<HostedRepositoryPage> ListPageAsync(WorkspaceProviderConnection connection, string? cursor, CancellationToken cancellationToken);
}
