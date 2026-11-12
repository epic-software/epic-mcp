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

    /// <summary>
    /// Maps retained historical labels onto the current display scale.
    /// </summary>
    internal static ReviewSeverity Severity(string value) => value.ToLowerInvariant() switch
    {
        "critical" => ReviewSeverity.Critical,
        "high" => ReviewSeverity.High,
        "low" => ReviewSeverity.Low,
        _ => ReviewSeverity.Medium
    };

}
