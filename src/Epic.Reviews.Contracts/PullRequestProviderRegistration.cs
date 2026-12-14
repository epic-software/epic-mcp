using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Reviews.Contracts;

/// <summary>
/// Routes by origin before creating a provider's pull request services.
/// </summary>
/// <remarks>
/// A registration is safe to use from any thread. The services are created together on first use; when several
/// operations select the provider at the same moment, the factory may run more than once and one result is
/// kept. A factory that throws is asked again by the next operation.
/// </remarks>
public sealed class PullRequestProviderRegistration
{
    private readonly Lazy<(IPullRequestQueryService Queries, IPullRequestCommentService Comments)> _services;
    private readonly Lazy<IPullRequestHeadReader>? _heads;

    /// <summary>
    /// Registers services that the caller already owns.
    /// </summary>
    /// <param name="handlesOrigin">
    /// Tells whether a Git origin belongs to this provider. It reads no credentials and does not throw.
    /// </param>
    /// <param name="queries">The service that lists and reads pull requests.</param>
    /// <param name="comments">The service that writes pull request comments.</param>
    /// <param name="heads">The provider's optional detached-worktree head reader.</param>
    public PullRequestProviderRegistration(Func<string, bool> handlesOrigin, IPullRequestQueryService queries,
        IPullRequestCommentService comments, IPullRequestHeadReader? heads = null)
        : this(handlesOrigin, () => (queries, comments), heads is null ? null : () => heads)
    {
    }

    /// <summary>
    /// Defers provider activation until an operation selects it.
    /// </summary>
    /// <param name="handlesOrigin">
    /// Tells whether a Git origin belongs to this provider. It reads no credentials and does not throw.
    /// </param>
    /// <param name="create">Creates both services of the provider together. It may run more than once.</param>
    /// <param name="createHeads">A factory for the optional head reader. Availability can be read without invoking it.</param>
    public PullRequestProviderRegistration(Func<string, bool> handlesOrigin,
        Func<(IPullRequestQueryService Queries, IPullRequestCommentService Comments)> create, Func<IPullRequestHeadReader>? createHeads = null)
    {
        HandlesOrigin = handlesOrigin;
        _services = new(create, LazyThreadSafetyMode.PublicationOnly);
        _heads = createHeads is null ? null : new(createHeads, LazyThreadSafetyMode.PublicationOnly);
    }

    /// <summary>
    /// Selects the provider without activating its services.
    /// </summary>
    /// <value>The origin test that the registration was created with.</value>
    public Func<string, bool> HandlesOrigin { get; }

    /// <summary>
    /// Activates the selected provider for a pull request query.
    /// </summary>
    /// <value>The query service. The first read creates it, and an exception of its factory passes through.</value>
    public IPullRequestQueryService Queries => _services.Value.Queries;

    /// <summary>
    /// Activates the selected provider for a pull request comment.
    /// </summary>
    /// <value>The comment service. The first read creates it, and an exception of its factory passes through.</value>
    public IPullRequestCommentService Comments => _services.Value.Comments;

    /// <summary>Reports the configured capability without activating a provider.</summary>
    public bool CanReadHead => _heads is not null;

    /// <summary>Activates the selected provider's optional head reader.</summary>
    public IPullRequestHeadReader? Heads => _heads?.Value;
}
