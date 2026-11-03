namespace Epic.Domain.Reviews;

/// <summary>
/// Retains a causal explanation without treating it as an event journal.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Authored text is retained without normalization.</remarks>
public sealed record ChainOfEvents
{
    /// <summary>
    /// Nonblank authored narrative; detailed step schema remains open.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Preserves supplied facts and rejects structurally incomplete input.
    /// </summary>
    /// <param name="text">Nonblank authored narrative; detailed step schema remains open.</param>
    /// <exception cref="ArgumentException">A required value is absent or related source values disagree.</exception>
    public ChainOfEvents(string text)
    {
        Text = DomainGuard.Text(text, nameof(text));

    }
}
