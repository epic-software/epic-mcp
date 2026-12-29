using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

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
/// Names what the credential of a Reviews call is issued for: the repository or account the call addresses
/// and what it does there.
/// </summary>
/// <param name="Origin">
/// The address of the repository, or of the account for a call that addresses no repository, in the one
/// spelling of <see cref="GitHubRepositoryAddress.CredentialOrigin"/>.
/// </param>
/// <param name="Access">What the call does at GitHub.</param>
internal readonly record struct GitHubCredentialTarget(Uri Origin, ProviderAccessKind Access);

/// <summary>
/// Shows a caller why GitHub refused a request. It stays inside the connector and never enters a failure.
/// </summary>
internal sealed record GitHubError(PullRequestFailureKind Kind, string? Message);

/// <summary>
/// Names a refusal that a caller expects, and the result to return for it instead of a failure.
/// </summary>
internal sealed record GitHubExpectedFailure<TResult>(Func<GitHubError, bool> Matches, TResult Result);
