namespace Epic.Reviews.Domain;

/// <summary>
/// Retains claim assessment without inventing assessment outcomes.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Authored text is retained without normalization.</remarks>
public sealed record ClaimAssessment
{
    /// <summary>
    /// Nonblank authored assessment; detailed schema remains open.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Retains a nonblank authored assessment without interpreting its conclusion.
    /// </summary>
    /// <param name="text">Nonblank authored assessment; detailed schema remains open.</param>
    /// <exception cref="ReviewRuleException">The assessment text is null or blank.</exception>
    public ClaimAssessment(string text)
    {
        Text = DomainGuard.Text(text, nameof(text));

    }
}
