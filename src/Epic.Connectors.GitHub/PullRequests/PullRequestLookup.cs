using System.Globalization;
using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Connectors.GitHub.Transport.Rest;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Reads the one pull request a Reviews locator names and proves that GitHub returned that pull request.
/// </summary>
internal sealed class PullRequestLookup
{
    private const string NumberReferencePrefix = "number:";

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
            || identity.Reference is not { } reference
            || !reference.StartsWith(NumberReferencePrefix, StringComparison.Ordinal)
            || !int.TryParse(
                reference.AsSpan(NumberReferencePrefix.Length),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int number)
            || number <= 0
            || identity.Repository.Organization != address.OrganizationUrl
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

        return number;
    }

    private static PullRequestLocatorDto ReadIdentity(VerifiedPullRequest pullRequest) => new(
        PullRequestSnapshotMapping.MapRepository(pullRequest.BaseRepository),
        NumberReferencePrefix + pullRequest.Number.ToString(CultureInfo.InvariantCulture));
}
