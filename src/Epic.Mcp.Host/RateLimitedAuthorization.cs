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
    private readonly ICapabilityAuthorization permissions;
    private readonly RateLimiter limiter;

    /// <summary>
    /// Creates a permission decorator and takes ownership of its limiter.
    /// </summary>
    /// <param name="permissions">Immutable caller permission policy.</param>
    public RateLimitedAuthorization(ICapabilityAuthorization permissions)
        : this(permissions, new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
    {
        PermitLimit = 500, Window = TimeSpan.FromSeconds(1), QueueLimit = 0, AutoReplenishment = true
    })) { }

    /// <summary>
    /// Creates a permission decorator and takes ownership of its limiter.
    /// </summary>
    /// <param name="permissions">Immutable caller permission policy.</param>
    /// <param name="limiter">Owned limiter; the internal constructor lets tests control the SDK invocation core without a clock race.</param>
    internal RateLimitedAuthorization(ICapabilityAuthorization permissions, RateLimiter limiter)
    {
        this.permissions = permissions;
        this.limiter = limiter;
    }
    /// <summary>
    /// Checks underlying permission without acquiring or queuing a permit.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <returns>The underlying permission decision.</returns>
    public bool Allows(string action) => permissions.Allows(action);
    /// <summary>
    /// Denies forbidden actions before requesting exactly one synchronous permit.
    /// </summary>
    /// <param name="action">Ordinal action identifier.</param>
    /// <exception cref="UnauthorizedAccessException">Permission is denied; the limiter is not called.</exception>
    /// <exception cref="ModelContextProtocol.McpException">No permit was acquired; callers may retry later.</exception>
    public void Demand(string action)
    {
        permissions.Demand(action);
        using var lease = limiter.AttemptAcquire();
        if (!lease.IsAcquired) throw new McpException("Request limit exceeded. Retry later.");
    }
    /// <summary>
    /// Disposes the owned limiter after callers have stopped using this decorator.
    /// </summary>
    public void Dispose() => limiter.Dispose();
}
