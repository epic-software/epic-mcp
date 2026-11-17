using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.StoredFormats;

namespace Epic.Workspace.Data.Sql.RowMappers;

/// <summary>
/// Maps loaded rows to the catalog facts that other modules read.
/// </summary>
/// <remarks>The functions are pure and safe from any thread.</remarks>
internal static class CatalogRowMapper
{
    /// <summary>
    /// Maps a workspace row to its catalog summary.
    /// </summary>
    /// <param name="row">The workspace row.</param>
    /// <returns>The summary.</returns>
    internal static WorkspaceSummary ToSummary(WorkspaceRow row) => new(row.WorkspaceId, row.OrganizationId, row.Code, row.Name);

    /// <summary>
    /// Maps a checkout row to the checkout that consumers run Git in.
    /// </summary>
    /// <param name="row">The checkout row, loaded with its workspace and its repository.</param>
    /// <returns>The checkout. Its path is null when none is stored or the stored path is not local.</returns>
    /// <exception cref="InvalidOperationException">The workspace or the repository was not loaded.</exception>
    internal static RepositoryCheckout ToCheckout(WorkspaceRepositoryRow row)
    {
        WorkspaceRow workspace = LoadedNavigation.Require(row.Workspace, nameof(row.Workspace));
        RepositoryRow repository = LoadedNavigation.Require(row.Repository, nameof(row.Repository));
        return new(workspace.WorkspaceId, workspace.Name, repository.RepositoryId, row.CheckoutName, repository.ShortName,
            PublishedCheckoutPath.From(row.CheckoutPath));
    }

    /// <summary>
    /// Maps a repository row to its registration with the hosted remotes.
    /// </summary>
    /// <param name="row">The repository row, loaded with its hosted remotes in ordinal order.</param>
    /// <returns>The registration. A remote without a stored provider identity has a null identity.</returns>
    /// <exception cref="InvalidDataException">A loaded remote is not hosted, or its provider identity document is invalid.</exception>
    internal static RepositoryRegistration ToRegistration(RepositoryRow row) =>
        new(row.RepositoryId, row.Remotes.Select(ToHosted).ToArray());

    private static HostedRepository ToHosted(RepositoryRemoteRow remote) =>
        remote is { ConnectionId: { } connection, RepositoryLocator: { } locator }
            ? new(connection, locator, StoredProviderIdentity.Read(remote.ProviderIdentity))
            : throw new InvalidDataException("A stored repository remote names a provider endpoint without a locator.");
}
