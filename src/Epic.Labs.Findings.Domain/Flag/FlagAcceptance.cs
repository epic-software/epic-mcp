namespace Epic.Labs.Findings.Domain.Flag;

/// <summary>
/// Carries the two local states that an application must save atomically before acknowledging acceptance.
/// </summary>
/// <remarks>InitialFinding is creation intent, not a query for the latest persisted Finding. Replays must reconcile authoritative storage.</remarks>
public sealed record FlagAcceptance
{
    /// <summary>
    /// Preserves the observation and its terminal decision.
    /// </summary>
    public Flag Flag { get; }
    /// <summary>
    /// Establishes a separate concern pinned to the exact accepted revision.
    /// </summary>
    public Finding InitialFinding { get; }

    /// <summary>
    /// Restricts paired output to the Flag acceptance transition.
    /// </summary>
    /// <param name="flag">Validated terminal accepted state.</param>
    /// <param name="initialFinding">Initial concern derived from the exact accepted evidence.</param>
    internal FlagAcceptance(Flag flag, Finding initialFinding) { Flag = flag; InitialFinding = initialFinding; }
}
