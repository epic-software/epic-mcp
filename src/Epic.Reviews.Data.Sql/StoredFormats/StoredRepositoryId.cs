namespace Epic.Reviews.Data.Sql.StoredFormats;

/// <summary>
/// Converts between a catalog repository identity and the text that review rows store for it.
/// </summary>
/// <remarks>
/// The stored form is the lowercase, hyphenated form of the identity. Queries compare it as text, so every
/// writer and every filter must use this one form.
/// </remarks>
internal static class StoredRepositoryId
{
    private const string Format = "D";

    /// <summary>
    /// Writes a repository identity the way review rows store it.
    /// </summary>
    /// <param name="repositoryId">The catalog repository identity.</param>
    /// <returns>The stored text.</returns>
    internal static string Write(Guid repositoryId) => repositoryId.ToString(Format);

    /// <summary>
    /// Reads the repository identity of a stored row.
    /// </summary>
    /// <param name="stored">The stored text.</param>
    /// <returns>The catalog repository identity.</returns>
    /// <exception cref="InvalidDataException">The stored text is not a repository identity in the stored form.</exception>
    internal static Guid Read(string stored) => Guid.TryParseExact(stored, Format, out Guid repositoryId)
        ? repositoryId
        : throw new InvalidDataException("A stored review row names an invalid repository.");
}
