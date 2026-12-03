using Epic.Workspace.Contracts;

namespace Epic.Workspace;

/// <summary>
/// Selects a provider observation for both checkout binding and commit verification.
/// </summary>
internal static class HostedCheckoutOrigin
{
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
