using System.Security.Cryptography;

namespace Epic.Labs.Index.Domain;

/// <summary>
/// Keeps document filenames short and independent of the source name.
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
    /// Gives storage the same fixed-length filename for every document.
    /// </summary>
    public string StoredFileName => Value + ".md";

    /// <summary>
    /// Admits only canonical identifiers so case variants cannot name the same file.
    /// </summary>
    public DocumentId(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length != Length || !value.All(Alphabet.Contains))
            throw new ArgumentException("Use eight lowercase Crockford Base32 characters.", nameof(value));

        Value = value;
    }

    /// <summary>
    /// Supplies a candidate identity for the caller to reserve within an index.
    /// </summary>
    public static DocumentId New() => new(RandomNumberGenerator.GetString(Alphabet, Length));
}
