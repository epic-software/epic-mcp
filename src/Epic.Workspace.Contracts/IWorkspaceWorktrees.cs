namespace Epic.Workspace.Contracts;

/// <summary>
/// Opens a detached review checkout in a workspace's managed worktree folder.
/// </summary>
public interface IWorkspaceWorktrees
{
    /// <summary>
    /// Creates a worktree only after Git returned the provider-verified head commit.
    /// </summary>
    /// <exception cref="WorkspaceWorktreeException">The checkout, fetch or worktree failed, or the head moved.</exception>
    Task<WorkspaceReviewWorktree> OpenReviewAsync(Guid workspaceId, Guid repositoryId, WorkspaceReviewHead head,
        CancellationToken cancellationToken);
}

/// <summary>
/// Reports whether a repository has a usable managed checkout for a review worktree.
/// </summary>
public interface IWorkspaceWorktreeEligibility
{
    /// <summary>
    /// Reads the repository's placement and whether its managed checkout is usable.
    /// </summary>
    ReviewWorktreeCheckout Resolve(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken);
}

/// <summary>Pairs the worktree admission decision with the guarded path available to Reviews.</summary>
/// <param name="Eligibility">The checkout decision for a review worktree.</param>
/// <param name="Path">The verified managed path when the checkout is ready.</param>
public sealed record ReviewWorktreeCheckout(ReviewWorktreeEligibility Eligibility, string? Path);

/// <summary>
/// Gives the checkout state that determines whether a review worktree can be opened.
/// </summary>
public enum ReviewWorktreeEligibility
{
    /// <summary>
    /// The repository or its workspace is unavailable.
    /// </summary>
    Unavailable,

    /// <summary>
    /// The repository has an external checkout and needs a managed checkout first.
    /// </summary>
    RequiresManagedCheckout,

    /// <summary>
    /// The managed checkout is missing or inaccessible.
    /// </summary>
    MissingCheckout,

    /// <summary>
    /// The repository has a usable managed checkout.
    /// </summary>
    Ready
}

/// <summary>
/// Pins a provider-verified pull request ref to its observed commit and registered checkout origin.
/// </summary>
/// <param name="Number">The positive provider pull request number used to name the worktree.</param>
/// <param name="Origin">The checkout origin under which the provider verified pull request identity.</param>
/// <param name="FetchUrl">The admitted HTTPS repository address that serves the source ref.</param>
/// <param name="RefName">The one fully qualified ref to fetch.</param>
/// <param name="Commit">The exact commit the fetched ref must name.</param>
public sealed record WorkspaceReviewHead(int Number, string Origin, Uri FetchUrl, string RefName, GitObjectId Commit);

/// <summary>
/// Identifies the new worktree for subsequent workspace reads.
/// </summary>
/// <param name="Id">The opaque identifier returned by the workspace's worktree list.</param>
public sealed record WorkspaceReviewWorktree(string Id);

/// <summary>
/// Reports a checkout or worktree failure with text safe to show to the caller.
/// </summary>
/// <param name="message">Text that is safe to show to the caller.</param>
/// <param name="innerException">
/// The failure this one explains, or null when there is none. It is kept for diagnostics and is never shown to the caller.
/// </param>
/// <param name="outcomeUnknown">Whether a native mutation may have succeeded before confirmation was lost.</param>
public sealed class WorkspaceWorktreeException(string message, Exception? innerException = null, bool outcomeUnknown = false)
    : Exception(message, innerException)
{
    /// <summary>Whether the operation may have already changed the checkout.</summary>
    public bool OutcomeUnknown { get; } = outcomeUnknown;
}
