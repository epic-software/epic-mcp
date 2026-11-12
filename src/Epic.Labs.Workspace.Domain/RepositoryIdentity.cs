namespace Epic.Labs.Workspace.Domain;

/// <summary>
/// Pins a provider repository identity independently of checkout names and remote URLs.
/// </summary>
public sealed record RepositoryIdentity(string Provider, string Organization, string NativeRepositoryId)
{
    /// <summary>Preserves the provider that owns the native identity.</summary>
    public string Provider { get; } = RequiredText(Provider, nameof(Provider));
    /// <summary>Retains the organization scope of the native identity.</summary>
    public string Organization { get; } = RequiredText(Organization, nameof(Organization));
    /// <summary>Retains the exact provider repository identifier.</summary>
    public string NativeRepositoryId { get; } = RequiredText(NativeRepositoryId, nameof(NativeRepositoryId));
    private static string RequiredText(string value, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameter);
        return value;
    }
}
