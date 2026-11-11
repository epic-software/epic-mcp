namespace Epic.Labs.Findings.Domain.Base;

/// <summary>
/// Retains a causal explanation without treating it as an event journal.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Authored text is retained without normalization.</remarks>
public sealed record ChainOfEvents
{
    /// <summary>
    /// Keeps steps in the authored order.
    /// </summary>
    public EvidenceList<ChainOfEventsStep> Steps { get; }

    /// <summary>
    /// Preserves supplied facts and rejects structurally incomplete input.
    /// </summary>
    /// <param name="steps">Ordered authored steps.</param>
    /// <exception cref="ArgumentException">A required value is absent or related source values disagree.</exception>
    public ChainOfEvents(IEnumerable<ChainOfEventsStep> steps)
    {
        Steps = new(steps);

    }
}
