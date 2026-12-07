using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Modules.Reviews;

/// <summary>
/// Sends an issue operation to the one provider that answers for the Git origin of the checkout.
/// </summary>
/// <remarks>
/// The selection reads no credentials. An origin of a provider that cannot open issues is refused as
/// unsupported, so the caller never gets a substitute.
/// </remarks>
/// <param name="providers">Every provider that registered an issue service.</param>
public sealed class RoutingRepositoryIssueService(IEnumerable<IssueProviderRegistration> providers) : IRepositoryIssueService
{
    /// <inheritdoc />
    public Task<IssueTargetDto> ResolveTargetAsync(string origin, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).ResolveTargetAsync(origin, cancellationToken);

    /// <inheritdoc />
    public Task<IssueTargetDto> GetTargetAsync(string origin, ProviderRepositoryDto repository, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).GetTargetAsync(origin, repository, cancellationToken);

    /// <inheritdoc />
    public Task<IssueReferenceDto> CreateAsync(string origin, ProviderRepositoryDto repository, RepositoryVisibility confirmedVisibility,
        IssueDraftDto draft, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).CreateAsync(origin, repository, confirmedVisibility, draft, cancellationToken);

    private IRepositoryIssueService Select(string origin, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IssueProviderRegistration[] matches = providers.Where(provider => provider.HandlesOrigin(origin)).Take(2).ToArray();
        return matches.Length switch
        {
            1 => matches[0].Issues,
            0 => throw new PullRequestAccessException(
                "Opening issues is not available for the provider of this checkout.", PullRequestFailureKind.UnsupportedOperation),
            _ => throw new PullRequestAccessException(
                "More than one issue provider supports this checkout's Git origin.", PullRequestFailureKind.Validation)
        };
    }
}
