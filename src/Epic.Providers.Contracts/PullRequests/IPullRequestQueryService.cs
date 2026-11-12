namespace Epic.Providers.Contracts.PullRequests;

/// <summary>
/// Keeps provider access outside independently composed module use cases.
/// </summary>
public interface IPullRequestQueryService
{
    /// <summary>
    /// Browses active pull requests at the registered origin without a local write.
    /// </summary>
    Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(string origin, CancellationToken cancellationToken);

    /// <summary>
    /// Observes the exact provider repository and request selected from the checkout's catalog.
    /// </summary>
    Task<PullRequestPreviewDto> GetAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken);

    /// <summary>
    /// Reads evidence only for the selected provider identity at the current checkout origin.
    /// </summary>
    Task<(PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence)> GetDetailsAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken);
}
