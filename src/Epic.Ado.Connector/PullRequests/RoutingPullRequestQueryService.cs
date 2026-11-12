using Epic.Providers.Contracts.PullRequests;

namespace Epic.Ado.Connector.PullRequests;

/// <summary>Routes each checkout to a single provider before any credential access.</summary>
public sealed class RoutingPullRequestQueryService(IEnumerable<IPullRequestProviderQueryService> providers) : IPullRequestQueryService
{
    /// <inheritdoc/>
    public Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(string origin, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).ListActiveAsync(origin, cancellationToken);

    /// <inheritdoc/>
    public Task<PullRequestPreviewDto> GetAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).GetAsync(origin, identity, cancellationToken);

    /// <inheritdoc/>
    public Task<(PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence)> GetDetailsAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).GetDetailsAsync(origin, identity, cancellationToken);

    private IPullRequestProviderQueryService Select(string origin, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var matches = providers.Where(provider => provider.CanHandleOrigin(origin)).Take(2).ToArray();
        return matches.Length switch
        {
            1 => matches[0],
            0 => throw new PullRequestAccessException("No pull request provider supports this checkout's Git origin."),
            _ => throw new PullRequestAccessException("More than one pull request provider supports this checkout's Git origin.")
        };
    }
}
