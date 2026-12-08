using Epic.Primitives;

namespace Epic.Index.Domain;

/// <summary>
/// Names the pinned claim revision before a dossier resolves its evidence.
/// </summary>
public sealed record StatementPlacement
{
    /// <summary>
    /// Pins the exact wording to admit with the page.
    /// </summary>
    public Guid RevisionId { get; }

    /// <summary>
    /// Preserves the insertion position in the unexpanded Markdown.
    /// </summary>
    public int MarkdownOffset { get; }

    /// <summary>
    /// Rejects missing identities and negative offsets before composition.
    /// </summary>
    /// <exception cref="InputRuleException">The offset is negative or the revision identity is empty.</exception>
    public StatementPlacement(Guid revisionId, int markdownOffset)
    {
        if (revisionId == Guid.Empty)
        {
            throw new InputRuleException("A statement revision ID is required.", nameof(revisionId));
        }

        if (markdownOffset < 0)
        {
            throw new InputRuleException("Choose a nonnegative Markdown offset.", nameof(markdownOffset));
        }
        RevisionId = revisionId;
        MarkdownOffset = markdownOffset;
    }
}
