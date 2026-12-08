using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Performs bounded Git writes on destinations derived from an admitted workspace layout.
/// </summary>
public interface IRepositoryCheckoutWriter
{
    /// <summary>
    /// Clones a resolved source into the staging folder of its operation and publishes the completed checkout.
    /// </summary>
    /// <param name="layout">The workspace folder that receives the clone.</param>
    /// <param name="checkoutName">The name the completed clone is published under.</param>
    /// <param name="cloneUrl">The resolved HTTPS address, or a local clone source.</param>
    /// <param name="operationId">
    /// The checkout operation that owns the clone. It names the staging folder by
    /// <see cref="WorkspaceLayout.CloneStagingPath"/>, so a later operation can remove what this one left
    /// when its host stopped.
    /// </param>
    /// <param name="cancellationToken">Stops Git and removes the staging folder.</param>
    Task CloneAsync(WorkspaceLayout layout, string checkoutName, Uri cloneUrl, Guid operationId, CancellationToken cancellationToken);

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
