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
    /// <summary>
    /// Persists an origin binding only when the observed identity matches the expected repository and checkout state.
    /// </summary>
    /// <inheritdoc />
    public async Task<bool> TryBindAsync(Guid workspaceId, Guid repositoryId, WorkspaceProviderConnection connection,
        ProviderRepositoryDto expected, CancellationToken cancellationToken)
    {
        if (connection.WorkspaceId != workspaceId)
        {
            return false;
        }

        // If another observation changes the pin, resolve the checkout again before trying to write.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            HostedCheckoutSnapshot? checkout = remotes.ReadCheckout(workspaceId, repositoryId, cancellationToken);
            if (checkout is null)
            {
                return false;
            }

            string? origin = await origins.ReadAsync(checkout.Path, cancellationToken).ConfigureAwait(false);
            if (origin is null)
            {
                return false;
            }

            HostedRemoteIdentity? observed = await HostedCheckoutOrigin.ResolveAsync(resolvers, connection, origin, cancellationToken).ConfigureAwait(false);

            if (observed is null || observed.Identity != expected)
            {
                return false;
            }

            if (observed.IsDisabled)
            {
                throw WorkspaceProviderException.RepositoryDisabled("The provider states that this repository is disabled.");
            }

            string? currentOrigin = await origins.ReadAsync(checkout.Path, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(origin, currentOrigin, StringComparison.Ordinal))
            {
                return false;
            }

            HostedBindOutcome outcome = remotes.TryBind(workspaceId, repositoryId, checkout, connection.Id, observed, cancellationToken);
            if (outcome != HostedBindOutcome.Changed)
            {
                return outcome == HostedBindOutcome.Bound;
            }
        }

        return false;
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
/// Captures a checkout before a provider verifies a hosted observation.
/// </summary>
public interface IWorkspaceHostedCheckoutReader
{
    /// <summary>
    /// Reads the checkout path and retained remote state from the same authorized snapshot.
    /// </summary>
    /// <returns>The authorized snapshot, or <see langword="null"/> if the checkout is missing, belongs to another workspace or has no usable local path.</returns>
    /// <exception cref="WorkspaceStorageException">The retained checkout cannot be read.</exception>
    HostedCheckoutSnapshot? ReadCheckout(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken);
}

/// <summary>
/// Commits a provider observation only while the verified checkout path and connection still belong to the workspace.
/// </summary>
public interface IWorkspaceHostedRemoteStore : IWorkspaceHostedCheckoutReader
{
    /// <summary>
    /// Retains a verified origin or refreshes metadata for the same provider repository.
    /// </summary>
    /// <remarks>
    /// The caller refuses an observation whose <see cref="HostedRemoteIdentity.IsDisabled"/> is true before it binds. A
    /// store does not check that and binds what it is given.
    /// </remarks>
    HostedBindOutcome TryBind(Guid workspaceId, Guid repositoryId, HostedCheckoutSnapshot checkout, Guid connectionId, HostedRemoteIdentity observed,
        CancellationToken cancellationToken);
}

/// <summary>
/// Qualifies a provider read with the checkout path and the storage adapter's remote state token.
/// </summary>
/// <param name="Path">The registered checkout root for Git reads.</param>
/// <param name="RemoteState">The opaque storage token that detects a changed remote binding.</param>
public sealed record HostedCheckoutSnapshot(string Path, string RemoteState)
{
    /// <summary>
    /// Carries the hosted remotes included in the observed remote state.
    /// </summary>
    public IReadOnlyList<HostedRepository> HostedRepositories { get; init; } = [];
}

/// <summary>
/// Distinguishes a stale checkout observation from a rejected binding.
/// </summary>
public enum HostedBindOutcome
{
    /// <summary>
    /// The verified observation was retained.
    /// </summary>
    Bound,

    /// <summary>
    /// The observation could not be admitted.
    /// </summary>
    Rejected,

    /// <summary>
    /// The path or remote state changed while the provider was being read.
    /// </summary>
    Changed
}
