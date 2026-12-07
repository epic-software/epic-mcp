using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.Transport;

/// <summary>
/// Describes one request and whether repeating it can change provider state.
/// </summary>
/// <remarks>
/// A write is sent once and cannot be recalled. From the moment it is sent, every failure without a usable
/// answer says that it may have completed, also when the caller cancelled.
/// </remarks>
internal sealed record GitHubRequest(HttpMethod Method, GitHubRoute Route, bool IsWrite, Func<HttpContent>? CreateContent = null)
{
    internal static GitHubRequest Read(GitHubRoute route) => new(HttpMethod.Get, route, IsWrite: false);
}

/// <summary>
/// Shows a caller why GitHub refused a request. It stays inside the connector and never enters a failure.
/// </summary>
internal sealed record GitHubError(PullRequestFailureKind Kind, string? Message);

/// <summary>
/// Names a refusal that a caller expects, and the result to return for it instead of a failure.
/// </summary>
internal sealed record GitHubExpectedFailure<TResult>(Func<GitHubError, bool> Matches, TResult Result);
