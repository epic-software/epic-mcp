namespace Epic.Labs.Findings.Domain;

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
    /// Preserves supplied facts and rejects structurally incomplete input.
    /// </summary>
    /// <param name="reference">Nonblank authored reference; the library does not fetch it.</param>
    /// <param name="description">Optional description; null and empty remain distinct.</param>
    /// <param name="captures">Null means unavailable inventory; empty means no captures retained.</param>
    /// <exception cref="ArgumentException">A required value is absent or related source values disagree.</exception>
    public Citation(string reference, string? description = null, EvidenceList<DocumentCapture>? captures = null)
    {
        Reference = DomainGuard.Text(reference, nameof(reference));
        Description = description;
        Captures = captures;

    }
}
