using System.Globalization;
using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Connectors.GitHub.Transport.Rest;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Reads the one pull request a Reviews locator names and proves that GitHub returned that pull request.
/// </summary>
internal sealed class PullRequestLookup
{

    private readonly GitHubRestClient _rest;

    /// <summary>
    /// Shares the REST client of the connector.
    /// </summary>
    internal PullRequestLookup(GitHubRestClient rest)
    {
        ArgumentNullException.ThrowIfNull(rest);

        _rest = rest;
    }

    /// <summary>
    /// Rejects an unusable locator before credentials are read, and a different pull request after the read.
    /// </summary>
    internal async Task<VerifiedPullRequest> ReadAsync(
        GitHubRepositoryAddress address,
        PullRequestLocatorDto identity,
        CancellationToken cancellationToken)
    {
        int number = ReadNumber(address, identity);
        PullDto observed = await _rest.GetAsync(
            GitHubRoutes.PullRequest(address, number),
            ProviderAccessKind.Reviews,
            GitHubRestJsonContext.Default.PullDto,
            cancellationToken).ConfigureAwait(false);
        var pullRequest = VerifiedPullRequest.Verify(observed);

        if (ReadIdentity(pullRequest) != identity)
        {
            throw new PullRequestAccessException(
                "GitHub returned a different pull request or repository.",
                PullRequestFailureKind.IdentityMismatch);
        }

        return pullRequest;
    }

    private static int ReadNumber(GitHubRepositoryAddress address, PullRequestLocatorDto identity)
    {
        if (identity?.Repository?.Provider != GitHubRepositoryAddress.ProviderName
            || !identity.TryGetNumber(out int number)
            || !long.TryParse(
                identity.Repository.NativeRepositoryId,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out long repositoryId)
            || repositoryId <= 0)
        {
            throw new PullRequestAccessException(
                "Choose a valid GitHub pull request.",
                PullRequestFailureKind.Validation);
        }

        // A well-formed identity of another owner is not invalid input: it names a repository this checkout is not.
        if (identity.Repository.Organization != address.OrganizationUrl)
        {
            throw new PullRequestAccessException(
                "The selected repository belongs to another owner.",
                PullRequestFailureKind.IdentityMismatch);
        }

        return number;
    }

    private static PullRequestLocatorDto ReadIdentity(VerifiedPullRequest pullRequest) => new(
        PullRequestSnapshotMapping.MapRepository(pullRequest.BaseRepository),
        PullRequestLocatorDto.FormatNumber(pullRequest.Number));
}
