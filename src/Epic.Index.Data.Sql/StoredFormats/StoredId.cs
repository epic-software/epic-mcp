namespace Epic.Index.Data.Sql.StoredFormats;

/// <summary>
/// Reads the identities that Index rows store as text.
/// </summary>
/// <remarks>
/// The stored form is the lowercase, hyphenated form of the identity. Queries compare it as text, so a
/// row in any other form cannot be found by its key and is reported as damaged when it is read.
/// </remarks>
internal static class StoredId
{
    private const string Format = "D";

    /// <summary>
    /// Reads the identity of a stored row.
    /// </summary>
    /// <param name="stored">The stored text.</param>
    /// <returns>The identity.</returns>
    /// <exception cref="InvalidDataException">The stored text is not an identity in the stored form.</exception>
    internal static Guid Read(string stored) => Guid.TryParseExact(stored, Format, out Guid id)
        ? id
        : throw new InvalidDataException("A stored Index row holds an invalid identity.");

    /// <summary>
    /// Reads an identity that a stored row may leave empty.
    /// </summary>
    /// <param name="stored">The stored text, or null when the row has none.</param>
    /// <returns>The identity, or null when the row has none.</returns>
    /// <exception cref="InvalidDataException">The stored text is not an identity in the stored form.</exception>
    internal static Guid? ReadOptional(string? stored) => stored is null ? null : Read(stored);
}
