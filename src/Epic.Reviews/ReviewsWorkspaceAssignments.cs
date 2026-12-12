using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Keeps composed Reviews operations within the host's workspace policy even with a separate assignment reader.
/// </summary>
/// <param name="access">Supplies the current host workspace policy.</param>
/// <param name="assignments">Reads workspace assignments once the host permits the workspace.</param>
public sealed class ReviewsWorkspaceAssignments(Func<WorkspaceAccess> access, IWorkspaceRepositoryAssignments assignments)
    : IWorkspaceRepositoryAssignments
{
    /// <summary>
    /// Uses the catalog's workspace policy and its default assignments unless a separate reader is supplied.
    /// </summary>
    /// <param name="catalog">Publishes the host policy and fallback repository assignments.</param>
    /// <param name="assignments">Optional reader for permitted workspaces.</param>
    public ReviewsWorkspaceAssignments(IWorkspaceCatalogQueryService catalog, IWorkspaceRepositoryAssignments? assignments = null)
        : this(() => catalog.Access, assignments ?? catalog)
    {
        UsesCatalogAssignments = assignments is null || ReferenceEquals(assignments, catalog);
    }

    /// <summary>
    /// Indicates when the default assignment can be verified directly under a catalog writer.
    /// </summary>
    public bool UsesCatalogAssignments { get; }

    /// <inheritdoc />
    public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return access().Allows(workspaceId) ? assignments.ListRepositories(workspaceId, organizationId, cancellationToken) : [];
    }
}
