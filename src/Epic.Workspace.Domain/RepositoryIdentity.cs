namespace Epic.Workspace.Domain;

/// <summary>
/// Pins a provider repository identity independently of checkout names and remote URLs.
/// </summary>
/// <param name="Provider">The nonblank provider name.</param>
/// <param name="Organization">The nonblank provider organization scope.</param>
/// <param name="NativeRepositoryId">The nonblank native repository identity.</param>
/// <exception cref="ArgumentException">A required component is null or blank.</exception>
/// <remarks>Values are retained verbatim and compared ordinally. Provider-specific canonicalization belongs to the caller.</remarks>
public sealed record RepositoryIdentity(string Provider, string Organization, string NativeRepositoryId)
{
    /// <summary>
    /// Preserves the provider that owns the native identity.
    /// </summary>
    public string Provider { get; } = RequiredText(Provider, nameof(Provider));
    /// <summary>
    /// Retains the organization scope of the native identity.
    /// </summary>
    public string Organization { get; } = RequiredText(Organization, nameof(Organization));
    /// <summary>
    /// Retains the exact provider repository identifier.
    /// </summary>
    public string NativeRepositoryId { get; } = RequiredText(NativeRepositoryId, nameof(NativeRepositoryId));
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

    private static string RequiredText(string value, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameter);
        return value;
    }
}
