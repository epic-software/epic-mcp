namespace Epic.Workspace.Contracts;

/// <summary>
/// Separates host access from the approval required to use a credential for a workspace.
/// </summary>
/// <remarks>
/// The transports of the host share one implementation and ask it anew for every operation. An implementation
/// is safe to call from any thread and never throws for a missing or refused token: the credential it returns
/// says so.
/// </remarks>
public interface IProviderCredentials
{
    /// <summary>
    /// Gets the current credential for host-level provider operations.
    /// </summary>
    /// <param name="provider">The provider as a credential names it: "GitHub" or "AzureDevOps".</param>
    /// <returns>
    /// A credential under <see cref="ProviderGrant.Host"/>. It carries no token when none is configured, when
    /// the configured token is refused or when the provider is unknown.
    /// </returns>
    ProviderCredential ForHost(string provider);

    /// <summary>
    /// Gets a credential only when the workspace and endpoint have been approved.
    /// </summary>
    /// <param name="connection">The provider connection of a workspace that a read goes through.</param>
    /// <returns>
    /// A credential under <see cref="ProviderGrant.Workspace"/>. It carries the token of the host only when the
    /// operator approved the workspace for the endpoint of the connection, and permits an anonymous read
    /// otherwise.
    /// </returns>
    ProviderCredential ForConnection(WorkspaceProviderConnection connection);

    /// <summary>
    /// Reports whether a usable host credential is available without exposing it.
    /// </summary>
    /// <param name="provider">The provider as a credential names it: "GitHub" or "AzureDevOps".</param>
    /// <returns>
    /// <see langword="true"/> when a token is configured for the provider and was not refused; otherwise
    /// <see langword="false"/>.
    /// </returns>
    bool IsConfigured(string provider);
}
