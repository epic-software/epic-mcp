using Epic.Reviews.Contracts.Issues;

namespace Epic.Reviews.Contracts;

/// <summary>
/// Routes by origin before creating a provider's issue service.
/// </summary>
public sealed class IssueProviderRegistration
{
    private readonly Lazy<IRepositoryIssueService> _issues;

    /// <summary>
    /// Registers an issue service that the caller already owns.
    /// </summary>
    public IssueProviderRegistration(Func<string, bool> handlesOrigin, IRepositoryIssueService issues)
        : this(handlesOrigin, () => issues)
    {
    }

    /// <summary>
    /// Defers provider activation until an issue operation selects it.
    /// </summary>
    public IssueProviderRegistration(Func<string, bool> handlesOrigin, Func<IRepositoryIssueService> create)
    {
        HandlesOrigin = handlesOrigin;
        _issues = new(create, LazyThreadSafetyMode.PublicationOnly);
    }

    /// <summary>
    /// Selects the provider without activating its issue service.
    /// </summary>
    public Func<string, bool> HandlesOrigin { get; }

    /// <summary>
    /// Activates the issue service for the selected provider.
    /// </summary>
    public IRepositoryIssueService Issues => _issues.Value;
}
