namespace Epic.Labs.Findings.Domain.Flag;

/// <summary>
/// Identifies an observation independently of any resulting Finding.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Equality is ordinal and type-specific. No trimming or format inference occurs.</remarks>
public sealed record FlagId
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
    public FlagId(string value) => Value = DomainGuard.Text(value, nameof(value));
}
