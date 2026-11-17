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
    /// Finds one repository with its hosted remotes.
    /// </summary>
    /// <param name="repositoryId">The repository identity.</param>
    /// <returns>
    /// The row with the remotes that name a provider endpoint, in ordinal order, or null when no repository
    /// has this identity. A repository without hosted remotes is found with an empty list.
    /// </returns>
    internal RepositoryRow? FindWithHostedRemotes(Guid repositoryId) => db.Repositories
        .Include(row => row.Remotes.Where(remote => remote.ConnectionId != null).OrderBy(remote => remote.Ordinal))
        .SingleOrDefault(row => row.RepositoryId == repositoryId);

    /// <summary>
    /// Tells whether a repository is checked out in one of the given workspaces.
    /// </summary>
    /// <param name="repositoryId">The repository identity.</param>
    /// <param name="workspaces">The workspaces to look in.</param>
    /// <returns>True when one of the workspaces has a checkout of the repository.</returns>
    internal bool IsCheckedOutIn(Guid repositoryId, Guid[] workspaces) =>
        db.WorkspaceRepositories.Any(row => row.RepositoryId == repositoryId && workspaces.Contains(row.WorkspaceId));

    /// <summary>
    /// Lists the checkouts of one workspace by name, each with its workspace and its repository.
    /// </summary>
    /// <param name="workspaceId">The workspace whose checkouts are listed.</param>
    /// <param name="organizationId">The organization the workspace must belong to, or null for any organization.</param>
    /// <returns>The checkouts in name order, then repository identity order. Empty for an unknown workspace.</returns>
    internal WorkspaceRepositoryRow[] ListCheckouts(Guid workspaceId, Guid? organizationId)
    {
        IQueryable<WorkspaceRepositoryRow> checkouts = db.WorkspaceRepositories
            .Include(row => row.Workspace)
            .Include(row => row.Repository)
            .Where(row => row.WorkspaceId == workspaceId);
        if (organizationId is { } organization)
        {
            checkouts = checkouts.Where(row => row.OrganizationId == organization);
        }

        return checkouts.OrderBy(row => row.CheckoutName).ThenBy(row => row.RepositoryId).ToArray();
    }

    /// <summary>
    /// Finds the stored path of the checkout of one repository in one workspace of one organization.
    /// </summary>
    /// <param name="organizationId">The organization that must own the workspace.</param>
    /// <param name="workspaceId">The workspace the repository must be checked out in.</param>
    /// <param name="repositoryId">The repository identity.</param>
    /// <returns>The path as stored, or null when there is no such checkout or it has no path.</returns>
    /// <remarks>The path is not judged here. Publish it through <see cref="RowMappers.PublishedCheckoutPath"/>.</remarks>
    internal string? FindCheckoutPath(Guid organizationId, Guid workspaceId, Guid repositoryId) => db.WorkspaceRepositories
        .Where(row => row.RepositoryId == repositoryId
            && row.Workspace!.WorkspaceId == workspaceId
            && row.Workspace.OrganizationId == organizationId)
        .Select(row => row.CheckoutPath)
        .SingleOrDefault();
}
