namespace Epic.Labs.Findings.Domain.Flag;

/// <summary>
/// Retains a verdict's provenance and operation identity outside authored concern content.
/// </summary>
public sealed record FlagDecision
{
    /// <summary>
    /// Binds replay to the original decision.
    /// </summary>
    public OperationKey OperationKey { get; }
    /// <summary>
    /// Preserves explicitly supplied decision attribution.
    /// </summary>
    public string DecidedBy { get; }
    /// <summary>
    /// Preserves decision time and offset.
    /// </summary>
    public DateTimeOffset DecidedAt { get; }
    /// <summary>
    /// References the established concern only for acceptance.
    /// </summary>
    public FindingId? FindingId { get; }
    /// <summary>
    /// Pins the accepted artifact only for acceptance.
    /// </summary>
    public RevisionReference? AcceptedContentRevisionId { get; }
    /// <summary>
    /// Retains an optional dismissal explanation.
    /// </summary>
    public string? Reason { get; }

    /// <summary>
    /// Restricts decision construction to validated Flag transitions.
    /// </summary>
    /// <param name="operationKey">Validated original operation key.</param>
    /// <param name="decidedBy">Validated supplied attribution.</param>
    /// <param name="decidedAt">Validated decision time.</param>
    /// <param name="findingId">Established identity on acceptance; null on dismissal.</param>
    /// <param name="acceptedContentRevisionId">Pinned artifact on acceptance; null on dismissal.</param>
    /// <param name="reason">Optional exact dismissal reason.</param>
    internal FlagDecision(OperationKey operationKey, string decidedBy, DateTimeOffset decidedAt,
        FindingId? findingId, RevisionReference? acceptedContentRevisionId, string? reason)
    {
        OperationKey = operationKey; DecidedBy = decidedBy; DecidedAt = decidedAt;
        FindingId = findingId; AcceptedContentRevisionId = acceptedContentRevisionId; Reason = reason;
    }
}
