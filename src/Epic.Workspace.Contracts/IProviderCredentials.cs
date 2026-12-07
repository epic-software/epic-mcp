namespace Epic.Workspace.Contracts;

/// <summary>
/// Separates host access from the approval required to use a credential for a workspace.
/// </summary>
public interface IProviderCredentials
{
    /// <summary>
    /// Gets the current credential for host-level provider operations.
    /// </summary>
    ProviderCredential ForHost(string provider);

    /// <summary>
    /// Gets a credential only when the workspace and endpoint have been approved.
    /// </summary>
    ProviderCredential ForConnection(WorkspaceProviderConnection connection);

    /// <summary>
    /// Reports whether a usable host credential is available without exposing it.
    /// </summary>
    bool IsConfigured(string provider);
}
