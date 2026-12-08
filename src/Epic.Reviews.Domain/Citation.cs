namespace Epic.Reviews.Domain;

/// <summary>
/// Retains documentary evidence before and after acceptance.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Authored text is retained without normalization.</remarks>
public sealed record Citation
{
    /// <summary>
    /// Nonblank authored reference; the library does not fetch it.
    /// </summary>
    public string Reference { get; }
    /// <summary>
    /// Optional description; null and empty remain distinct.
    /// </summary>
    public string? Description { get; }
    /// <summary>
    /// Null means unavailable inventory; empty means no captures retained.
    /// </summary>
    public EvidenceList<DocumentCapture>? Captures { get; }

    /// <summary>
    /// Retains a citation and optional captured passages without fetching or verifying the source.
    /// </summary>
    /// <param name="reference">Nonblank authored reference; the library does not fetch it.</param>
    /// <param name="description">Optional description; null and empty remain distinct.</param>
    /// <param name="captures">Null means unavailable inventory; empty means no captures retained.</param>
    /// <exception cref="ReviewRuleException">The reference is null or blank.</exception>
    public Citation(string reference, string? description = null, EvidenceList<DocumentCapture>? captures = null)
    {
        Reference = DomainGuard.Text(reference, nameof(reference));
        Description = description;
        Captures = captures;

    }
}
