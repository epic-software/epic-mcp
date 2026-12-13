using Epic.Mcp;

namespace Epic.Requests;

/// <summary>
/// Extends <see cref="WriteOutcome"/> with the outcome of the request that failed with it.
/// </summary>
internal static class WriteOutcomeExtensions
{
    /// <summary>
    /// Gets the outcome of a request that failed with a stated write outcome.
    /// </summary>
    /// <param name="outcome">The write outcome of the failure.</param>
    /// <returns>The outcome of the request.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outcome"/> is not a known write outcome.</exception>
    internal static RequestOutcome ToRequestOutcome(this WriteOutcome outcome) => outcome switch
    {
        WriteOutcome.Rejected => RequestOutcome.Rejected,
        WriteOutcome.NotCommitted => RequestOutcome.NotCommitted,
        WriteOutcome.Unknown => RequestOutcome.Unknown,
        _ => throw new ArgumentOutOfRangeException(nameof(outcome))
    };
}
