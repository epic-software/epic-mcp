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
    /// Verifies the pinned origin and exact commit while requiring the checkout and binding to remain stable during verification.
    /// </summary>
    /// <exception cref="ArgumentException">The commit is not a full Git object ID.</exception>
    /// <exception cref="OperationCanceledException">The supplied token was canceled.</exception>
    public async Task<HostedCommitVerification> VerifyAsync(Guid workspaceId, Guid repositoryId, string commit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!GitObjectId.IsFull(commit))
        {
            throw new ArgumentException("Supply the full Git commit SHA under review.", nameof(commit));
        }

        HostedCheckoutSnapshot? checkout = remotes.ReadCheckout(workspaceId, repositoryId, cancellationToken);
        if (checkout is null || checkout.HostedRepositories is not [{ Identity: { } identity } pin, ..])
        {
            return HostedCommitVerification.Unavailable;
        }

        RepositoryIdentity expected = ToIdentity(identity);
        bool bindingsAgree = checkout.HostedRepositories.All(remote => remote.ConnectionId == pin.ConnectionId
            && remote.Identity is { } retained
            && expected.HasSameNativeId(ToIdentity(retained)));
        if (!bindingsAgree)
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

            HostedCommitVerification verification;
            if (expected.HasSameNativeId(ToIdentity(observed.Identity)))
            {
                string normalizedCommit = commit.ToLowerInvariant();
                Uri endpoint = await commits.VerifyCommitAsync(connection, expected.NativeRepositoryId, normalizedCommit, cancellationToken)
                    .ConfigureAwait(false);
                verification = HostedCommitVerification.Verified(new(observed.Identity, endpoint, normalizedCommit));
            }
            else
            {
                verification = HostedCommitVerification.IdentityMismatch;
            }

            // The verification covers the checkout and binding that supplied the origin.
            string? currentOrigin = await origins.ReadAsync(checkout.Path, cancellationToken).ConfigureAwait(false);
            HostedCheckoutSnapshot? current = remotes.ReadCheckout(workspaceId, repositoryId, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (current is null || currentOrigin != origin || current.Path != checkout.Path || current.RemoteState != checkout.RemoteState)
            {
                return HostedCommitVerification.Unavailable;
            }

            return verification;
        }
        catch (WorkspaceProviderException error) when (error.Failure is WorkspaceProviderFailure.NotFound
            or WorkspaceProviderFailure.Unavailable or WorkspaceProviderFailure.InvalidMetadata)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return HostedCommitVerification.Unavailable;
        }
    }

    private static RepositoryIdentity ToIdentity(ProviderRepositoryDto identity) =>
        new(identity.Provider, identity.Organization, identity.NativeRepositoryId);
}
