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
