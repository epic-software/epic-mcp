using System.Globalization;
using ModelContextProtocol;

namespace Epic.Mcp;

/// <summary>
/// Signals that the budget for writes to shared storage has no permit left for this call.
/// </summary>
/// <remarks>
/// Separate from <see cref="OperationBudgetExceededException"/>, whose shared budget no agent loop reaches, and from
/// <see cref="PublishBudgetExceededException"/>, which bounds comments and issues at a provider: this one bounds how
/// fast documents can be stored, in a person's name, where other people read them. Derives from
/// <see cref="McpException"/> so the SDK forwards the message, which says how long to wait, to the MCP client.
/// </remarks>
/// <param name="retryAfter">How long the caller has to wait before the next sharing call can succeed.</param>
public sealed class ShareBudgetExceededException(TimeSpan retryAfter) : McpException(Describe(retryAfter)), IBudgetRefusal
{
    /// <summary>
    /// States how long the caller has to wait before the next sharing call can succeed.
    /// </summary>
    /// <value>The wait as the budget reported it, before it is rounded up for the message.</value>
    public TimeSpan RetryAfter { get; } = retryAfter;

    private static string Describe(TimeSpan retryAfter)
    {
        // A fraction of a second is rounded up so a caller that waits the stated time is never early.
        long seconds = Math.Max(1, (long)Math.Ceiling(retryAfter.TotalSeconds));
        return string.Create(CultureInfo.InvariantCulture,
            $"Sharing limit reached. Nothing was stored. Wait {seconds} second{(seconds == 1 ? "" : "s")}, then repeat the call with the same arguments.");
    }
}
