namespace Epic.Labs.Workspace.Contracts;

/// <summary>
/// Lets consumers resolve catalog facts without loading Workspace operations or aggregates.
/// </summary>
public interface IWorkspaceCatalog
{
    /// <summary>
    /// Includes empty workspaces so repository membership cannot hide an Index destination.
    /// </summary>
    IReadOnlyList<WorkspaceSummary> ListWorkspaces(Guid? organizationId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves a destination without exposing its mutable workspace aggregate.
    /// </summary>
    WorkspaceSummary? FindWorkspace(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Includes only assignments whose workspace and repository agree on organization ownership.
    /// </summary>
    IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Separates an unknown repository from a retained registration with unresolved hosted remotes.
    /// </summary>
    RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default);
}
