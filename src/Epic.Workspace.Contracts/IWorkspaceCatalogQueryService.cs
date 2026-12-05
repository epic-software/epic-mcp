namespace Epic.Workspace.Contracts;

/// <summary>
/// Lets consumers resolve catalog facts without loading Workspace operations or aggregates.
/// </summary>
/// <remarks>
/// These synchronous queries do not contact Git providers. Results describe retained catalog state.
/// Cancellation applies to the current query; a caller needing several reads from one state must use
/// an adapter that binds them to a shared database transaction.
/// </remarks>
public interface IWorkspaceCatalogQueryService : IWorkspaceRepositoryAssignments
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
    /// <exception cref="WorkspaceStorageException">The workspace could not be read.</exception>
    WorkspaceSummary? FindWorkspace(Guid workspaceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Separates an unknown repository from a retained registration with unresolved hosted remotes.
    /// </summary>
    /// <param name="repositoryId">The catalog repository identity.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The registration and hosted remote inventory, or null when the repository is unknown.</returns>
    /// <exception cref="WorkspaceStorageException">The repository registration could not be read from storage.</exception>
    /// <exception cref="InvalidDataException">The retained repository registration contains invalid data.</exception>
    RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads hosted metadata after the caller has admitted a checkout through its configured assignment reader.
    /// </summary>
    RepositoryRegistration? FindAssignedRepository(RepositoryCheckout checkout, CancellationToken cancellationToken = default) =>
        Access.Allows(checkout.WorkspaceId) ? FindRepository(checkout.RepositoryId, cancellationToken) : null;
}
