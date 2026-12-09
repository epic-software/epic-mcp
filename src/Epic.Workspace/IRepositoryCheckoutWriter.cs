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
    /// Removes the selected stale registration from the managed checkout after approval. Returns a warning if metadata cleanup fails.
    /// </summary>
    Task<string?> ForgetMissingAsync(WorkspaceLayout layout, string checkoutName, string worktreeId,
        Func<CheckoutDeletionInspection, bool> approve, CancellationToken cancellationToken);
}
