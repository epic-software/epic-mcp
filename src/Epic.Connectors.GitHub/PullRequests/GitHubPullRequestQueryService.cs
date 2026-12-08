using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Connectors.GitHub.Transport.Rest;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Translates GitHub observations into the read contract owned by Reviews.
/// </summary>
internal sealed class GitHubPullRequestQueryService : IPullRequestQueryService, IPullRequestHeadReader
{
    // Each open pull request costs one reviews request; a few at a time stays below GitHub's concurrency limits.
    private const int MaximumConcurrentReviewReads = 4;

    private readonly GitHubRestClient _rest;
    private readonly PullRequestLookup _lookup;
    private readonly PullRequestEvidenceReader _evidenceReader;
    private readonly TimeProvider _clock;

    /// <summary>
    /// Shares the REST client, the pull request lookup and the clock with the connector's other operations.
    /// </summary>
    internal GitHubPullRequestQueryService(
        GitHubRestClient rest,
        PullRequestLookup lookup,
        PullRequestEvidenceReader evidenceReader,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(rest);
        ArgumentNullException.ThrowIfNull(lookup);
        ArgumentNullException.ThrowIfNull(evidenceReader);
        ArgumentNullException.ThrowIfNull(clock);

        _rest = rest;
        _lookup = lookup;
        _evidenceReader = evidenceReader;
        _clock = clock;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(
        string origin,
        CancellationToken cancellationToken) => _rest.RunAsync<IReadOnlyList<PullRequestPreviewDto>>(async () =>
    {
        cancellationToken.ThrowIfCancellationRequested();

        var address = GitHubRepositoryAddress.Require(origin);
        IReadOnlyList<PullDto> listed = await _rest.ListAsync(
            GitHubRoutes.OpenPullRequests(address),
            GitHubRestJsonContext.Default.PullDtoArray,
            pullRequest => pullRequest.Base.Repo?.Id,
            cancellationToken).ConfigureAwait(false);
        VerifiedPullRequest[] pullRequests = listed
            .OrderByDescending(pullRequest => pullRequest.CreatedAt)
            .ThenByDescending(pullRequest => pullRequest.Number)
            .Select(VerifiedPullRequest.Verify)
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

            previews[index] = PullRequestSnapshotMapping.MapPreview(pullRequest, reviews, _clock.GetUtcNow());
        }).ConfigureAwait(false);

        return previews;
    }, cancellationToken);

    /// <inheritdoc />
    public Task<PullRequestPreviewDto> GetAsync(
        string origin,
        PullRequestLocatorDto identity,
        CancellationToken cancellationToken) => _rest.RunAsync(async () =>
    {
        cancellationToken.ThrowIfCancellationRequested();

        var address = GitHubRepositoryAddress.Require(origin);
        VerifiedPullRequest pullRequest = await _lookup.ReadAsync(address, identity, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ReviewDto> reviews = await ReadReviewsAsync(address, pullRequest, cancellationToken).ConfigureAwait(false);

        return PullRequestSnapshotMapping.MapPreview(pullRequest, reviews, _clock.GetUtcNow());
    }, cancellationToken);

    /// <inheritdoc />
    public Task<PullRequestDetailsDto> GetDetailsAsync(
        string origin,
        PullRequestLocatorDto identity,
        CancellationToken cancellationToken) => _rest.RunAsync(async () =>
    {
        cancellationToken.ThrowIfCancellationRequested();

        var address = GitHubRepositoryAddress.Require(origin);
        VerifiedPullRequest initial = await _lookup.ReadAsync(address, identity, cancellationToken).ConfigureAwait(false);
        PullRequestEvidenceDto evidence = await _evidenceReader.ReadAsync(
            address, initial, cancellationToken).ConfigureAwait(false);
        VerifiedPullRequest current = await _lookup.ReadAsync(address, identity, cancellationToken).ConfigureAwait(false);

        ValidateUnchangedRevision(initial, current);

        return new PullRequestDetailsDto(PullRequestSnapshotMapping.MapSnapshot(current, _clock.GetUtcNow()), evidence);
    }, cancellationToken);

    /// <summary>
    /// Reads the head served by the target repository's pull request ref, including for a fork.
    /// </summary>
    public Task<WorkspaceReviewHead> ReadHeadAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        _rest.RunAsync(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var address = GitHubRepositoryAddress.Require(origin);
            VerifiedPullRequest pullRequest = await _lookup.ReadAsync(address, identity, cancellationToken).ConfigureAwait(false);
            if (!GitObjectId.TryParse(pullRequest.HeadRevision, out GitObjectId? commit))
            {
                throw GitHubFailure.InvalidResponse();
            }

            // GitHub serves fork pull request heads from the verified target repository.
            var fetchUrl = new Uri($"https://{GitHubRepositoryAddress.Host}/{address.Owner}/{address.Repository}.git");
            string reference = FormattableString.Invariant($"refs/pull/{pullRequest.Number}/head");
            return new WorkspaceReviewHead(pullRequest.Number, origin, fetchUrl, reference, commit);
        }, cancellationToken);

    private Task<IReadOnlyList<ReviewDto>> ReadReviewsAsync(
        GitHubRepositoryAddress address,
        VerifiedPullRequest pullRequest,
        CancellationToken cancellationToken) =>
        _rest.ListAsync(
            GitHubRoutes.PullRequestReviews(address, pullRequest.Number),
            GitHubRestJsonContext.Default.ReviewDtoArray,
            pullRequest.RepositoryId,
            cancellationToken);

    private static void ValidateUnchangedRevision(VerifiedPullRequest initial, VerifiedPullRequest current)
    {
        if (initial.HeadRevision != current.HeadRevision
            || initial.BaseRevision != current.BaseRevision
            || initial.BaseBranch != current.BaseBranch
            || initial.Source.Commits != current.Source.Commits
            || initial.Source.ChangedFiles != current.Source.ChangedFiles)
        {
            throw GitHubFailure.StaleRevision();
        }
    }
}
