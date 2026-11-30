using Epic.Workspace.Contracts;

namespace Epic.Workspace;

/// <summary>
/// Verifies a provider identity against a local checkout before allowing Workspace to retain it.
/// </summary>
/// <param name="origins">Reads the configured origin of a checkout.</param>
/// <param name="remotes">Retains a verified origin.</param>
/// <param name="resolvers">
/// The adapters that can verify an origin with its provider. Each answers for its own providers and returns
/// null for any other. A host without such an adapter binds no checkout.
/// </param>
public sealed class WorkspaceHostedCheckoutBinding(IWorkspaceCheckoutOriginReader origins,
    IWorkspaceHostedRemoteStore remotes, IEnumerable<IWorkspaceHostedRepositoryResolver> resolvers)
    : IWorkspaceHostedCheckoutBinding
{
    /// <inheritdoc />
    public async Task<bool> TryBindAsync(Guid workspaceId, Guid repositoryId, WorkspaceProviderConnection connection,
        ProviderRepositoryDto expected, CancellationToken cancellationToken)
    {
        if (connection.WorkspaceId != workspaceId || remotes.CheckoutPath(workspaceId, repositoryId, cancellationToken)
            is not { } path)
        {
            return false;
        }

        string? origin = await origins.ReadAsync(path, cancellationToken).ConfigureAwait(false);
        if (origin is null)
        {
            return false;
        }

        HostedRemoteIdentity? observed = null;
        foreach (IWorkspaceHostedRepositoryResolver resolver in resolvers)
        {
            observed = await resolver.ResolveOriginAsync(connection, origin, cancellationToken).ConfigureAwait(false);
            if (observed is not null)
            {
                break;
            }
        }

        return observed?.Identity == expected
            && remotes.TryBind(workspaceId, repositoryId, path, connection.Id, observed, cancellationToken);
    }
}

/// <summary>
/// Reads the configured origin of the exact checkout path admitted by Workspace.
/// </summary>
public interface IWorkspaceCheckoutOriginReader
{
    /// <summary>
    /// Returns the origin, or null when the checkout cannot prove one.
    /// </summary>
    Task<string?> ReadAsync(string checkoutPath, CancellationToken cancellationToken);
}

/// <summary>
/// Commits a provider observation only while the verified checkout path and connection still belong to the workspace.
/// </summary>
public interface IWorkspaceHostedRemoteStore
{
    /// <summary>
    /// Resolves the local checkout before its configured origin is read.
    /// </summary>
    string? CheckoutPath(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken);

    /// <summary>
    /// Retains a verified origin or refreshes metadata for the same provider repository.
    /// </summary>
    bool TryBind(Guid workspaceId, Guid repositoryId, string checkoutPath, Guid connectionId, HostedRemoteIdentity observed,
        CancellationToken cancellationToken);
}
