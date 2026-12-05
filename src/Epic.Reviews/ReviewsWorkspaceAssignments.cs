using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Keeps composed Reviews operations within the host's workspace policy even with a separate assignment reader.
/// </summary>
public sealed class ReviewsWorkspaceAssignments(IWorkspaceCatalogQueryService catalog, IWorkspaceRepositoryAssignments assignments)
    : IWorkspaceRepositoryAssignments
{
    /// <inheritdoc />
    public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return catalog.Access.Allows(workspaceId) ? assignments.ListRepositories(workspaceId, organizationId, cancellationToken) : [];
    }
}
