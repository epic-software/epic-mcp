using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Resolves a pull request through its registered checkout before asking Workspace to create its worktree.
/// </summary>
public sealed class PullRequestWorktrees(IWorkspaceWorktreeEligibility checkouts, IGitOriginQueryService origins,
    IPullRequestHeadReader heads, IWorkspaceWorktrees worktrees)
{
    /// <summary>
    /// Opens a detached worktree at the provider-reported head for an authorized repository assignment.
    /// </summary>
    /// <exception cref="PullRequestAccessException">The checkout, pull request or provider could not be verified.</exception>
    /// <exception cref="WorkspaceWorktreeException">The managed worktree could not be created at the observed head.</exception>
    public async Task<WorkspaceReviewWorktree> OpenAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReviewWorktreeCheckout checkout = checkouts.Resolve(workspaceId, repositoryId, cancellationToken);
        if (checkout is not { Eligibility: ReviewWorktreeEligibility.Ready, Path: { } path })
        {
            string reason = checkout.Eligibility switch
            {
                ReviewWorktreeEligibility.RequiresManagedCheckout => "Adopt a matching managed checkout in Repositories to open a worktree.",
                ReviewWorktreeEligibility.MissingCheckout => "Restore the managed checkout in Repositories to open a worktree.",
                _ => "The repository is not registered in this workspace."
            };
            throw new PullRequestAccessException(reason, PullRequestFailureKind.Validation);
        }

        string origin = await origins.GetOriginAsync(path, cancellationToken);
        WorkspaceReviewHead head = await heads.ReadHeadAsync(origin, identity, cancellationToken);
        return await worktrees.OpenReviewAsync(workspaceId, repositoryId, head, cancellationToken);
    }
}
