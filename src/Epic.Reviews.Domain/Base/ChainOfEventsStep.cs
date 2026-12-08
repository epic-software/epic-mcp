namespace Epic.Reviews.Domain.Base;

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
    /// <param name="description">Nonblank explanation, retained verbatim.</param>
    /// <param name="codeExcerptId">A nonblank excerpt ID, or null when this step has no code citation.</param>
    /// <exception cref="ArgumentNullException">The description is null.</exception>
    /// <exception cref="ReviewRuleException">The description or a supplied excerpt ID is blank.</exception>
    /// <remarks><see cref="ConcernContent"/> checks that a cited excerpt belongs to the same revision.</remarks>
    public ChainOfEventsStep(string description, string? codeExcerptId = null)
    {
        Description = DomainGuard.Text(description, nameof(description));
        CodeExcerptId = codeExcerptId is null ? null : DomainGuard.Text(codeExcerptId, nameof(codeExcerptId));
    }
}
