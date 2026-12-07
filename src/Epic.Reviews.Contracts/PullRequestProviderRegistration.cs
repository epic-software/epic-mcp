using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Reviews.Contracts;

/// <summary>
/// Routes by origin before creating a provider's pull request services.
/// </summary>
public sealed class PullRequestProviderRegistration
{
    private readonly Lazy<(IPullRequestQueryService Queries, IPullRequestCommentService Comments)> _services;

    /// <summary>
    /// Registers services that the caller already owns.
    /// </summary>
    public PullRequestProviderRegistration(Func<string, bool> handlesOrigin, IPullRequestQueryService queries,
        IPullRequestCommentService comments) : this(handlesOrigin, () => (queries, comments))
    {
    }

    /// <summary>
    /// Defers provider activation until an operation selects it.
    /// </summary>
    public PullRequestProviderRegistration(Func<string, bool> handlesOrigin,
        Func<(IPullRequestQueryService Queries, IPullRequestCommentService Comments)> create)
    {
        HandlesOrigin = handlesOrigin;
        _services = new(create, LazyThreadSafetyMode.PublicationOnly);
    }

    /// <summary>
    /// Selects the provider without activating its services.
    /// </summary>
    public Func<string, bool> HandlesOrigin { get; }

    /// <summary>
    /// Activates the selected provider for a pull request query.
    /// </summary>
    public IPullRequestQueryService Queries => _services.Value.Queries;

    /// <summary>
    /// Activates the selected provider for a pull request comment.
    /// </summary>
    public IPullRequestCommentService Comments => _services.Value.Comments;
}
