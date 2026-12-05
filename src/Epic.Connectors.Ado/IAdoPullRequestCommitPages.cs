using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Ado;

/// <summary>
/// Provides the commit paging capability of an admitted Azure DevOps pull request connection.
/// </summary>
public interface IAdoPullRequestCommitPages
{
    /// <summary>
    /// Reads a page using only the commit evidence a review displays.
    /// </summary>
    Task<AdoPullRequestCommitPage> ReadCommitPageAsync(string project, string repository, int pullRequest,
        string? continuationToken, CancellationToken cancellationToken);
}

/// <summary>
/// Keeps the provider continuation separate from the projected commit evidence.
/// </summary>
public sealed record AdoPullRequestCommitPage(IReadOnlyList<PullRequestCommitDto>? Commits, string? ContinuationToken);
