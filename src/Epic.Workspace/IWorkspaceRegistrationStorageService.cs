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
    RegisteredWorkspace[] List(Guid organizationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Issues a draft that another host can reconcile until it expires.
    /// </summary>
    Guid CreateSetupDraft(TimeSpan lifetime, CancellationToken cancellationToken);

    /// <summary>
    /// Checks for a matching replay or consumes an unexpired draft with its registration in one write.
    /// </summary>
    WorkspaceSetupRegistrationOutcome RegisterSetup(Epic.Workspace.Domain.Workspace workspace,
        IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts, bool foldersAvailable, CancellationToken cancellationToken);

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
/// Reports the result of the serialized setup admission.
/// </summary>
public enum WorkspaceSetupRegistrationOutcome
{
    /// <summary>
    /// The registration committed or exactly matched the retained workspace.
    /// </summary>
    Saved,
    /// <summary>
    /// No workspace exists and the draft no longer permits registration.
    /// </summary>
    DraftUnavailable,
    /// <summary>
    /// An existing workspace retains a different request for this identity.
    /// </summary>
    DifferentRegistration,
    /// <summary>
    /// The draft still exists, but the caller could not verify the checkout folders for a new registration.
    /// </summary>
    FoldersUnavailable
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
