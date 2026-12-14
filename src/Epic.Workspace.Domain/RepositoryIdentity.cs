namespace Epic.Workspace.Domain;

/// <summary>
/// Pins a provider repository identity independently of checkout names and remote URLs.
/// </summary>
/// <param name="Provider">The nonblank provider name.</param>
/// <param name="Organization">The nonblank provider organization scope.</param>
/// <param name="NativeRepositoryId">The nonblank native repository identity.</param>
/// <exception cref="WorkspaceRuleException">A required component is null or blank.</exception>
/// <remarks>Values are retained verbatim and compared ordinally. Provider-specific canonicalization belongs to the caller.</remarks>
public sealed record RepositoryIdentity(string Provider, string Organization, string NativeRepositoryId)
{
    /// <summary>
    /// Preserves the provider that owns the native identity.
    /// </summary>
    public string Provider { get; } = WorkspaceGuard.Text(Provider, "A repository identity needs its provider.", nameof(Provider));
    /// <summary>
    /// Retains the organization scope of the native identity.
    /// </summary>
    public string Organization { get; } = WorkspaceGuard.Text(Organization, "A repository identity needs its provider organization.", nameof(Organization));
    /// <summary>
    /// Retains the exact provider repository identifier.
    /// </summary>
    public string NativeRepositoryId { get; } = WorkspaceGuard.Text(NativeRepositoryId, "A repository identity needs its native repository ID.", nameof(NativeRepositoryId));
    /// <summary>
    /// Compares the stable identity within a provider connection, where owner names may change.
    /// </summary>
    public bool HasSameNativeId(RepositoryIdentity? other) =>
        other is not null && HasSameNativeId(other.Provider, other.NativeRepositoryId);

    /// <summary>
    /// Compares the provider and native ID of an observed repository within the selected connection.
    /// </summary>
    public bool HasSameNativeId(string provider, string nativeRepositoryId) =>
        Provider == provider && NativeRepositoryId == nativeRepositoryId;
}
