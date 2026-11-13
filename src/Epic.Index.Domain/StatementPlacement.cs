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
    /// <exception cref="ArgumentException">The revision identity is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The offset is negative.</exception>
    public StatementPlacement(Guid revisionId, int markdownOffset)
    {
        if (revisionId == Guid.Empty)
        {
            throw new ArgumentException("A statement revision ID is required.", nameof(revisionId));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(markdownOffset);
        RevisionId = revisionId;
        MarkdownOffset = markdownOffset;
    }
}
