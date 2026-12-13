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
/// <param name="burst">How many sharing calls may follow each other once the budget is whole again. One when the budget does not say.</param>
/// <param name="replenishment">How long one more sharing call takes to earn. Zero when the budget does not say.</param>
public sealed class ShareBudgetExceededException(TimeSpan retryAfter, int burst = 1, TimeSpan replenishment = default)
    : McpException(Describe(retryAfter)), IBudgetRefusal
{
    /// <summary>
    /// Gets how many sharing calls may follow each other once the budget is whole again. A caller with more than one call
    /// left can tell from it how long to wait for the next ones together.
    /// </summary>
    public int Burst { get; } = burst;

    /// <summary>
    /// Gets how long one more sharing call takes to earn, or zero when the budget did not say.
    /// </summary>
    public TimeSpan Replenishment { get; } = replenishment;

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
