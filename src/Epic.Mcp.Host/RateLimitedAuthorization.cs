using System.Collections.Frozen;
using System.Threading.RateLimiting;
using Epic.Mcp;
using Epic.Requests;

namespace Epic.Mcp.Host;

/// <summary>
/// Enforces permission before acquiring a shared operation permit and, for an action with a budget of its own, a
/// permit of that budget.
/// </summary>
/// <remarks>
/// The public constructor uses a non-queuing 500-per-second fixed window for every action. That limit stops a
/// flood; no agent loop reaches it. An action in <see cref="PublishingActions"/> also draws on a second, small
/// budget, because each of those calls can write to a pull request or an issue tracker in a person's name. An
/// action in <see cref="SharingActions"/> draws on a third, because each of those calls can store a document
/// where other people read it. Concurrent calls share the limiters. Dispose ends timer ownership after active
/// operations stop.
/// <para>
/// A typed request draws in two places. Its permission step takes the permit of the shared limit, through
/// <see cref="Demand(string, string, CapabilityContext)"/>. The budget of its effect is drawn later, by
/// <see cref="Charge"/>, inside the write and only for a request that is new, so a request that its contract
/// refuses and a repeat cost nothing of that budget. A limiter cannot take a draw back, so a write that fails after
/// the draw has spent it.
/// </para>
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

    /// <summary>
    /// How many sharing calls may follow each other without a pause.
    /// </summary>
    /// <remarks>
    /// Twenty, because a person who fills an index on a host creates the index and a folder and then uploads the
    /// documents of that folder in a row.
    /// </remarks>
    public const int ShareBurst = 20;

    /// <summary>
    /// How long it takes to earn one more sharing call once the burst is spent.
    /// </summary>
    /// <remarks>
    /// Three seconds, so a loop that keeps writing to a host, for example one steered by text in a document it
    /// read, stores at most twenty times a minute where other people read it, while a person who was refused
    /// waits seconds, not minutes. The budget bounds the rate of such a loop and not its first twenty calls.
    /// </remarks>
    public static readonly TimeSpan ShareReplenishment = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The actions whose calls can store data where other people read it and therefore draw on the sharing budget.
    /// </summary>
    /// <remarks>
    /// The Index module demands this action before it writes to the indexes on a host. An architecture test keeps
    /// the name equal to the module's constant.
    /// </remarks>
    public static IReadOnlySet<string> SharingActions { get; } = FrozenSet.Create(StringComparer.Ordinal, "index.share");

    private readonly ICapabilityAuthorization _permissions;
    private readonly RateLimiter _limiter;
    private readonly ActionBudget[] _budgets;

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
    /// Creates a permission decorator with a caller-selected shared limiter and the production budgets for
    /// publishing and sharing.
    /// </summary>
    /// <param name="permissions">Immutable caller permission policy.</param>
    /// <param name="limiter">Owned limiter selected by the caller. Stop active calls before disposing this decorator.</param>
    public RateLimitedAuthorization(ICapabilityAuthorization permissions, RateLimiter limiter)
        : this(permissions, limiter, Bucket(PublishBurst, PublishReplenishment))
    { }

    /// <summary>
    /// Creates a permission decorator with caller-selected limiters for every action and for publishing, and the
    /// production budget for sharing.
    /// </summary>
    /// <param name="permissions">Immutable caller permission policy.</param>
    /// <param name="limiter">Owned limiter every action draws on. Stop active calls before disposing this decorator.</param>
    /// <param name="publishing">Owned limiter only the actions in <see cref="PublishingActions"/> draw on.</param>
    public RateLimitedAuthorization(ICapabilityAuthorization permissions, RateLimiter limiter, RateLimiter publishing)
        : this(permissions, limiter, publishing, Bucket(ShareBurst, ShareReplenishment))
    { }

    /// <summary>
    /// Creates a permission decorator and takes ownership of the three limiters.
    /// </summary>
    /// <param name="permissions">Immutable caller permission policy.</param>
    /// <param name="limiter">Owned limiter every action draws on. Stop active calls before disposing this decorator.</param>
    /// <param name="publishing">Owned limiter only the actions in <see cref="PublishingActions"/> draw on.</param>
    /// <param name="sharing">Owned limiter only the actions in <see cref="SharingActions"/> draw on.</param>
    public RateLimitedAuthorization(ICapabilityAuthorization permissions, RateLimiter limiter, RateLimiter publishing, RateLimiter sharing)
    {
        _permissions = permissions;
        _limiter = limiter;
        _budgets =
        [
            new(PublishingActions, publishing, PublishReplenishment, static wait => new PublishBudgetExceededException(wait)),
            new(SharingActions, sharing, ShareReplenishment, static wait => new ShareBudgetExceededException(wait))
        ];
    }

    /// <summary>
    /// Checks underlying permission without acquiring or queuing a permit.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <returns>The underlying permission decision.</returns>
    public bool Allows(string action) => _permissions.Allows(action);

    /// <summary>
    /// Denies forbidden actions before requesting one shared permit and, for an action with a budget of its own,
    /// one permit of that budget.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <exception cref="CapabilityDeniedException">Permission is denied; no limiter is called.</exception>
    /// <exception cref="OperationBudgetExceededException">No shared permit was acquired; callers may retry later.</exception>
    /// <exception cref="PublishBudgetExceededException">
    /// The publishing budget is spent; the exception states how long to wait.
    /// </exception>
    /// <exception cref="ShareBudgetExceededException">
    /// The sharing budget is spent; the exception states how long to wait.
    /// </exception>
    public void Demand(string action)
    {
        _permissions.Demand(action);
        using RateLimitLease lease = _limiter.AttemptAcquire();
        if (!lease.IsAcquired)
        {
            throw new OperationBudgetExceededException();
        }

        foreach (ActionBudget budget in _budgets)
        {
            if (budget.Actions.Contains(action))
            {
                budget.Draw();
            }
        }
    }

    /// <summary>
    /// Checks underlying permission for one target without acquiring or queuing a permit.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <param name="target">The address the action would act on.</param>
    /// <param name="context">The request type, the kind of installation and the door.</param>
    /// <returns>The underlying permission decision.</returns>
    public bool Allows(string action, string target, CapabilityContext context) => _permissions.Allows(action, target, context);

    /// <summary>
    /// Denies a forbidden action of a typed request before requesting one shared permit. The budget of the effect
    /// is not drawn here.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <param name="target">The address the action acts on.</param>
    /// <param name="context">The request type, the kind of installation and the door.</param>
    /// <exception cref="CapabilityDeniedException">Permission is denied; no limiter is called.</exception>
    /// <exception cref="OperationBudgetExceededException">No shared permit was acquired; callers may retry later.</exception>
    public void Demand(string action, string target, CapabilityContext context)
    {
        _permissions.Demand(action, target, context);
        using RateLimitLease lease = _limiter.AttemptAcquire();
        if (!lease.IsAcquired)
        {
            throw new OperationBudgetExceededException();
        }
    }

    /// <summary>
    /// Draws the budget of the effect for an action that has one, for a typed request that is new.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <param name="target">The address the action acts on.</param>
    /// <param name="context">The request type, the kind of installation and the door.</param>
    /// <exception cref="PublishBudgetExceededException">
    /// The publishing budget is spent; the exception states how long to wait.
    /// </exception>
    /// <exception cref="ShareBudgetExceededException">
    /// The sharing budget is spent; the exception states how long to wait.
    /// </exception>
    public void Charge(string action, string target, CapabilityContext context)
    {
        foreach (ActionBudget budget in _budgets)
        {
            if (budget.Actions.Contains(action))
            {
                budget.Draw();
            }
        }
    }

    /// <summary>
    /// Disposes the owned limiters after callers have stopped using this decorator.
    /// </summary>
    public void Dispose()
    {
        _limiter.Dispose();
        foreach (ActionBudget budget in _budgets)
        {
            budget.Limiter.Dispose();
        }
    }

    private static TokenBucketRateLimiter Bucket(int burst, TimeSpan replenishment) => new(new TokenBucketRateLimiterOptions
    {
        TokenLimit = burst,
        TokensPerPeriod = 1,
        ReplenishmentPeriod = replenishment,
        QueueLimit = 0,
        AutoReplenishment = true
    });

    /// <summary>
    /// Holds the small budget that the calls of some actions draw on, next to the limiter of every action.
    /// </summary>
    /// <param name="Actions">The actions that draw on the budget.</param>
    /// <param name="Limiter">The owned limiter that grants the permits.</param>
    /// <param name="Replenishment">How long one more permit takes once the budget is spent.</param>
    /// <param name="Refusal">Builds the refusal from the time the caller has to wait.</param>
    private sealed record ActionBudget(IReadOnlySet<string> Actions, RateLimiter Limiter, TimeSpan Replenishment, Func<TimeSpan, Exception> Refusal)
    {
        /// <summary>
        /// Takes one permit or refuses with the time to wait.
        /// </summary>
        internal void Draw()
        {
            using RateLimitLease permit = Limiter.AttemptAcquire();
            if (!permit.IsAcquired)
            {
                // A limiter that cannot say when a permit returns leaves the caller with the time one permit takes.
                throw Refusal(permit.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter) ? retryAfter : Replenishment);
            }
        }
    }
}
