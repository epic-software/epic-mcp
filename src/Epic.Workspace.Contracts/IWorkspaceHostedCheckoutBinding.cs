namespace Epic.Workspace.Contracts;

/// <summary>
/// Gives Workspace the provider-verified identity of a checkout's configured origin.
/// </summary>
public interface IWorkspaceHostedRepositoryResolver
{
    /// <summary>
    /// Resolves the origin's repository metadata so a caller can compare identities before reading code.
    /// </summary>
    /// <returns>The observed identity, or null when the origin is unsupported or the repository is hidden.</returns>
    Task<HostedRemoteIdentity?> ResolveOriginAsync(WorkspaceProviderConnection connection, string origin, CancellationToken cancellationToken);
}

/// <summary>
/// Carries a provider observation that can be compared with a registered hosted source.
/// </summary>
public sealed record HostedRemoteIdentity(ProviderRepositoryDto Identity, string Locator, Uri CloneUrl);

/// <summary>
/// Pins the hosted identity only after Workspace has verified the checkout's actual origin.
/// </summary>
public interface IWorkspaceHostedCheckoutBinding
{
    /// <summary>
    /// Verifies the origin against the expected source and commits a matching link.
    /// </summary>
    Task<bool> TryBindAsync(Guid workspaceId, Guid repositoryId, WorkspaceProviderConnection connection,
        ProviderRepositoryDto expected, CancellationToken cancellationToken);
}
