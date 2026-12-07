using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Matches review targets to verified catalog repository identities.
/// </summary>
/// <remarks>
/// The registration use case checks pull request admission before it writes, and review storage
/// checks again inside the transaction that admits a review.
/// </remarks>
public static class RepositoryAdmission
{
    /// <summary>
    /// Admits a pull request whose target is one of the hosted repositories of the registration.
    /// </summary>
    /// <param name="registration">The catalog registration of the repository.</param>
    /// <param name="pullRequest">The observed pull request.</param>
    /// <returns>
    /// True when the registration has no hosted inventory, because a local setup verifies the checkout origin with
    /// its provider instead, or when a resolved hosted identity equals the provider, organization and native
    /// repository identity of the pull request target. A display locator never counts as identity.
    /// </returns>
    /// <exception cref="ArgumentNullException">The registration or the pull request is null.</exception>
    public static bool Admits(RepositoryRegistration registration, PullRequest pullRequest)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(pullRequest);
        PullRequestRepository target = pullRequest.TargetRepository;
        return registration.HostedRepositories.Count == 0
            || registration.HostedRepositories.Any(remote => remote.Identity is { } identity
                && identity.Provider == target.Provider
                && identity.Organization == target.Organization
                && identity.NativeRepositoryId == target.NativeRepositoryId);
    }

    /// <summary>
    /// Returns the single resolved identity an issue can target. Multiple locators may name the same identity.
    /// </summary>
    public static ProviderRepositoryDto? SingleHostedIdentity(RepositoryRegistration? registration)
    {
        if (registration is null)
        {
            return null;
        }

        return registration.HostedRepositories.Select(hosted => hosted.Identity)
            .OfType<ProviderRepositoryDto>().Distinct().Take(2).ToArray() is [var identity] ? identity : null;
    }

    /// <summary>
    /// Returns the single verified GitHub route eligible to reconcile an owner transfer, even when
    /// the catalog retains multiple locators for that connection and identity.
    /// </summary>
    public static ProviderRepositoryDto? GitHubPin(RepositoryRegistration? registration)
    {
        if (registration is null)
        {
            return null;
        }

        return registration.HostedRepositories.Select(remote => (remote.ConnectionId, remote.Identity))
            .Distinct().Take(2).ToArray() is [{ Identity: { Provider: "github" } identity }] ? identity : null;
    }

    /// <summary>
    /// Keeps transfer matching confined to the current verified route of the catalog repository.
    /// </summary>
    public static bool IsGitHubPin(RepositoryRegistration? registration, PullRequestRepository target) =>
        GitHubPin(registration) == new ProviderRepositoryDto(target.Provider, target.Organization, target.NativeRepositoryId);
}
