using Epic.Reviews.Contracts;
using Epic.Reviews.Domain.Flag;

namespace Epic.Reviews;

/// <summary>
/// Publishes stable vocabulary without depending on domain member names.
/// </summary>
internal static class ReviewMapping
{
    /// <summary>
    /// Preserves original committed decision provenance for every caller.
    /// </summary>
    internal static FlagDecisionReceipt Receipt(string flagId, FlagDecision decision) => new(flagId,
        decision.FindingId is null ? FlagVerdict.Dismissed : FlagVerdict.Accepted,
        decision.FindingId?.Value, decision.DecidedBy, decision.DecidedAt);

}
