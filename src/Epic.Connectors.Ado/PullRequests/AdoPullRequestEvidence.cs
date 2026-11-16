using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Everything the review screen shows about one pull request, read from one unchanged revision.
/// </summary>
/// <param name="PullRequest">The pull request itself.</param>
/// <param name="Commits">The commits of the pull request.</param>
/// <param name="Changes">The files changed between the target branch and the latest iteration.</param>
/// <param name="Threads">The numbers of conversations and comments.</param>
/// <param name="Policies">The branch policies evaluated for the pull request.</param>
internal sealed record AdoPullRequestEvidence(
    AdoPullRequest PullRequest,
    IReadOnlyList<PullRequestCommitDto> Commits,
    IReadOnlyList<AdoFileChange> Changes,
    AdoThreadCounts Threads,
    AdoPolicyEvidence Policies);
