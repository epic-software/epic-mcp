using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Checks the observed checkout origin and exact provider commit before Reviews can retain their association.
/// </summary>
public sealed class WorkspaceHostedCommitVerifier(IWorkspaceCheckoutOriginReader origins, IWorkspaceHostedRemoteStore remotes,
    IWorkspaceProviderConnections connections, IEnumerable<IWorkspaceHostedRepositoryResolver> resolvers, IWorkspaceHostedCommitReader commits)
    : IWorkspaceHostedCommitVerifier
{
    /// <summary>
    /// Returns an exact commit observation or identity mismatch only when the checkout path, origin and binding still match the initial reads.
    /// </summary>
    /// <inheritdoc />
    public async Task<HostedCommitVerification> VerifyAsync(Guid workspaceId, Guid repositoryId, string commit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!GitObjectId.TryParse(commit, out GitObjectId? objectId))
        {
            throw new ArgumentException("Supply the full Git commit SHA under review.", nameof(commit));
        }

        HostedCheckoutSnapshot? checkout = remotes.ReadCheckout(workspaceId, repositoryId, cancellationToken);
        if (checkout is null || checkout.HostedRepositories is not [{ Identity: { } identity } pin, ..])
        {
            return HostedCommitVerification.Unavailable;
        }

        var expected = new RepositoryIdentity(identity.Provider, identity.Organization, identity.NativeRepositoryId);
        if (!BindingsAgree(checkout, pin.ConnectionId, expected))
        {
            return HostedCommitVerification.Unavailable;
        }

        WorkspaceProviderConnection? connection = connections.Find(workspaceId, pin.ConnectionId, cancellationToken);
        string? origin = connection is null ? null : await origins.ReadAsync(checkout.Path, cancellationToken).ConfigureAwait(false);
        if (connection is null || origin is null)
        {
            return HostedCommitVerification.Unavailable;
        }

        try
        {
            HostedRemoteIdentity? observed = await HostedCheckoutOrigin.ResolveAsync(resolvers, connection, origin, cancellationToken).ConfigureAwait(false);
            if (observed is null)
            {
                return HostedCommitVerification.Unavailable;
            }

            HostedCommitVerification verification = await VerifyObservedCommitAsync(connection, expected, observed, objectId, cancellationToken)
                .ConfigureAwait(false);
            if (verification.Status == HostedCommitStatus.Unavailable)
            {
                return verification;
            }

            // Reject drift observed across the provider read. The Flag write happens separately.
            bool checkoutIsCurrent = await CheckoutIsCurrentAsync(workspaceId, repositoryId, checkout, origin, cancellationToken)
                .ConfigureAwait(false);
            return checkoutIsCurrent ? verification : HostedCommitVerification.Unavailable;
        }
        catch (WorkspaceProviderException error) when (error.Failure is WorkspaceProviderFailure.InvalidRequest
            or WorkspaceProviderFailure.NotFound or WorkspaceProviderFailure.Unavailable or WorkspaceProviderFailure.InvalidMetadata)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return HostedCommitVerification.Unavailable;
        }
    }

    private static bool BindingsAgree(HostedCheckoutSnapshot checkout, Guid connectionId, RepositoryIdentity expected) =>
        checkout.HostedRepositories.All(remote => remote.ConnectionId == connectionId
            && remote.Identity is { } retained && expected.HasSameNativeId(retained.Provider, retained.NativeRepositoryId));

    private async Task<HostedCommitVerification> VerifyObservedCommitAsync(WorkspaceProviderConnection connection, RepositoryIdentity expected,
        HostedRemoteIdentity observed, GitObjectId commit, CancellationToken cancellationToken)
    {
        if (!expected.HasSameNativeId(observed.Identity.Provider, observed.Identity.NativeRepositoryId))
        {
            return HostedCommitVerification.IdentityMismatch;
        }

        HostedCommitMatch? match = await commits.VerifyCommitAsync(connection, expected.NativeRepositoryId, commit, cancellationToken)
            .ConfigureAwait(false);
        if (match is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return HostedCommitVerification.Unavailable;
        }

        Uri serviceUrl = ServiceScope(connection.ServiceUrl);
        HostedRepositoryBrowserAddress? browser = observed.BrowserAddress;
        Uri? commitUrl = GetValidatedCommitUrl(serviceUrl, browser, match.SuggestedUrl, commit.Value);
        return HostedCommitVerification.Verified(new(observed.Identity, serviceUrl, commit.Value, commitUrl));
    }

    private async Task<bool> CheckoutIsCurrentAsync(Guid workspaceId, Guid repositoryId, HostedCheckoutSnapshot checkout, string origin,
        CancellationToken cancellationToken)
    {
        string? currentOrigin = await origins.ReadAsync(checkout.Path, cancellationToken).ConfigureAwait(false);
        HostedCheckoutSnapshot? current = remotes.ReadCheckout(workspaceId, repositoryId, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return current is not null && currentOrigin == origin && current.Path == checkout.Path && current.RemoteState == checkout.RemoteState;
    }

    private static Uri? GetValidatedCommitUrl(Uri serviceUrl, HostedRepositoryBrowserAddress? browser, Uri? candidate, string commit)
    {
        if (browser is null || !IsBrowserAddress(browser.ServiceUrl) || candidate is null || !IsBrowserAddress(candidate))
        {
            return null;
        }

        if (ServiceScope(browser.ServiceUrl) != serviceUrl)
        {
            return null;
        }

        if (!IsWithinService(serviceUrl, browser.RepositoryUrl))
        {
            return null;
        }

        var canonical = new Uri(CommitUrl(browser.RepositoryUrl, commit));
        if (string.Equals(candidate.AbsoluteUri, canonical.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
        {
            return canonical;
        }

        // Keep the project-qualified URL so an Azure Repos alias cannot lose the observed project.
        return browser.Alias is { } alias && IsWithinService(serviceUrl, alias)
            && string.Equals(candidate.AbsoluteUri, CommitUrl(alias, commit), StringComparison.OrdinalIgnoreCase)
                ? canonical
                : null;
    }

    // A directory base keeps the organization in the comparison and containment checks.
    private static Uri ServiceScope(Uri serviceUrl) =>
        serviceUrl.AbsolutePath.EndsWith('/', StringComparison.Ordinal) ? serviceUrl : new Uri($"{serviceUrl.AbsoluteUri}/");

    private static bool IsWithinService(Uri scope, Uri address) => IsBrowserAddress(address) && scope.IsBaseOf(address);

    private static bool IsBrowserAddress(Uri address) =>
        address.IsAbsoluteUri && address.Scheme == Uri.UriSchemeHttps && address.Host.Length != 0
        && address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0;

    private static string CommitUrl(Uri repositoryUrl, string commit) =>
        $"{repositoryUrl.AbsoluteUri.TrimEnd('/')}/commit/{commit}";
}
