using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Performs bounded Git writes on destinations derived from an admitted workspace layout.
/// </summary>
public interface IRepositoryCheckoutWriter
{
    /// <summary>
    /// Clones a resolved source into a temporary directory and publishes the completed checkout.
    /// </summary>
    Task CloneAsync(WorkspaceLayout layout, string checkoutName, Uri cloneUrl, CancellationToken cancellationToken);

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
    /// Removes an admitted worktree, returning false when its uncommitted changes need approval.
    /// </summary>
    Task<bool> RemoveAsync(WorkspaceLayout layout, string checkoutName, string worktree, bool discardChanges, CancellationToken cancellationToken);
}
