using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Keeps retained provider observations tied to the catalog repository they describe.
/// </summary>
public static class RepositoryTargetIdentity
{
    /// <summary>
    /// Matches an existing hosted registration without treating a display locator as provider identity.
    /// </summary>
    /// <remarks>Local-only registrations are admitted separately after resolving their provider target.</remarks>
    public static bool Matches(RepositoryRegistration registration, PullRequest pull)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(pull);
        return registration.HostedRepositories.Any(remote => remote.Identity is { } identity
            && identity.Provider == pull.TargetRepository.Provider
            && identity.Organization == pull.TargetRepository.Organization
            && identity.NativeRepositoryId == pull.TargetRepository.NativeRepositoryId);
    }
}
