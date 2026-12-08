using System.Security.Cryptography;
using Epic.Primitives;

namespace Epic.Index.Domain;

/// <summary>
/// Keeps document identity independent of uploaded filenames and display metadata.
/// </summary>
public sealed record DocumentId
{
    private const string Alphabet = "0123456789abcdefghjkmnpqrstvwxyz";
    private const int Length = 8;

    /// <summary>
    /// Provides the canonical eight-character lowercase key within an index.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Admits only canonical identifiers so case variants cannot name the same document.
    /// </summary>
    /// <param name="value">Exactly eight characters from <c>0123456789abcdefghjkmnpqrstvwxyz</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="InputRuleException">The length or alphabet is invalid. Input is not normalized.</exception>
    public DocumentId(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length != Length || !value.All(Alphabet.Contains))
        {
            throw new InputRuleException("Use eight lowercase Crockford Base32 characters.", nameof(value));
        }

        Value = value;
    }

    /// <summary>
    /// Supplies a candidate identity for the caller to reserve within an index.
    /// </summary>
    /// <returns>A cryptographically random candidate. The caller must still check for collisions.</returns>
    public static DocumentId New() => new(RandomNumberGenerator.GetString(Alphabet, Length));
}
