using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.Transport;

/// <summary>
/// Describes one request and whether repeating it can change provider state.
/// </summary>
internal sealed record GitHubRequest(HttpMethod Method, GitHubRoute Route, bool IsWrite, Func<HttpContent>? CreateContent = null)
{
    // Some callers must persist whether a cancellation happened before or after a write was sent.
    internal bool TrackWriteOutcome { get; init; }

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
