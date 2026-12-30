namespace Epic.Workspace.Contracts;

/// <summary>
/// Gives Workspace the provider-verified identity of a checkout's configured origin.
/// </summary>
public interface IWorkspaceHostedRepositoryResolver
{
    /// <summary>
    /// Resolves the origin's repository metadata so a caller can compare identities before reading code.
    /// </summary>
    /// <returns>
    /// The observed identity, or null when the origin is unsupported or the repository is hidden. A repository that the
    /// provider states is disabled is returned with <see cref="HostedRemoteIdentity.IsDisabled"/> true.
    /// </returns>
    /// <exception cref="WorkspaceProviderException">The connection is invalid or the metadata could not be verified.</exception>
    Task<HostedRemoteIdentity?> ResolveOriginAsync(WorkspaceProviderConnection connection, string origin, CancellationToken cancellationToken);
}

/// <summary>
/// Carries a provider observation that can be compared with a registered hosted source.
/// </summary>
public sealed record HostedRemoteIdentity(ProviderRepositoryDto Identity, string Locator, Uri CloneUrl)
{
    /// <summary>
    /// Supplies the browser location from the verified origin metadata when its provider supports commit links.
    /// </summary>
    public HostedRepositoryBrowserAddress? BrowserAddress { get; init; }

    /// <summary>
    /// True when the provider states that the repository is disabled, so its code cannot be used. False when the
    /// provider states nothing. An identity is no proof that code can be read. A caller compares the identity first and
    /// must not read code of a disabled repository: the provider refuses that read, and the refusal would be taken for
    /// one of the credential.
    /// </summary>
    public bool IsDisabled { get; init; }
}

/// <summary>
/// Identifies the browser routes that belong to one observed repository within its canonical service.
/// </summary>
/// <param name="ServiceUrl">The service endpoint that scopes the observed repository.</param>
/// <param name="RepositoryUrl">The canonical repository page to which a commit path can be appended.</param>
/// <param name="Alias">An alternate provider-issued route to the same repository, or null when absent.</param>
public sealed record HostedRepositoryBrowserAddress(Uri ServiceUrl, Uri RepositoryUrl, Uri? Alias);

/// <summary>
/// Pins the hosted identity only after Workspace has verified the checkout's actual origin.
/// </summary>
public interface IWorkspaceHostedCheckoutBinding
{
    /// <summary>
    /// Verifies the origin against the expected source and commits a matching link.
    /// </summary>
    /// <returns>True when the link was stored. False when the origin does not match the expected source.</returns>
    /// <exception cref="WorkspaceProviderException">
    /// The provider could not verify the origin metadata. An origin that matches the expected source while the provider
    /// states that the repository is disabled is not bound, and fails as <see cref="WorkspaceProviderFailure.Unavailable"/>
    /// with the reason <see cref="WorkspaceProviderUnavailableReason.RepositoryDisabled"/>.
    /// </exception>
    Task<bool> TryBindAsync(Guid workspaceId, Guid repositoryId, WorkspaceProviderConnection connection,
        ProviderRepositoryDto expected, CancellationToken cancellationToken);
}
