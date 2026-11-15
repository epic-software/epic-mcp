using System.Globalization;
using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Translates GitHub observations into the read contract owned by Reviews.
/// </summary>
internal sealed class GitHubPullRequestQueryService : IPullRequestQueryService
{
    // Each open pull request costs one reviews request; a few at a time stays below GitHub's concurrency limits.
    private const int MaximumConcurrentReviewReads = 4;

    private readonly GitHubApiConnection _connection;
    private readonly PullRequestLookup _lookup;
    private readonly PullRequestEvidenceReader _evidenceReader;
    private readonly TimeProvider _clock;

    /// <summary>
    /// Shares the transport, the pull request lookup and the clock with the connector's other operations.
    /// </summary>
    internal GitHubPullRequestQueryService(
        GitHubApiConnection connection,
        PullRequestLookup lookup,
        PullRequestEvidenceReader evidenceReader,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(lookup);
        ArgumentNullException.ThrowIfNull(evidenceReader);
        ArgumentNullException.ThrowIfNull(clock);

        _connection = connection;
        _lookup = lookup;
        _evidenceReader = evidenceReader;
        _clock = clock;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(
        string origin,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var address = GitHubRepositoryAddress.Require(origin);
        IReadOnlyList<PullDto> listed = await _connection.ListAsync<PullDto>(
            $"{address.ApiPath}/pulls?state=open&sort=created&direction=desc",
            cancellationToken, readRepositoryId: pull => pull.Base.Repo?.Id).ConfigureAwait(false);
        VerifiedPullRequest[] pullRequests = listed
            .OrderByDescending(pullRequest => pullRequest.CreatedAt)
            .ThenByDescending(pullRequest => pullRequest.Number)
            .Select(VerifiedPullRequest.From)
            .ToArray();

        var previews = new PullRequestPreviewDto[pullRequests.Length];
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = MaximumConcurrentReviewReads,
            CancellationToken = cancellationToken
        };

        await Parallel.ForEachAsync(Enumerable.Range(0, pullRequests.Length), options, async (index, token) =>
        {
            VerifiedPullRequest pullRequest = pullRequests[index];
            IReadOnlyList<ReviewDto> reviews = await ReadReviewsAsync(address, pullRequest, token).ConfigureAwait(false);

            previews[index] = PullRequestMapping.Preview(pullRequest, reviews, _clock.GetUtcNow());
        }).ConfigureAwait(false);

        return previews;
    }

    /// <inheritdoc />
    public async Task<PullRequestPreviewDto> GetAsync(
        string origin,
        PullRequestLocatorDto identity,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var address = GitHubRepositoryAddress.Require(origin);
        VerifiedPullRequest pullRequest = await _lookup.ReadAsync(address, identity, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ReviewDto> reviews = await ReadReviewsAsync(address, pullRequest, cancellationToken).ConfigureAwait(false);

        return PullRequestMapping.Preview(pullRequest, reviews, _clock.GetUtcNow());
    }

    /// <inheritdoc />
    public async Task<(PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence)> GetDetailsAsync(
        string origin,
        PullRequestLocatorDto identity,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var address = GitHubRepositoryAddress.Require(origin);
        VerifiedPullRequest initial = await _lookup.ReadAsync(address, identity, cancellationToken).ConfigureAwait(false);
        PullRequestEvidenceDto evidence = await _evidenceReader.ReadAsync(
            address, initial, cancellationToken).ConfigureAwait(false);
        VerifiedPullRequest current = await _lookup.ReadAsync(address, identity, cancellationToken).ConfigureAwait(false);

        ValidateUnchangedRevision(initial, current);

        return (PullRequestMapping.Snapshot(current, _clock.GetUtcNow()), evidence);
    }

    private Task<IReadOnlyList<ReviewDto>> ReadReviewsAsync(
        GitHubRepositoryAddress address,
        VerifiedPullRequest pullRequest,
        CancellationToken cancellationToken)
    {
        string path = $"{address.ApiPath}/pulls/{pullRequest.Number.ToString(CultureInfo.InvariantCulture)}/reviews";
        return _connection.ListAsync<ReviewDto>(path, cancellationToken, pullRequest.RepositoryId);
    }

    private static void ValidateUnchangedRevision(VerifiedPullRequest initial, VerifiedPullRequest current)
    {
        if (initial.HeadRevision != current.HeadRevision
            || initial.BaseRevision != current.BaseRevision
            || initial.BaseBranch != current.BaseBranch
            || initial.Source.Commits != current.Source.Commits
            || initial.Source.ChangedFiles != current.Source.ChangedFiles)
        {
            throw new PullRequestAccessException(
                "The GitHub pull request changed during retrieval. Reload its evidence.",
                PullRequestFailureKind.StaleRevision);
        }
    }
}
