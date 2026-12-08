using Epic.Primitives;

namespace Epic.Index.Domain;

/// <summary>
/// Keeps pinned claim placements from splitting or reordering authored text.
/// </summary>
internal static class MarkdownOffsets
{
    /// <summary>
    /// Rejects offsets that would reorder placements or split retained text.
    /// </summary>
    internal static void Validate(string content, IEnumerable<int> offsets, string parameterName)
    {
        var previous = 0;
        foreach (int offset in offsets)
        {
            if (offset < previous || offset > content.Length)
            {
                throw new InputRuleException("Embed offsets must be in Markdown bounds and reading order.", parameterName);
            }

            if (offset > 0 && offset < content.Length &&
                ((char.IsHighSurrogate(content[offset - 1]) && char.IsLowSurrogate(content[offset])) ||
                 (content[offset - 1] == '\r' && content[offset] == '\n')))
            {
                throw new InputRuleException("An embed cannot split a surrogate pair or a CRLF line ending.", parameterName);
            }

            previous = offset;
        }
    }
}
