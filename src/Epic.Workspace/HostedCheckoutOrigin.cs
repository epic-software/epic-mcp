using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Selects a provider observation for both checkout binding and commit verification.
/// </summary>
internal static class HostedCheckoutOrigin
{
    /// <summary>
    /// Selects the retained provider identity of a hosted checkout.
    /// </summary>
    internal static HostedRepositoryTarget? PinnedTarget(GitRepository repository) =>
        repository.Remotes.FirstOrDefault(remote => remote.HostedTarget?.Identity is not null && remote.HttpsCloneUrl is not null)?.HostedTarget;

    /// <summary>
    /// Selects the retained connection only when all hosted bindings agree on the stable repository identity.
    /// </summary>
    internal static (Guid ConnectionId, RepositoryIdentity Identity)? VerifiedPin(HostedCheckoutSnapshot checkout)
    {
        if (checkout.HostedRepositories is not [{ Identity: { } identity } pin, ..])
        {
            return null;
        }

        var expected = new RepositoryIdentity(identity.Provider, identity.Organization, identity.NativeRepositoryId);
        return checkout.HostedRepositories.All(remote => remote.ConnectionId == pin.ConnectionId
            && remote.Identity is { } retained && expected.HasSameNativeId(retained.Provider, retained.NativeRepositoryId))
            ? (pin.ConnectionId, expected)
            : null;
    }

    /// <summary>
    /// Rejects a browser attribution when the checkout path, origin or retained binding changed during a hosted read.
    /// </summary>
    internal static async Task<bool> IsCurrentAsync(IWorkspaceHostedCheckoutReader remotes, IWorkspaceCheckoutOriginReader origins,
        Guid workspaceId, Guid repositoryId, HostedCheckoutSnapshot checkout, string origin, CancellationToken cancellationToken)
    {
        string? currentOrigin = await origins.ReadAsync(checkout.Path, cancellationToken).ConfigureAwait(false);
        HostedCheckoutSnapshot? current = remotes.ReadCheckout(workspaceId, repositoryId, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return current is not null && currentOrigin == origin && current.Path == checkout.Path && current.RemoteState == checkout.RemoteState;
    }

    /// <summary>
    /// Resolves the origin through the first adapter that recognizes the selected connection and origin.
    /// </summary>
    internal static async Task<HostedRemoteIdentity?> ResolveAsync(IEnumerable<IWorkspaceHostedRepositoryResolver> resolvers,
        WorkspaceProviderConnection connection, string origin, CancellationToken cancellationToken)
    {
        foreach (IWorkspaceHostedRepositoryResolver resolver in resolvers)
        {
            HostedRemoteIdentity? observed = await resolver.ResolveOriginAsync(connection, origin, cancellationToken).ConfigureAwait(false);
            if (observed is not null)
            {
                return observed;
            }
        }

        return null;
    }
}
