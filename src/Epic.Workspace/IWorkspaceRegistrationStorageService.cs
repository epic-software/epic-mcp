using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Keeps workspace setup independent of the catalog's storage provider.
/// </summary>
public interface IWorkspaceRegistrationStorageService
{
    /// <summary>
    /// Tells setup whether the host permits a fresh workspace identity.
    /// </summary>
    bool CanCreateWorkspace { get; }

    /// <summary>
    /// Identifies the workspaces and review destinations available in this installation.
    /// </summary>
    /// <param name="organizationId">The installation organization.</param>
    /// <param name="cancellationToken">Cancels enumeration of the registrations.</param>
    /// <exception cref="WorkspaceStorageException">The workspace catalog cannot be read.</exception>
    RegisteredWorkspace[] List(Guid organizationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Commits the aggregate and checkout paths together and reconciles an identical retry.
    /// </summary>
    /// <returns>True for a new commit or identical retained request; false when the workspace identity belongs to a different request.</returns>
    /// <remarks>
    /// Checkout keys must match assigned repository identities. Persist workspace, repositories, paths
    /// atomically. Reconcile a replay against retained registration data rather than newly generated candidate IDs.
    /// </remarks>
    bool TryRegister(Epic.Workspace.Domain.Workspace workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts, CancellationToken cancellationToken);
}

/// <summary>
/// Lets local Git reads resolve a checkout without depending on setup or registration.
/// </summary>
public interface IWorkspaceCheckoutLookup
{
    /// <summary>
    /// Resolves a checkout only when it belongs to the workspace and installation.
    /// </summary>
    /// <returns>The retained absolute checkout path, or null when membership or a path is absent.</returns>
    string? CheckoutPath(Guid organizationId, Guid workspaceId, Guid repositoryId);
}
