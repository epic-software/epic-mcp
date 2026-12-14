using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>Performs bounded Git worktree writes on admitted workspace destinations.</summary>
public interface IRepositoryCheckoutWriter
{
    /// <summary>
    /// Checks out an existing local branch or creates a new one at a locally available starting revision.
    /// </summary>
    Task<string> AddBranchAsync(WorkspaceLayout layout, string checkoutName, string branch, string? newBranchFrom,
        CancellationToken cancellationToken);

    /// <summary>
    /// Creates a detached worktree only when the fetched ref resolves to the reported pull request head.
    /// </summary>
    Task<string> AddReviewAsync(WorkspaceLayout layout, string checkoutName, WorkspaceReviewHead head, CancellationToken cancellationToken);

    /// <summary>
    /// Removes an admitted worktree after rechecking the approved state at dispatch, when supplied.
    /// </summary>
    Task<bool> RemoveAsync(WorkspaceLayout layout, string checkoutName, string worktree, bool discardChanges, CancellationToken cancellationToken,
        string? directoryIdentity = null, Func<Task<bool>>? stillApproved = null);

    /// <summary>
    /// Reads the Git metadata that would be discarded when a missing registration is removed.
    /// </summary>
    Task<CheckoutDeletionInspection> InspectMissingAsync(WorkspaceLayout layout, string checkoutName, RepositoryWorktreeLocation location,
        CancellationToken cancellationToken);

    /// <summary>
    /// Forgets the selected registration only if the staged metadata matches the approved fingerprint.
    /// </summary>
    Task<MissingWorktreeRemovalStatus> ForgetMissingAsync(WorkspaceLayout layout, string checkoutName, RepositoryWorktreeLocation location,
        string fingerprint, CancellationToken cancellationToken);
}

/// <summary>
/// Distinguishes a changed snapshot from a committed removal and its pending cleanup.
/// </summary>
public enum MissingWorktreeRemovalStatus
{
    /// <summary>The Git metadata changed and the registration was restored.</summary>
    Changed,

    /// <summary>The registration and its staged Git metadata were removed.</summary>
    Removed,

    /// <summary>The registration was removed and its staged metadata awaits cleanup.</summary>
    CleanupPending
}
