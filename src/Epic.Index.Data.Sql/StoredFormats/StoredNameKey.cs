namespace Epic.Index.Data.Sql.StoredFormats;

/// <summary>
/// Writes the key under which a folder name or a filename is unique without regard to case.
/// </summary>
/// <remarks>
/// The key is the name in invariant upper case. The unique indexes compare keys as text, so every writer
/// and every lookup must use this one form.
/// </remarks>
internal static class StoredNameKey
{
    /// <summary>
    /// Writes the key of a name.
    /// </summary>
    /// <param name="name">The folder name or filename as it was admitted.</param>
    /// <returns>The key that the row stores next to the name.</returns>
    internal static string Write(string name) => name.ToUpperInvariant();
}
