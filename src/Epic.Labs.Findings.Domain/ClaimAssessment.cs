namespace Epic.Labs.Findings.Domain;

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
    /// Preserves supplied facts and rejects structurally incomplete input.
    /// </summary>
    /// <param name="text">Nonblank authored assessment; detailed schema remains open.</param>
    /// <exception cref="ArgumentException">A required value is absent or related source values disagree.</exception>
    public ClaimAssessment(string text)
    {
        Text = DomainGuard.Text(text, nameof(text));

    }
}
