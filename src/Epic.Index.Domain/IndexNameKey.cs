using Epic.Primitives;

namespace Epic.Index.Domain;

/// <summary>
/// Writes the key under which a folder name or a filename is unique without regard to case.
/// </summary>
/// <remarks>
/// The key is the name in invariant upper case. The unique indexes compare keys as text, so every writer
/// and every lookup must use this one form.
/// </remarks>
public static class IndexNameKey
{
    /// <summary>
    /// Writes the key of a name.
    /// </summary>
    /// <param name="name">The folder name or filename as it was admitted.</param>
    /// <returns>The ordinal key domain admission and storage lookups share.</returns>
    public static string Write(string name) => ModelName.Key(name);
}
