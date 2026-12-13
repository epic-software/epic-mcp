using Epic.Mcp;

namespace Epic.Requests;

/// <summary>
/// States what a request settled about the write it asked for.
/// </summary>
public enum RequestOutcome
{
    /// <summary>
    /// Committed by this call.
    /// </summary>
    Applied,

    /// <summary>
    /// A repeat of a request that committed earlier. The receipt names the effects of the first call.
    /// </summary>
    AlreadyApplied,

    /// <summary>
    /// Stored and accepted, and not finished. The receipt names the operation that finishes it.
    /// </summary>
    Accepted,

    /// <summary>
    /// Refused before it could commit. It says nothing about an earlier send of the same request.
    /// </summary>
    Rejected,

    /// <summary>
    /// Did not commit, and no earlier send of it did.
    /// </summary>
    NotCommitted,

    /// <summary>
    /// May or may not have committed. The caller sends the request again with the same request ID.
    /// </summary>
    Unknown,

    /// <summary>
    /// Some steps committed and the others did not, for a request that writes in more than one commit. The receipt
    /// names what committed and says what stopped the rest. Nothing is undone.
    /// </summary>
    PartlyApplied
}

/// <summary>
/// Holds the name of each outcome and its relation to the write outcome that a failed tool call states.
/// </summary>
public static class RequestOutcomes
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

    /// <summary>
    /// Gets the outcome of a request that failed with a stated write outcome.
    /// </summary>
    /// <param name="outcome">The write outcome of the failure.</param>
    /// <returns>The outcome of the request.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outcome"/> is not a known write outcome.</exception>
    internal static RequestOutcome Of(WriteOutcome outcome) => outcome switch
    {
        WriteOutcome.Rejected => RequestOutcome.Rejected,
        WriteOutcome.NotCommitted => RequestOutcome.NotCommitted,
        WriteOutcome.Unknown => RequestOutcome.Unknown,
        _ => throw new ArgumentOutOfRangeException(nameof(outcome))
    };
}
