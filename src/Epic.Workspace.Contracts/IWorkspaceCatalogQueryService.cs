namespace Epic.Workspace.Contracts;

/// <summary>
/// Lets consumers resolve catalog facts without loading Workspace operations or aggregates.
/// </summary>
/// <remarks>
/// These synchronous queries do not contact Git providers. Results describe retained catalog state.
/// Cancellation applies to the current query; a caller needing several reads from one state must use
/// an adapter that binds them to a shared database transaction.
/// </remarks>
public interface IWorkspaceCatalogQueryService
{
    /// <summary>
    /// Publishes the operator's workspace limit to consumers that own reads the catalog cannot filter.
    /// </summary>
    /// <value>The policy every member of this catalog applies. The default permits every workspace.</value>
    /// <remarks>
    /// Members of this interface already hide workspaces outside the policy. A consumer whose own
    /// tables are not keyed through a catalog call must apply the same policy to them.
    /// </remarks>
    WorkspaceAccess Access => WorkspaceAccess.Unrestricted;

    /// <summary>
    /// Includes empty workspaces so repository membership cannot hide an Index destination.
    /// </summary>
    /// <param name="organizationId">An organization filter, or null for every organization.</param>
    /// <param name="cancellationToken">Cancels the query before or during enumeration.</param>
    /// <returns>The matching workspaces, including those without repository assignments.</returns>
    /// <exception cref="WorkspaceStorageException">The workspace list could not be read.</exception>
    IReadOnlyList<WorkspaceSummary> ListWorkspaces(Guid? organizationId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves a destination without exposing its mutable workspace aggregate.
    /// </summary>
    /// <param name="workspaceId">The retained workspace identity.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The workspace, or null when its identity is unknown.</returns>
    WorkspaceSummary? FindWorkspace(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Includes only assignments whose workspace and repository agree on organization ownership.
    /// </summary>
    /// <param name="workspaceId">The workspace whose repository assignments are requested.</param>
    /// <param name="organizationId">An optional organization filter; null still requires matching workspace and repository ownership.</param>
    /// <param name="cancellationToken">Cancels the query before or during enumeration.</param>
    /// <returns>The assigned repository identities and optional checkout paths. Empty means no matching assignments.</returns>
    IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Separates an unknown repository from a retained registration with unresolved hosted remotes.
    /// </summary>
    /// <param name="repositoryId">The catalog repository identity.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The registration and hosted remote inventory, or null when the repository is unknown.</returns>
    RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default);
}
