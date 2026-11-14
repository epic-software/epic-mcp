using System.Threading.RateLimiting;
using Epic.Mcp;
using ModelContextProtocol;

namespace Epic.Mcp.Host;

/// <summary>
/// Enforces permission before acquiring a shared operation permit.
/// </summary>
/// <remarks>
/// The public constructor uses a non-queuing 500-per-second fixed window. Concurrent calls share one limiter. Dispose ends timer ownership after active operations stop.
/// </remarks>
public sealed class RateLimitedAuthorization : ICapabilityAuthorization, IDisposable
{
    private readonly ICapabilityAuthorization _permissions;
    private readonly RateLimiter _limiter;

    /// <summary>
    /// Creates a permission decorator and takes ownership of its limiter.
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
    /// Creates a permission decorator and takes ownership of its limiter.
    /// </summary>
    /// <param name="permissions">Immutable caller permission policy.</param>
    /// <param name="limiter">Owned limiter selected by the caller. Stop active calls before disposing this decorator.</param>
    public RateLimitedAuthorization(ICapabilityAuthorization permissions, RateLimiter limiter)
    {
        _permissions = permissions;
        _limiter = limiter;
    }
    /// <summary>
    /// Checks underlying permission without acquiring or queuing a permit.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <returns>The underlying permission decision.</returns>
    public bool Allows(string action) => _permissions.Allows(action);
    /// <summary>
    /// Denies forbidden actions before requesting exactly one synchronous permit.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <exception cref="UnauthorizedAccessException">Permission is denied; the limiter is not called.</exception>
    /// <exception cref="ModelContextProtocol.McpException">No permit was acquired; callers may retry later.</exception>
    public void Demand(string action)
    {
        _permissions.Demand(action);
        using RateLimitLease lease = _limiter.AttemptAcquire();
        if (!lease.IsAcquired)
        {
            throw new McpException("Request limit exceeded. Retry later.");
        }
    }
    /// <summary>
    /// Disposes the owned limiter after callers have stopped using this decorator.
    /// </summary>
    public void Dispose() => _limiter.Dispose();
}
