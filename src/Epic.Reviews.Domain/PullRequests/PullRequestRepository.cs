namespace Epic.Reviews.Domain.PullRequests;

/// <summary>
/// Pins a provider repository identity independently of checkout names and remote URLs.
/// </summary>
/// <param name="Provider">A nonblank provider name, retained verbatim.</param>
/// <param name="Organization">A nonblank organization scope, retained verbatim.</param>
/// <param name="NativeRepositoryId">A nonblank provider identity, retained verbatim.</param>
/// <exception cref="ReviewRuleException">A required identity component is null or blank.</exception>
/// <remarks>Equality is ordinal. Provider-specific canonicalization belongs to the admission layer.</remarks>
public sealed record PullRequestRepository(string Provider, string Organization, string NativeRepositoryId)
{
    /// <summary>
    /// Preserves the provider that owns the native identity.
    /// </summary>
    public string Provider { get; } = DomainGuard.Text(Provider, nameof(Provider));
    /// <summary>
    /// Retains the organization scope of the native identity.
    /// </summary>
    public string Organization { get; } = DomainGuard.Text(Organization, nameof(Organization));
    /// <summary>
    /// Retains the exact provider repository identifier.
    /// </summary>
    public string NativeRepositoryId { get; } = DomainGuard.Text(NativeRepositoryId, nameof(NativeRepositoryId));
}
