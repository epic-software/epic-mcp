using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.RowMappers;
using Epic.Workspace.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;

namespace Epic.Workspace.Data.Sql.Stores;

/// <summary>
/// Looks up repositories, their hosted remotes and the workspaces they are checked out in.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
internal sealed class RepositoryStore(WorkspaceDbContext db)
{
    /// <summary>
    /// Reads just the published fields of the hosted remotes in ordinal order.
    /// </summary>
    internal RepositoryRegistration? FindWithHostedRemotes(Guid repositoryId, CancellationToken cancellationToken)
    {
        var query = db.Repositories.Where(row => row.RepositoryId == repositoryId)
            .SelectMany(row => row.Remotes)
            .Where(remote => remote.ConnectionId != null)
            .OrderBy(remote => remote.Ordinal)
            .Select(remote => new { remote.ConnectionId, remote.RepositoryLocator, remote.ProviderIdentity });
        HostedRepository[] remotes = CancellableRows.Read(query, cancellationToken)
            .Select(remote => CatalogRowMapper.ToHosted(remote.ConnectionId, remote.RepositoryLocator, remote.ProviderIdentity))
            .ToArray();

        if (remotes.Length == 0 && !db.Repositories.Any(row => row.RepositoryId == repositoryId))
        {
            return null;
        }

        return new RepositoryRegistration(repositoryId, remotes);
    }

    /// <summary>
    /// Tells whether a repository is checked out in one of the given workspaces.
    /// </summary>
    /// <param name="repositoryId">The repository identity.</param>
    /// <param name="workspaces">The workspaces to look in.</param>
    /// <returns>True when one of the workspaces has a checkout of the repository.</returns>
    internal bool IsCheckedOutIn(Guid repositoryId, Guid[] workspaces) =>
        db.WorkspaceRepositories.Any(row => row.RepositoryId == repositoryId && workspaces.Contains(row.WorkspaceId));

    /// <summary>
    /// Reads catalog checkout fields in name and repository identity order.
    /// </summary>
    internal RepositoryCheckout[] ListCheckouts(Guid workspaceId, Guid? organizationId, CancellationToken cancellationToken)
    {
        IQueryable<WorkspaceRepositoryRow> checkouts = db.WorkspaceRepositories.Where(row => row.WorkspaceId == workspaceId);
        if (organizationId is { } organization)
        {
            checkouts = checkouts.Where(row => row.OrganizationId == organization);
        }

        var query = checkouts.OrderBy(row => row.CheckoutName).ThenBy(row => row.RepositoryId)
            .Select(row => new
            {
                row.WorkspaceId,
                WorkspaceName = row.Workspace!.Name,
                row.RepositoryId,
                row.CheckoutName,
                row.Repository!.ShortName,
                row.CheckoutPath,
                WorkspaceFolder = row.Workspace!.Folder
            });
        return CancellableRows.Read(query, cancellationToken)
            .Select(row => new RepositoryCheckout(row.WorkspaceId, row.WorkspaceName, row.RepositoryId, row.CheckoutName,
                row.ShortName, PublishedCheckoutPath.From(row.CheckoutPath, row.WorkspaceFolder, row.CheckoutName)))
            .ToArray();
    }

    /// <summary>
    /// Finds the checkout of one repository in one workspace of one organization, with the values its path is published from.
    /// </summary>
    /// <param name="organizationId">The organization that must own the workspace.</param>
    /// <param name="workspaceId">The workspace the repository must be checked out in.</param>
    /// <param name="repositoryId">The repository identity.</param>
    /// <returns>The stored path, workspace folder and checkout name, or null when there is no such checkout.</returns>
    /// <remarks>Nothing is judged here. Publish the path through <see cref="RowMappers.PublishedCheckoutPath"/>.</remarks>
    internal StoredCheckout? FindCheckout(Guid organizationId, Guid workspaceId, Guid repositoryId) => db.WorkspaceRepositories
        .Where(row => row.RepositoryId == repositoryId
            && row.Workspace!.WorkspaceId == workspaceId
            && row.Workspace.OrganizationId == organizationId)
        .Select(row => new StoredCheckout(row.CheckoutPath, row.Workspace!.Folder, row.CheckoutName))
        .SingleOrDefault();
}
