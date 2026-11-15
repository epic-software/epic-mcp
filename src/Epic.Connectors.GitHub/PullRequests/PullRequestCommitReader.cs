using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Connectors.GitHub.Transport.Rest;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Uses a pinned comparison when a pull request exceeds the commits endpoint limit.
/// </summary>
internal sealed class PullRequestCommitReader
{
    private const int MaximumPullRequestCommits = 250;
    private const string Evidence = "commits";

    private readonly GitHubRestClient _rest;

    /// <summary>
    /// Shares the REST client of the connector.
    /// </summary>
    internal PullRequestCommitReader(GitHubRestClient rest)
    {
        ArgumentNullException.ThrowIfNull(rest);

        _rest = rest;
    }

    /// <summary>
    /// Requires complete, unique commit membership before Reviews receives evidence.
    /// </summary>
    internal async Task<IReadOnlyList<CommitDto>> ReadAsync(
        GitHubRepositoryAddress address,
        VerifiedPullRequest pullRequest,
        int expectedCommits,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<CommitDto> commits = expectedCommits <= MaximumPullRequestCommits
            ? await _rest.ListAsync(
                GitHubRoutes.PullRequestCommits(address, pullRequest.Number),
                GitHubRestJsonContext.Default.CommitDtoArray,
                pullRequest.RepositoryId,
                cancellationToken).ConfigureAwait(false)
            : await ReadComparisonAsync(address, pullRequest, expectedCommits, cancellationToken).ConfigureAwait(false);

        if (commits.Count != expectedCommits
            || commits.Select(commit => commit.Sha).Distinct(StringComparer.Ordinal).Count() != expectedCommits)
        {
            throw GitHubFailure.Incomplete(Evidence);
        }

        return commits;
    }

    private async Task<IReadOnlyList<CommitDto>> ReadComparisonAsync(
        GitHubRepositoryAddress address,
        VerifiedPullRequest pullRequest,
        int expectedCommits,
        CancellationToken cancellationToken)
    {
        RepositoryDto source = pullRequest.Source.Head.Repo ?? throw GitHubFailure.Incomplete(Evidence);
        GitHubRoute comparisonRoute = GitHubRoutes.Comparison(
            address, pullRequest.BaseRevision, source.Owner.Login, pullRequest.HeadRevision);
        var commits = new List<CommitDto>();
        string? mergeBase = null;

        await foreach (ComparisonDto comparison in _rest.PagesAsync(
            comparisonRoute, GitHubRestJsonContext.Default.ComparisonDto, pullRequest.RepositoryId, cancellationToken).ConfigureAwait(false))
        {
            if (comparison.TotalCommits != expectedCommits
                || string.IsNullOrWhiteSpace(comparison.MergeBaseCommit.Sha))
            {
                throw GitHubFailure.Incomplete(Evidence);
            }

            mergeBase ??= comparison.MergeBaseCommit.Sha;

            if (mergeBase != comparison.MergeBaseCommit.Sha)
            {
                throw GitHubFailure.Incomplete(Evidence);
            }

            commits.AddRange(comparison.Commits);
        }

        if (commits.LastOrDefault()?.Sha != pullRequest.HeadRevision)
        {
            throw GitHubFailure.Incomplete(Evidence);
        }

        return commits;
    }
}
