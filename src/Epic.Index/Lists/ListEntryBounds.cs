namespace Epic.Index.Lists;

/// <summary>
/// Keeps older metadata from blocking the first page while leaving stored values and cursor identities intact.
/// </summary>
internal static class ListEntryBounds
{
    // A shortened field must stay longer than the creation limits so a fetch cannot save a preview as the original.
    private const int MaximumDisplayCharacters = 2048;

    /// <summary>
    /// Preserves the full index metadata whenever a single row fits on the wire.
    /// </summary>
    internal static IndexEntry Project(IndexEntry entry) => Fits(entry, entry.Title, entry.Description)
        ? entry
        : entry with { Title = DisplayText(entry.Title), Description = DisplayText(entry.Description) };

    /// <summary>
    /// Preserves the revision identity so a reader can still open the saved dossier.
    /// </summary>
    internal static DossierEntry Project(DossierEntry entry) => Fits(entry, entry.Title, entry.Description)
        ? entry
        : entry with { Title = DisplayText(entry.Title), Description = DisplayText(entry.Description) };

    /// <summary>
    /// A folder matches by name across stores. Keep shortened names distinct even when their prefixes match.
    /// </summary>
    internal static IndexFolder Project(IndexFolder entry) => Fits(entry, entry.Name)
        ? entry
        : entry with { Name = DisplayName(entry.Name, entry.Id.ToString("D")) };

    /// <summary>
    /// Keeps the identity, folder and byte count needed to locate and verify the original.
    /// </summary>
    internal static IndexDocument Project(IndexDocument entry) =>
        Fits(entry, entry.Title, entry.Description, entry.OriginalFileName)
            ? entry
            : entry with
            {
                Title = DisplayText(entry.Title),
                Description = DisplayText(entry.Description),
                OriginalFileName = DisplayName(entry.OriginalFileName, entry.Id)
            };

    // The colon is forbidden in stored names, so this label can never match a real folder or filename.
    private static string DisplayName(string name, string id) => name.Length <= MaximumDisplayCharacters
        ? name
        : $"{DisplayText(name)} [ID: {id}]";

    private static bool Fits<T>(T entry, params ReadOnlySpan<string> fields)
    {
        // Reserve room for the envelope and cursor. A JSON escape costs at most six bytes per UTF-16 code unit.
        const int envelope = 1024;
        const int largestEntry = IndexListPages.MaximumPageBytes - envelope;
        long characters = 0;
        foreach (string field in fields)
        {
            characters += field.Length;
        }

        if (characters <= (largestEntry - envelope) / 6)
        {
            return true;
        }

        if (characters > largestEntry)
        {
            return false;
        }

        // Web JSON escapes all non-ASCII characters. Reject rows that cannot fit before allocating their JSON.
        long minimumBytes = characters;
        foreach (string field in fields)
        {
            foreach (char character in field)
            {
                if (!char.IsAscii(character))
                {
                    minimumBytes += 5;
                    if (minimumBytes > largestEntry)
                    {
                        return false;
                    }
                }
            }
        }

        return IndexListPages.Bytes(entry) <= largestEntry;
    }

    /// <summary>
    /// Keeps the ellipsis outside a surrogate pair so the display text remains valid Unicode.
    /// </summary>
    internal static string DisplayText(string text)
    {
        if (text.Length <= MaximumDisplayCharacters)
        {
            return text;
        }

        int length = MaximumDisplayCharacters - 1;
        if (char.IsHighSurrogate(text[length - 1]) && char.IsLowSurrogate(text[length]))
        {
            length--;
        }

        return text[..length] + "…";
    }
}
