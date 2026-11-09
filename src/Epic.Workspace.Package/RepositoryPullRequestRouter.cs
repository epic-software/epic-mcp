using Epic.Contracts;
using Epic.Domain.Reviews.PullRequest;
using Epic.Ports;

namespace Epic.Workspace.Package;

/// <summary>Routes each checkout to a single provider before any credential access.</summary>
internal sealed class RepositoryPullRequestRouter(IEnumerable<IRepositoryPullRequestProvider> providers) : IRepositoryPullRequestSource
{
    /// <inheritdoc/>
    public Task<IReadOnlyList<PullRequestPreview>> ListAsync(string origin, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).ListAsync(origin, cancellationToken);

    /// <inheritdoc/>
    public Task<PullRequestPreview> ReadAsync(string origin, PullRequestIdentity identity, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).ReadAsync(origin, identity, cancellationToken);

    /// <inheritdoc/>
    public Task<(PullRequest Observation, PullRequestEvidence Evidence)> ReadDetailAsync(string origin, PullRequestIdentity identity, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).ReadDetailAsync(origin, identity, cancellationToken);

    private IRepositoryPullRequestProvider Select(string origin, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var matches = providers.Where(provider => provider.Supports(origin)).Take(2).ToArray();
        return matches.Length switch
        {
            1 => matches[0],
            0 => throw new PullRequestAccessException("No pull request provider supports this checkout's Git origin."),
            _ => throw new PullRequestAccessException("More than one pull request provider supports this checkout's Git origin.")
        };
    }
}
