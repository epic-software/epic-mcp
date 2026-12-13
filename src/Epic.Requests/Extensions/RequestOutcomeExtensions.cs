using Epic.Mcp;

namespace Epic.Requests;

/// <summary>
/// Extends <see cref="RequestOutcome"/> with the name of an outcome and the write outcome that a failed tool call
/// states for it.
/// </summary>
public static class RequestOutcomeExtensions
{
    /// <summary>
    /// Gets the name of an outcome as a receipt and a log line carry it.
    /// </summary>
    /// <param name="outcome">The outcome.</param>
    /// <returns>The name in lower snake case, such as <c>already_applied</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outcome"/> is not a member of the list.</exception>
    public static string Name(this RequestOutcome outcome) => outcome switch
    {
        RequestOutcome.Applied => "applied",
        RequestOutcome.AlreadyApplied => "already_applied",
        RequestOutcome.Accepted => "accepted",
        RequestOutcome.Rejected => "rejected",
        RequestOutcome.NotCommitted => "not_committed",
        RequestOutcome.Unknown => "unknown",
        RequestOutcome.PartlyApplied => "partly_applied",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome))
    };

    /// <summary>
    /// Gets the write outcome that the metadata of a failed call states for a refused request.
    /// </summary>
    /// <param name="outcome">The outcome of a request that did not succeed.</param>
    /// <returns>The write outcome.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outcome"/> is the outcome of a success.</exception>
    internal static WriteOutcome ToWriteOutcome(this RequestOutcome outcome) => outcome switch
    {
        RequestOutcome.Rejected => WriteOutcome.Rejected,
        RequestOutcome.NotCommitted => WriteOutcome.NotCommitted,
        RequestOutcome.Unknown => WriteOutcome.Unknown,
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), "A request that succeeded states no write outcome.")
    };
}
