using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Lists and reads pull requests and their evidence for the repository that the origin of a checkout names.
/// </summary>
/// <remarks>
/// The service holds no mutable state and is safe to use from any thread. Every call opens one connection and
/// disposes it.
/// </remarks>
internal sealed class AdoPullRequestQueryService : IPullRequestQueryService, IPullRequestHeadReader
{
    private readonly AdoPullRequestAccess _access;
    private readonly TimeProvider _clock;

    /// <summary>
    /// Creates the service on the admission of its connector.
    /// </summary>
    /// <param name="access">Admits every operation and runs it on a connection of its own.</param>
    /// <param name="clock">The clock for observation times.</param>
    internal AdoPullRequestQueryService(AdoPullRequestAccess access, TimeProvider clock)
    {
        _access = access;
        _clock = clock;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(string origin, CancellationToken cancellationToken) =>
        _access.ReadRepositoryAsync<IReadOnlyList<PullRequestPreviewDto>>(nameof(ListActiveAsync), origin, async (git, address, deadline) =>
        {
            IReadOnlyList<AdoPullRequest> pullRequests = await new AdoPullRequestListReader(git, address)
                .ReadActiveAsync(deadline).ConfigureAwait(false);
            DateTimeOffset observedAtUtc = _clock.GetUtcNow();
            return pullRequests
                .Select(pullRequest => AdoPullRequestMapping.CreatePreview(address, pullRequest, observedAtUtc))
                .ToArray();
        }, cancellationToken);

    /// <inheritdoc />
    public Task<PullRequestPreviewDto> GetAsync(
        string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        _access.ReadAsync(nameof(GetAsync), origin, identity, async scope =>
        {
            AdoPullRequest pullRequest = await scope.ReadPullRequestAsync().ConfigureAwait(false);
            return AdoPullRequestMapping.CreatePreview(scope.Address, pullRequest, _clock.GetUtcNow());
        }, cancellationToken);

    /// <summary>
    /// Reads the confirmed source repository, branch and head reported for the pull request.
    /// </summary>
    public Task<WorkspaceReviewHead> ReadHeadAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        _access.ReadAsync(nameof(ReadHeadAsync), origin, identity, scope => scope.ReadHeadAsync(origin), cancellationToken);

    /// <inheritdoc />
    public Task<PullRequestDetailsDto> GetDetailsAsync(
        string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        _access.ReadAsync(nameof(GetDetailsAsync), origin, identity, async scope =>
        {
            AdoPullRequestEvidence evidence = await new AdoPullRequestEvidenceReader(scope).ReadAsync().ConfigureAwait(false);
            PullRequestSnapshotDto observation = AdoPullRequestMapping.CreateSnapshot(
                scope.Address, evidence.PullRequest, _clock.GetUtcNow());
            return new PullRequestDetailsDto(observation, AdoPullRequestMapping.CreateEvidence(scope.Address, evidence));
        }, cancellationToken);
}
