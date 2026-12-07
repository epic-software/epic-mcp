using Epic.Reviews.Contracts.Issues;

namespace Epic.Reviews.Contracts;

/// <summary>
/// Routes by origin before creating a provider's issue service.
/// </summary>
/// <remarks>
/// A registration is safe to use from any thread. The service is created on first use; when several operations
/// select the provider at the same moment, the factory may run more than once and one result is kept. A factory
/// that throws is asked again by the next operation.
/// </remarks>
public sealed class IssueProviderRegistration
{
    private readonly Lazy<IRepositoryIssueService> _issues;

    /// <summary>
    /// Registers an issue service that the caller already owns.
    /// </summary>
    /// <param name="handlesOrigin">
    /// Tells whether a Git origin belongs to this provider. It reads no credentials and does not throw.
    /// </param>
    /// <param name="issues">The issue service of the provider.</param>
    public IssueProviderRegistration(Func<string, bool> handlesOrigin, IRepositoryIssueService issues)
        : this(handlesOrigin, () => issues)
    {
    }

    /// <summary>
    /// Defers provider activation until an issue operation selects it.
    /// </summary>
    /// <param name="handlesOrigin">
    /// Tells whether a Git origin belongs to this provider. It reads no credentials and does not throw.
    /// </param>
    /// <param name="create">Creates the issue service of the provider. It may run more than once.</param>
    public IssueProviderRegistration(Func<string, bool> handlesOrigin, Func<IRepositoryIssueService> create)
    {
        HandlesOrigin = handlesOrigin;
        _issues = new(create, LazyThreadSafetyMode.PublicationOnly);
    }

    /// <summary>
    /// Selects the provider without activating its issue service.
    /// </summary>
    /// <value>The origin test that the registration was created with.</value>
    public Func<string, bool> HandlesOrigin { get; }

    /// <summary>
    /// Activates the issue service for the selected provider.
    /// </summary>
    /// <value>The issue service. The first read creates it, and an exception of its factory passes through.</value>
    public IRepositoryIssueService Issues => _issues.Value;
}
