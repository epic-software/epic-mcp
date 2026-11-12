namespace Epic.Labs.Reviews.Domain.PullRequests;

/// <summary>
/// Pins a provider repository identity independently of checkout names and remote URLs.
/// </summary>
public sealed record PullRequestRepository(string Provider, string Organization, string NativeRepositoryId)
{
    /// <summary>Preserves the provider that owns the native identity.</summary>
    public string Provider { get; } = DomainGuard.Text(Provider, nameof(Provider));
    /// <summary>Retains the organization scope of the native identity.</summary>
    public string Organization { get; } = DomainGuard.Text(Organization, nameof(Organization));
    /// <summary>Retains the exact provider repository identifier.</summary>
    public string NativeRepositoryId { get; } = DomainGuard.Text(NativeRepositoryId, nameof(NativeRepositoryId));
}
