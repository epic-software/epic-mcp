using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Workspace.Contracts;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Asks the Workspace catalog for repository scopes in the form review rows store.
/// </summary>
/// <remarks>
/// The Reviews tables that carry a repository name it as stored text, so every scope filter starts
/// with one of these calls. The catalog is owned by another module; these extensions only shape what
/// it returns.
/// </remarks>
internal static class WorkspaceCatalogExtensions
{
    /// <summary>
    /// Lists the repositories of one workspace.
    /// </summary>
    /// <param name="catalog">The Workspace catalog.</param>
    /// <param name="workspaceId">The workspace the caller selected.</param>
    /// <param name="cancellationToken">Cancels the catalog query.</param>
    /// <returns>The stored identities of the repositories assigned to the workspace. Empty for an unknown workspace.</returns>
    internal static string[] ListStoredRepositoryIds(this IWorkspaceRepositoryAssignments catalog, Guid workspaceId, CancellationToken cancellationToken) =>
        catalog.ListStoredRepositoryIds(workspaceId, organizationId: null, cancellationToken);

    /// <summary>
    /// Lists the repositories of one workspace that belong to one organization.
    /// </summary>
    /// <param name="catalog">The Workspace catalog.</param>
    /// <param name="workspaceId">The workspace the caller selected.</param>
    /// <param name="organizationId">The organization filter, or null for every organization.</param>
    /// <param name="cancellationToken">Cancels the catalog query.</param>
    /// <returns>The stored identities of the matching repositories. Empty for an unknown workspace.</returns>
    internal static string[] ListStoredRepositoryIds(
        this IWorkspaceRepositoryAssignments catalog,
        Guid workspaceId,
        Guid? organizationId,
        CancellationToken cancellationToken) =>
        catalog.ListRepositories(workspaceId, organizationId, cancellationToken)
            .Select(checkout => StoredRepositoryId.Write(checkout.RepositoryId))
            .ToArray();

    /// <summary>
    /// Resolves the repositories a host limited to selected workspaces may use.
    /// </summary>
    /// <param name="catalog">The Workspace catalog, which publishes the workspace limit of this host.</param>
    /// <param name="assignments">Resolves the repositories in each permitted workspace.</param>
    /// <param name="cancellationToken">Cancels the catalog queries.</param>
    /// <returns>The stored identities of the repositories in the permitted workspaces, or null when the host is not limited.</returns>
    /// <remarks>
    /// Reads that carry no workspace use this as their scope. An unlimited host keeps reading every retained
    /// row, including rows registered before admission required a catalog registration.
    /// </remarks>
    internal static string[]? ListHostRepositoryIds(this IWorkspaceCatalogQueryService catalog, IWorkspaceRepositoryAssignments assignments, CancellationToken cancellationToken) =>
        catalog.Access.Workspaces?
            .SelectMany(workspace => assignments.ListRepositories(workspace, cancellationToken: cancellationToken))
            .Select(repository => StoredRepositoryId.Write(repository.RepositoryId))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
}
