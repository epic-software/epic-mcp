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
    Task<IReadOnlyList<PullRequest>> ListAsync(string origin, CancellationToken cancellationToken);

    /// <summary>
    /// Observes one selected request before local admission.
    /// </summary>
    Task<PullRequest> ReadAsync(string origin, int number, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the provider evidence for a selected review.
    /// </summary>
    Task<(PullRequest Observation, PullRequestEvidence Evidence)> ReadDetailAsync(string origin, int number, CancellationToken cancellationToken);
}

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
