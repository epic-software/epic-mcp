namespace Epic.Labs.Findings.Domain;

/// <summary>
/// Identifies immutable content independently of its integrity digest.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Equality is ordinal and type-specific. No trimming or format inference occurs.</remarks>
public sealed record RevisionId
{
    /// <summary>
    /// Preserves supplied text without silently rewriting identity or attribution.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Rejects absent values without adding a business-specific format restriction.
    /// </summary>
    /// <param name="value">Nonblank opaque text, retained exactly.</param>
    /// <exception cref="ArgumentException">The value is null, empty or whitespace.</exception>
    public RevisionId(string value) => Value = DomainGuard.Text(value, nameof(value));
}
