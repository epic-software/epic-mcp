using System.Globalization;
using ModelContextProtocol;

namespace Epic.Mcp;

/// <summary>
/// Signals that the budget for writes to an external provider has no permit left for this call.
/// </summary>
/// <remarks>
/// Separate from <see cref="OperationBudgetExceededException"/>, whose shared budget no agent loop reaches: this
/// one bounds how fast comments and issues can be published in a person's name. Derives from
/// <see cref="McpException"/> so the SDK forwards the message, which says how long to wait, to the MCP client.
/// </remarks>
/// <param name="retryAfter">How long the caller has to wait before the next publishing call can succeed.</param>
public sealed class PublishBudgetExceededException(TimeSpan retryAfter) : McpException(Describe(retryAfter)), IBudgetRefusal
{
    /// <summary>
    /// States how long the caller has to wait before the next publishing call can succeed.
    /// </summary>
    public TimeSpan RetryAfter { get; } = retryAfter;

    private static string Describe(TimeSpan retryAfter)
    {
        // A fraction of a second is rounded up so a caller that waits the stated time is never early.
        long seconds = Math.Max(1, (long)Math.Ceiling(retryAfter.TotalSeconds));
        return string.Create(CultureInfo.InvariantCulture,
            $"Publishing limit reached. Nothing was published. Wait {seconds} second{(seconds == 1 ? "" : "s")}, then repeat the call with the same arguments.");
    }
}
