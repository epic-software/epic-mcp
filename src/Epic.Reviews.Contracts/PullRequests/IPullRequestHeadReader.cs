using Epic.Workspace.Contracts;

namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Verifies the source to fetch for the selected pull request without gathering review evidence.
/// </summary>
public interface IPullRequestHeadReader
{
    /// <summary>
    /// Resolves the selected pull request at the checkout origin to one fetch ref and its observed head.
    /// </summary>
    /// <exception cref="PullRequestAccessException">The provider selection, identity, authorization or response cannot be verified.</exception>
    Task<WorkspaceReviewHead> ReadHeadAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken);
}
