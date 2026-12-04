namespace Epic.Workspace.Contracts;

/// <summary>
/// Resolves repository assignments without requiring callers to query workspace or provider metadata.
/// </summary>
public interface IWorkspaceRepositoryAssignments
{
    /// <summary>
    /// Includes only visible assignments whose workspace and repository agree on organization ownership.
    /// </summary>
    /// <param name="workspaceId">The workspace whose repository assignments are requested.</param>
    /// <param name="organizationId">An optional organization filter. Ownership must match even when null.</param>
    /// <param name="cancellationToken">Cancels the query before or during enumeration.</param>
    /// <returns>The assigned repositories and optional checkout paths. Empty means no visible assignments.</returns>
    /// <exception cref="WorkspaceStorageException">The assignments could not be read.</exception>
    IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null, CancellationToken cancellationToken = default);
}
