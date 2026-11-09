using Epic.Contracts;
using Epic.Domain.Reviews.PullRequest;

namespace Epic.Ports;

/// <summary>
/// Keeps provider access outside the Workspace review use case.
/// </summary>
public interface IRepositoryPullRequestSource
{
    /// <summary>
    /// Browses active pull requests at the registered origin without a local write.
    /// </summary>
    Task<IReadOnlyList<PullRequestPreview>> ListAsync(string origin, CancellationToken cancellationToken);

    /// <summary>
    /// Observes the exact provider repository and request selected from the checkout's catalog.
    /// </summary>
    Task<PullRequestPreview> ReadAsync(string origin, PullRequestIdentity identity, CancellationToken cancellationToken);

    /// <summary>
    /// Reads evidence only for the selected provider identity at the current checkout origin.
    /// </summary>
    Task<(PullRequest Observation, PullRequestEvidence Evidence)> ReadDetailAsync(string origin, PullRequestIdentity identity, CancellationToken cancellationToken);
}

/// <summary>Carries provider description text for the overview without making it part of the retained observation.</summary>
public sealed record PullRequestPreview(PullRequest Observation, string? Description);

/// <summary>Lets the composition root route a checkout to its pull request provider.</summary>
public interface IRepositoryPullRequestProvider : IRepositoryPullRequestSource
{
    /// <summary>Recognizes a Git origin before reading credentials or making a request.</summary>
    bool Supports(string origin);
}

/// <summary>
/// Reports an unavailable pull request without exposing provider credentials.
/// </summary>
public sealed class PullRequestAccessException(string message) : Exception(message);
