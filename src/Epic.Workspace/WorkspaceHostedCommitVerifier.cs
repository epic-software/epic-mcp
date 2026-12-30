using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Checks the observed checkout origin and exact provider commit before Reviews can retain their association.
/// </summary>
public sealed class WorkspaceHostedCommitVerifier(IWorkspaceCheckoutOriginReader origins, IWorkspaceHostedCheckoutReader remotes,
    IWorkspaceProviderConnectionReader connections, IEnumerable<IWorkspaceHostedRepositoryResolver> resolvers, IWorkspaceHostedCommitReader commits)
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
            // The calling context admits the commit before it asks, so a malformed one is its programming error.
            throw new ArgumentOutOfRangeException(nameof(commit), "Supply the full Git commit SHA under review.");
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
            connection = connection with { ServiceUrl = commits.NormalizeServiceUrl(connection.Provider, connection.ServiceUrl) };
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

        if (observed.IsDisabled)
        {
            // The provider refuses the commit read of a disabled repository, and the refusal would be taken for one
            // of the credential.
            return HostedCommitVerification.Unavailable;
        }

        HostedCommitMatch? match = await commits.VerifyCommitAsync(connection, expected.NativeRepositoryId, commit, cancellationToken)
            .ConfigureAwait(false);
        if (match is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return HostedCommitVerification.Unavailable;
        }

        Uri? commitUrl = GetValidatedCommitUrl(connection, observed.BrowserAddress, match.SuggestedUrl, commit.Value);
        return HostedCommitVerification.Verified(new(observed.Identity, connection.ServiceUrl, commit.Value, commitUrl));
    }

    private async Task<bool> CheckoutIsCurrentAsync(Guid workspaceId, Guid repositoryId, HostedCheckoutSnapshot checkout, string origin,
        CancellationToken cancellationToken)
    {
        string? currentOrigin = await origins.ReadAsync(checkout.Path, cancellationToken).ConfigureAwait(false);
        HostedCheckoutSnapshot? current = remotes.ReadCheckout(workspaceId, repositoryId, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return current is not null && currentOrigin == origin && current.Path == checkout.Path && current.RemoteState == checkout.RemoteState;
    }

    private Uri? GetValidatedCommitUrl(WorkspaceProviderConnection connection, HostedRepositoryBrowserAddress? browser, Uri? candidate, string commit)
    {
        if (browser is null || candidate is null || !IsBrowserAddress(candidate)
            || !MatchesVerifiedService(connection, browser.ServiceUrl)
            || !IsWithinService(connection.ServiceUrl, browser.RepositoryUrl))
        {
            return null;
        }

        var canonical = new Uri(CommitUrl(browser.RepositoryUrl, commit));
        if (string.Equals(candidate.AbsoluteUri, canonical.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
        {
            return canonical;
        }

        // Keep the project-qualified URL so an Azure Repos alias cannot lose the observed project.
        return browser.Alias is { } alias && IsWithinService(connection.ServiceUrl, alias)
            && string.Equals(candidate.AbsoluteUri, CommitUrl(alias, commit), StringComparison.OrdinalIgnoreCase)
                ? canonical
                : null;
    }

    private bool MatchesVerifiedService(WorkspaceProviderConnection connection, Uri browserServiceUrl)
    {
        if (!IsBrowserAddress(browserServiceUrl))
        {
            return false;
        }

        try
        {
            return commits.NormalizeServiceUrl(connection.Provider, browserServiceUrl) == connection.ServiceUrl;
        }
        catch (WorkspaceProviderException error) when (error.Failure == WorkspaceProviderFailure.InvalidRequest)
        {
            // An unsupported browser endpoint leaves the verified commit available without a link.
            return false;
        }
    }

    private static bool IsWithinService(Uri scope, Uri address) => HostedServiceAddress.Contains(scope, address);

    private static bool IsBrowserAddress(Uri address) => HostedServiceAddress.IsCleanHttps(address);

    private static string CommitUrl(Uri repositoryUrl, string commit) =>
        $"{repositoryUrl.AbsoluteUri.TrimEnd('/')}/commit/{commit}";
}
