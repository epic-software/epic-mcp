namespace Epic.Labs.Findings.Domain.Base;

/// <summary>
/// Explains one causal step and optionally cites an excerpt in the same revision.
/// </summary>
public sealed record ChainOfEventsStep
{
    /// <summary>
    /// Preserves the authored explanation.
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Identifies supporting code evidence when the author supplies it.
    /// </summary>
    public string? CodeExcerptId { get; }

    /// <summary>
    /// Captures the explanation and optional evidence identity.
    /// </summary>
    public ChainOfEventsStep(string description, string? codeExcerptId = null)
    {
        Description = DomainGuard.Text(description, nameof(description));
        CodeExcerptId = codeExcerptId is null ? null : DomainGuard.Text(codeExcerptId, nameof(codeExcerptId));
    }
}
