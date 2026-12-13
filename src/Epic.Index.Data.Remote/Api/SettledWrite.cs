using Epic.Mcp;

namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// What a failure answer of the host settles about the write that it answers.
/// </summary>
/// <remarks>
/// <para>
/// This is the one place with the rule of the contract on a stated outcome. The failures of the first slice and those
/// of the operations beyond it are worded apart, and both take what they say of a write from here.
/// </para>
/// <para>
/// A host is believed only with the statuses with which the contract lets it state an outcome: 404 and 409 of an
/// upload, and 429 and 500 and higher of every write. An outcome with another status is not the statement of a host
/// that looked for an earlier send. A caller that believed it would let go of an upload that an earlier send may have
/// stored, and with it of the ID that finds that upload again.
/// </para>
/// </remarks>
/// <param name="Outcome">
/// The outcome that the host stated where the contract lets it, or <see langword="null"/>. Without one a refusal says
/// of its own attempt alone that it stored nothing, and leaves an earlier send as it was.
/// </param>
/// <param name="IsUnknown">True when the answer leaves open whether this attempt was stored.</param>
internal readonly record struct SettledWrite(WriteOutcome? Outcome, bool IsUnknown)
{
    /// <summary>
    /// Gets whether the host says that neither this attempt nor an earlier send of the same write is stored.
    /// </summary>
    internal bool IsNotCommitted => Outcome == WriteOutcome.NotCommitted;

    /// <summary>
    /// Reads what an answer settles.
    /// </summary>
    /// <param name="status">The status of the answer, which is not the one of a success.</param>
    /// <param name="call">The kind of the call. A read stores nothing, so nothing is settled by the failure of one.</param>
    /// <param name="stated">What the answer holds as its outcome, or <see langword="null"/>. It comes from the host.</param>
    /// <returns>What the answer settles.</returns>
    internal static SettledWrite Of(int status, IndexApiCall call, string? stated)
    {
        if (call == IndexApiCall.Read)
        {
            return default;
        }

        WriteOutcome? outcome = !MayStateAnOutcome(status, call) ? null : stated switch
        {
            nameof(WriteOutcome.Rejected) => WriteOutcome.Rejected,
            nameof(WriteOutcome.NotCommitted) => WriteOutcome.NotCommitted,
            _ => null
        };
        // With a success status other than the one the contract names, the host did something and local Epic cannot
        // tell what. After a failure of the host itself only its word says that the write is not stored.
        return new(outcome, status is >= 200 and < 300 || (status >= 500 && outcome is null));
    }

    private static bool MayStateAnOutcome(int status, IndexApiCall call) => status switch
    {
        404 or 409 => call == IndexApiCall.Upload,
        429 or >= 500 => true,
        _ => false
    };
}
