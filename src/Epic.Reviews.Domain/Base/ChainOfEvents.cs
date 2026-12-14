namespace Epic.Reviews.Domain.Base;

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
    /// Copies causal steps in their authored order without requiring a minimum step count.
    /// </summary>
    /// <param name="steps">Ordered authored steps.</param>
    /// <exception cref="ArgumentNullException">The sequence is null.</exception>
    /// <exception cref="ReviewRuleException">A step is null.</exception>
    public ChainOfEvents(IEnumerable<ChainOfEventsStep> steps)
    {
        Steps = new(steps);

    }
}
