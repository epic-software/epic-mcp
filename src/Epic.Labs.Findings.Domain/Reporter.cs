namespace Epic.Labs.Findings.Domain;

/// <summary>
/// Preserves supplied concern authorship separately from raising and decision authority.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Authored text is retained without normalization.</remarks>
public sealed record Reporter
{
    /// <summary>
    /// Nonblank supplied display name; not authenticated identity.
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// Optional supplied initials; null and empty are retained.
    /// </summary>
    public string? Initials { get; }

    /// <summary>
    /// Optional subject only when genuinely supplied; no identity is inferred.
    /// </summary>
    public string? ExternalSubject { get; }

    /// <summary>
    /// Preserves supplied facts and rejects structurally incomplete input.
    /// </summary>
    /// <param name="displayName">Nonblank supplied display name; not authenticated identity.</param>
    /// <param name="initials">Optional supplied initials; null and empty are retained.</param>
    /// <param name="externalSubject">Optional subject only when genuinely supplied; no identity is inferred.</param>
    /// <exception cref="ArgumentException">A required value is absent or related source values disagree.</exception>
    public Reporter(string displayName, string? initials = null, string? externalSubject = null)
    {
        DisplayName = DomainGuard.Text(displayName, nameof(displayName));
        Initials = initials;
        ExternalSubject = externalSubject;

    }
}
