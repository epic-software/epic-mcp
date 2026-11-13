using System.Globalization;
using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Uses a pinned comparison when a pull request exceeds the commits endpoint limit.
/// </summary>
internal sealed class PullRequestCommitReader(GitHubApiConnection connection)
{
    private const int MaximumPullRequestCommits = 250;
    private const int MaximumComparisonPages = 10000;

    /// <summary>
    /// Requires complete, unique commit membership before Reviews receives evidence.
    /// </summary>
    internal async Task<IReadOnlyList<CommitDto>> ReadAsync(
        GitHubRepositoryAddress address,
        PullDto pullRequest,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<CommitDto> commits;

        if (pullRequest.Commits <= MaximumPullRequestCommits)
        {
            string path = $"{address.ApiPath}/pulls/{pullRequest.Number.ToString(CultureInfo.InvariantCulture)}/commits";
            commits = await connection.ListAsync<CommitDto>(path, cancellationToken, pullRequest.Base.Repo!.Id).ConfigureAwait(false);
        }
        else
        {
            commits = await ReadComparisonAsync(address, pullRequest, cancellationToken).ConfigureAwait(false);
        }

        if (commits.Count != pullRequest.Commits
            || commits.Select(commit => commit.Sha).Distinct(StringComparer.Ordinal).Count() != pullRequest.Commits)
        {
            throw CreateIncompleteException();
        }

        return commits;
    }

    private async Task<IReadOnlyList<CommitDto>> ReadComparisonAsync(
        GitHubRepositoryAddress address,
        PullDto pullRequest,
        CancellationToken cancellationToken)
    {
        RepositoryDto source = pullRequest.Head.Repo ?? throw CreateIncompleteException();
        string baseRevision = Uri.EscapeDataString(pullRequest.Base.Sha);
        string headRevision = Uri.EscapeDataString($"{source.Owner.Login}:{pullRequest.Head.Sha}");
        string? path = $"{address.ApiPath}/compare/{baseRevision}...{headRevision}?per_page=100&page=1";
        var commits = new List<CommitDto>();
        var visitedPages = new HashSet<string>(StringComparer.Ordinal);
        string? mergeBase = null;

        while (path is not null)
        {
            if (!visitedPages.Add(path) || visitedPages.Count > MaximumComparisonPages)
            {
                throw CreateIncompleteException();
            }

            (ComparisonDto comparison, string? nextPage) = await connection.GetPageAsync<ComparisonDto>(
                path, cancellationToken, pullRequest.Base.Repo!.Id).ConfigureAwait(false);

            if (comparison.TotalCommits != pullRequest.Commits
                || string.IsNullOrWhiteSpace(comparison.MergeBaseCommit.Sha))
            {
                throw CreateIncompleteException();
            }

            mergeBase ??= comparison.MergeBaseCommit.Sha;

            if (mergeBase != comparison.MergeBaseCommit.Sha)
            {
                throw CreateIncompleteException();
            }

            commits.AddRange(comparison.Commits);
            path = nextPage;
        }

        if (commits.LastOrDefault()?.Sha != pullRequest.Head.Sha)
        {
            throw CreateIncompleteException();
        }

        return commits;
    }

    private static PullRequestAccessException CreateIncompleteException() => new(
        "GitHub returned incomplete commits. The PR may exceed API limits or have changed.",
        PullRequestFailureKind.IncompleteDetail);
}
