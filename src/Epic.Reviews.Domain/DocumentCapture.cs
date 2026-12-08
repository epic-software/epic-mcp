namespace Epic.Reviews.Domain;

/// <summary>
/// Retains a source passage and its independently supplied attribution.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Authored text is retained without normalization.</remarks>
public sealed record DocumentCapture
{
    /// <summary>
    /// Nonblank exact captured passage.
    /// </summary>
    public string Passage { get; }
    /// <summary>
    /// Optional capture attribution; not Reporter or authenticated authority.
    /// </summary>
    public string? SuppliedBy { get; }

    /// <summary>
    /// Retains a nonblank passage with independently supplied capture attribution.
    /// </summary>
    /// <param name="passage">Nonblank exact captured passage.</param>
    /// <param name="suppliedBy">Optional capture attribution; not Reporter or authenticated authority.</param>
    /// <exception cref="ReviewRuleException">The passage is null or blank.</exception>
    public DocumentCapture(string passage, string? suppliedBy = null)
    {
        Passage = DomainGuard.Text(passage, nameof(passage));
        SuppliedBy = suppliedBy;

    }
}
