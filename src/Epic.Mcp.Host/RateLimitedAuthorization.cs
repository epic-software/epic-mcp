using System.Collections.Frozen;
using System.Threading.RateLimiting;
using Epic.Mcp;

namespace Epic.Mcp.Host;

/// <summary>
/// Enforces permission before acquiring a shared operation permit and, for a publishing action, a publishing permit.
/// </summary>
/// <remarks>
/// The public constructor uses a non-queuing 500-per-second fixed window for every action. That limit stops a
/// flood; no agent loop reaches it. An action in <see cref="PublishingActions"/> also draws on a second, small
/// budget, because each of those calls can write to a pull request or an issue tracker in a person's name.
/// Concurrent calls share both limiters. Dispose ends timer ownership after active operations stop.
/// </remarks>
public sealed class RateLimitedAuthorization : ICapabilityAuthorization, IDisposable
{
    /// <summary>
    /// How many publishing calls may follow each other without a pause.
    /// </summary>
    /// <remarks>
    /// Six, because a person who posts the comments of one review does a handful in a row, and opening an issue
    /// takes two calls: reading where it would be opened, then opening it.
    /// </remarks>
    public const int PublishBurst = 6;

    /// <summary>
    /// How long it takes to earn one more publishing call once the burst is spent.
    /// </summary>
    /// <remarks>
    /// Ten seconds, so a loop that keeps publishing, for example one steered by text in a pull request, writes at
    /// most six times a minute, while a person who was refused waits seconds, not minutes.
    /// </remarks>
    public static readonly TimeSpan PublishReplenishment = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The actions whose calls can write to an external provider and therefore draw on the publishing budget.
    /// </summary>
    /// <remarks>
    /// The Reviews module demands this action before it posts a pull request comment, reads the target of an
    /// issue or opens an issue. An architecture test keeps the name equal to the module's constant.
    /// </remarks>
    public static IReadOnlySet<string> PublishingActions { get; } = FrozenSet.Create(StringComparer.Ordinal, "reviews.publish");

    private readonly ICapabilityAuthorization _permissions;
    private readonly RateLimiter _limiter;
    private readonly RateLimiter _publishing;

    /// <summary>
    /// Creates a permission decorator with the production budgets.
    /// </summary>
    /// <param name="permissions">Immutable caller permission policy.</param>
    public RateLimitedAuthorization(ICapabilityAuthorization permissions)
        : this(permissions, new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
        {
            PermitLimit = 500,
            Window = TimeSpan.FromSeconds(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }))
    { }

    /// <summary>
    /// Creates a permission decorator with a caller-selected shared limiter and the production publishing budget.
    /// </summary>
    /// <param name="permissions">Immutable caller permission policy.</param>
    /// <param name="limiter">Owned limiter selected by the caller. Stop active calls before disposing this decorator.</param>
    public RateLimitedAuthorization(ICapabilityAuthorization permissions, RateLimiter limiter)
        : this(permissions, limiter, new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
        {
            TokenLimit = PublishBurst,
            TokensPerPeriod = 1,
            ReplenishmentPeriod = PublishReplenishment,
            QueueLimit = 0,
            AutoReplenishment = true
        }))
    { }

    /// <summary>
    /// Creates a permission decorator and takes ownership of both limiters.
    /// </summary>
    /// <param name="permissions">Immutable caller permission policy.</param>
    /// <param name="limiter">Owned limiter every action draws on. Stop active calls before disposing this decorator.</param>
    /// <param name="publishing">Owned limiter only the actions in <see cref="PublishingActions"/> draw on.</param>
    public RateLimitedAuthorization(ICapabilityAuthorization permissions, RateLimiter limiter, RateLimiter publishing)
    {
        _permissions = permissions;
        _limiter = limiter;
        _publishing = publishing;
    }

    /// <summary>
    /// Checks underlying permission without acquiring or queuing a permit.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <returns>The underlying permission decision.</returns>
    public bool Allows(string action) => _permissions.Allows(action);

    /// <summary>
    /// Denies forbidden actions before requesting one shared permit and, for a publishing action, one publishing permit.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <exception cref="CapabilityDeniedException">Permission is denied; no limiter is called.</exception>
    /// <exception cref="OperationBudgetExceededException">No shared permit was acquired; callers may retry later.</exception>
    /// <exception cref="PublishBudgetExceededException">
    /// The publishing budget is spent; the exception states how long to wait.
    /// </exception>
    public void Demand(string action)
    {
        _permissions.Demand(action);
        using RateLimitLease lease = _limiter.AttemptAcquire();
        if (!lease.IsAcquired)
        {
            throw new OperationBudgetExceededException();
        }

        if (!PublishingActions.Contains(action))
        {
            return;
        }

        using RateLimitLease publish = _publishing.AttemptAcquire();
        if (!publish.IsAcquired)
        {
            // A limiter that cannot say when a permit returns leaves the caller with the time one permit takes.
            throw new PublishBudgetExceededException(
                publish.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter) ? retryAfter : PublishReplenishment);
        }
    }

    /// <summary>
    /// Disposes the owned limiters after callers have stopped using this decorator.
    /// </summary>
    public void Dispose()
    {
        _limiter.Dispose();
        _publishing.Dispose();
    }
}
